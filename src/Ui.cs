using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace N20Control
{
    static class Theme
    {
        [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int size);
        [StructLayout(LayoutKind.Sequential)] struct Margins { public int L, R, T, B; }
        [DllImport("dwmapi")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref Margins m);

        public static bool Dark { get; private set; }
        static int Read(string name, int other) => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", name, other) as int? ?? other;
        public static bool TaskbarLight => Read("SystemUsesLightTheme", 0) == 1;
        static bool Blur => Environment.OSVersion.Version.Build >= 22621 && Read("EnableTransparency", 1) == 1 && !SystemParameters.HighContrast;

        /// <summary>The colour of everything selected. Orange is the highlight colour of QCY's own website.</summary>
        public static readonly (string id, string name, string color, string text, string onLight)[] Accents =
        {
            ("orange", "QCY orange", "#FF8832", "#241203", "#D95F00"), ("yellow", "Yellow", "#FFBE1A", "#241A03", "#B37A00"), ("green", "Green", "#1CC98A", "#04231A", "#0B8A5E"), ("blue", "Blue", "#0A74E8", "#FFFFFF", "#006EDB"),
        };
        public static (string id, string name, string color, string text, string onLight) Accent { get; private set; } = Accents[0];

        public static Color? Parse(string code)
        {
            code = (code ?? "").Trim().TrimStart('#');
            return code.Length == 6 && int.TryParse(code, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int n) ? Color.FromRgb((byte)(n >> 16), (byte)(n >> 8), (byte)n) : (Color?)null;
        }
        public static string Code(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

        static double Light(Color c) { double F(byte x) { double v = x / 255.0; return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); } return 0.2126 * F(c.R) + 0.7152 * F(c.G) + 0.0722 * F(c.B); }
        public static double Contrast(Color a, Color b) { double x = Light(a) + 0.05, y = Light(b) + 0.05; return Math.Max(x, y) / Math.Min(x, y); }

        /// <summary>The colour itself, or the nearest lighter or darker one that still shows up on this background.</summary>
        public static Color Visible(Color c, Color on, double contrast)
        {
            byte end = Light(on) < 0.18 ? (byte)255 : (byte)0;
            var r = c;
            for (double t = 0; t < 1 && Contrast(r, on) < contrast; t += 0.04) r = Mix(c, end, t);
            return r;
        }
        static Color Mix(Color c, byte end, double t) { byte M(byte x) => (byte)(x + (end - x) * t); return Color.FromRgb(M(c.R), M(c.G), M(c.B)); }
        public static bool Blends(Color c, bool dark) => (dark ? new[] { 0x25, 0x3E, 0x62 } : new[] { 0xDC, 0xEB, 0xF7 }).Any(g => Math.Pow(c.R - g, 2) + Math.Pow(c.G - g, 2) + Math.Pow(c.B - g, 2) < 65 * 65);

        /// <summary>A colour the user picked, with readable text and icons whatever it is.</summary>
        static (string, string, string, string, string) Own(Color c)
        {
            // Used exactly as picked, unless it would vanish into one of the window's own greys.
            var fill = c;
            for (double t = 0; t < 1 && Blends(fill, Dark); t += 0.04) fill = Mix(c, Dark ? (byte)255 : (byte)0, t);
            return ("custom", "Custom", Code(fill), Contrast(fill, Colors.White) >= 3.5 ? "#FFFFFF" : "#17171A", Code(c));
        }

        public static void Apply(Store memory)
        {
            string choice = memory.Theme;
            Dark = choice == "dark" || choice != "light" && Read("AppsUseLightTheme", 1) == 0;
            Accent = Accents.FirstOrDefault(a => a.id == memory.Accent);
            if (Accent.id == null) Accent = memory.Accent == "custom" && Parse(memory.Custom) is Color own ? Own(own) : Accents[0];
            var all = Dark
                ? "Bg #1E1E20,Side #28282B,Panel #2B2B2E,Hair #18FFFFFF,Raised #3D3D42,Line #5A5A60,Text #F5F5F7,Dim #ABABB2,Good #30D158,Low #FF6961"
                : "Bg #F5F5F7,Side #EAEAEE,Panel #FFFFFF,Hair #14000000,Raised #E6E6EB,Line #C9C9CF,Text #1D1D1F,Dim #65656B,Good #28A745,Low #D70015";
            foreach (var p in all.Split(',').Select(x => x.Split(' '))) Set(p[0], p[1]);
            if (Accent.id == "green") Set("Good", Accent.color); // two different greens would clash
            Set("Accent", Accent.color); Set("OnAccent", Accent.text); Set("Menu", Dark ? "#3A3A3E" : "#FFFFFF"); Set("Bar", TaskbarLight ? "#EEEEEE" : "#202020");
            Set("GlassSide", Blur ? Dark ? "#2E000000" : "#12000000" : Dark ? "#28282B" : "#EAEAEE");
            Set("Glass", Blur ? Dark ? "#B81E1E20" : "#B8F5F5F7" : Dark ? "#1E1E20" : "#F5F5F7");
            Set("GlassPanel", Blur ? Dark ? "#16FFFFFF" : "#99FFFFFF" : Dark ? "#2B2B2E" : "#FFFFFF");
            foreach (Window w in Application.Current.Windows) Dress(w, !(w is Sheet));
        }
        static void Set(string k, string c) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze(); Application.Current.Resources[k] = b; }

        /// <summary>Round corners, a matching frame, and for the small window the blurred background.</summary>
        public static void Dress(Window w, bool glass)
        {
            var h = new WindowInteropHelper(w).Handle;
            if (h == IntPtr.Zero) return;
            int dark = Dark ? 1 : 0, round = 2, acrylic = Blur ? 3 : 1;
            DwmSetWindowAttribute(h, 20, ref dark, 4);
            DwmSetWindowAttribute(h, 33, ref round, 4);
            if (!glass) return;
            // Solid greys disappear on the blurred background; a tint of the text colour does not.
            w.Resources["Raised"] = new SolidColorBrush(Dark ? Color.FromArgb(0x2E, 255, 255, 255) : Color.FromArgb(0x1A, 0, 0, 0));
            if (Blur)
            {
                HwndSource.FromHwnd(h).CompositionTarget.BackgroundColor = Colors.Transparent;
                var m = new Margins { L = -1, R = -1, T = -1, B = -1 };
                DwmExtendFrameIntoClientArea(h, ref m);
            }
            DwmSetWindowAttribute(h, 38, ref acrylic, 4);
        }
    }

    static class Icons
    {
        const string Person = "M14,7.6 A2.9,2.9 0 1 1 13.99,7.6 Z M8.6,20 C8.6,16.6 11,15.6 14,15.6 C17,15.6 19.4,16.6 19.4,20 ";
        static Geometry G(string s) { var g = Geometry.Parse(s); g.Freeze(); return g; }
        static string Dots()
        {
            string P(double deg) => string.Format(CultureInfo.InvariantCulture, "{0:F2},{1:F2}", 14 + 12 * Math.Cos(deg * Math.PI / 180), 14 + 12 * Math.Sin(deg * Math.PI / 180));
            return string.Concat(Enumerable.Range(0, 12).Select(i => $"M{P(i * 30)} A12,12 0 0 1 {P(i * 30 + 6)} "));
        }
        public static readonly Geometry Off = G(Person), Cancel = G(Person + "M14,2 A12,12 0 1 1 13.99,2 Z"), Hear = G(Person + Dots());
        static readonly Dictionary<byte, Geometry> scenes = new Dictionary<byte, Geometry>
        {
            [5] = G("M12,3.5 C12.8,9 15,11.2 20.5,12 C15,12.8 12.8,15 12,20.5 C11.2,15 9,12.8 3.5,12 C9,11.2 11.2,9 12,3.5 Z"), // sparkle
            [3] = G("M4,11.5 L12,4.5 L20,11.5 M6.3,9.8 L6.3,19.5 L17.7,19.5 L17.7,9.8 M10,19.5 L10,14 L14,14 L14,19.5"), // house
            [1] = G("M4.5,10 L4.5,14 M8.25,7 L8.25,17 M12,4 L12,20 M15.75,7 L15.75,17 M19.5,10 L19.5,14"), // loud wave
            [2] = G("M7,4.5 L17,4.5 A2,2 0 0 1 19,6.5 L19,17 L5,17 L5,6.5 A2,2 0 0 1 7,4.5 Z M5,11.5 L19,11.5 M7.5,17 L7.5,19.5 M16.5,17 L16.5,19.5 M8,14.3 L8.5,14.3 M15.5,14.3 L16,14.3"), // bus
            [4] = G("M4,9.5 L13,9.5 A2.7,2.7 0 1 0 10.5,6.3 M4,13 L17,13 A2.7,2.7 0 1 1 14.6,16.3 M4,16.5 L10,16.5"), // wind
        };
        public static readonly Geometry Bolt = G("M4.6,0 L0,6.2 L3,6.2 L2.2,11 L7,4.6 L3.9,4.6 Z");
        public static Geometry Scene(byte id) => scenes[id];
        public static readonly Geometry Close = G("M4.3,4.3 L8.7,8.7 M8.7,4.3 L4.3,8.7"), Minimize = G("M3.8,6.5 L9.2,6.5"), Zoom = G("M6.5,3.8 L6.5,9.2 M3.8,6.5 L9.2,6.5");
    }

    /// <summary>A battery ring with the percentage in the middle.</summary>
    sealed class Gauge : FrameworkElement
    {
        public readonly string Label;
        public int? Percent { get; private set; }
        public bool Charging { get; private set; }
        string name;
        public Gauge(string label) { Label = name = label; Height = 74; MinWidth = 70; }

        public void Show(int? percent, bool charging, string label = null)
        {
            Percent = percent; Charging = charging; name = label ?? Label;
            AutomationProperties.SetName(this, percent == null ? name + " battery unknown" : $"{name} battery {percent}%{(charging ? ", charging" : "")}");
            InvalidateVisual();
        }

        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);

        protected override void OnRender(DrawingContext dc)
        {
            Brush B(string k) => (Brush)FindResource(k);
            double cx = ActualWidth / 2, cy = 26, r = 23.5;
            dc.DrawEllipse(null, new Pen(B("Raised"), 5), new Point(cx, cy), r, r);
            if (Percent is int p)
            {
                var pen = new Pen(B(p <= 20 && !Charging ? "Low" : "Good"), 5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                if (p >= 100) dc.DrawEllipse(null, pen, new Point(cx, cy), r, r);
                else
                {
                    double a = p * 3.6 * Math.PI / 180;
                    var g = new StreamGeometry();
                    using (var c = g.Open()) { c.BeginFigure(new Point(cx, cy - r), false, false); c.ArcTo(new Point(cx + r * Math.Sin(a), cy - r * Math.Cos(a)), new Size(r, r), 0, p > 50, SweepDirection.Clockwise, true, false); }
                    dc.DrawGeometry(null, pen, g);
                }
            }
            void Text(string s, double size, FontWeight w, string brush, double y, bool middle)
            {
                var t = new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, w, FontStretches.Normal), size, B(brush), VisualTreeHelper.GetDpi(this).PixelsPerDip);
                dc.DrawText(t, new Point(cx - t.Width / 2, middle ? y - t.Height / 2 : y));
            }
            Text(Percent == null ? "–" : Percent + "%", 13, FontWeights.SemiBold, "Text", cy, true);
            Text(name, 12, FontWeights.Normal, "Dim", 59, false);
            if (!Charging) return;
            // The bolt hangs beside the name, which stays centred under its ring.
            var label = new FormattedText(name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Variable Text, Segoe UI"), 12, B("Good"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.PushTransform(new TranslateTransform(cx + label.Width / 2 + 4, 62));
            dc.DrawGeometry(B("Good"), null, Icons.Bolt);
            dc.Pop();
        }
    }

    /// <summary>Connects controls to the earbuds. Both windows are made of these pieces.</summary>
    sealed class Binder
    {
        readonly Core core;
        readonly List<Action> refreshers = new List<Action>();
        byte scene = 5, level = 2; // what "Noise cancelling" goes back to
        public bool Filling { get; private set; }
        Buds Buds => core.Buds;

        public static readonly (string name, byte id, string note)[] Scenes =
        {
            ("Adaptive", 5, "Adjusts by itself as your surroundings change."), ("Indoor", 3, "Quiet rooms with a low hum."), ("Noisy", 1, "Steady loud places, like a busy office or cafe."),
            ("Commute", 2, "Very loud places, like a bus, train or plane."), ("Wind", 4, "Cuts the rumble of wind on the microphones."),
        };

        public Binder(Core core)
        {
            this.core = core;
            Add(() => { if (Has(Item.Noise) && V(Item.Noise, 0) == 1) { scene = V(Item.Noise, 1); if (scene >= 1 && scene <= 3) level = V(Item.Noise, 2); } });
        }

        public static Visibility Show(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;
        public void Add(Action refresh) => refreshers.Add(refresh);
        public void Refresh() { if (Filling) return; Filling = true; try { foreach (var r in refreshers) r(); } finally { Filling = false; } }
        public bool Has(byte item) => Buds.Ready && Buds.Get(item) != null;
        public byte V(byte item, int i) { var v = Buds.Get(item); return v != null && v.Length > i ? v[i] : (byte)0; }

        public RadioButton Choice(Panel where, string group, string text, Action pick, Func<bool> isOn, Func<bool> enabled, string style = "Choice", object tag = null)
        {
            var b = new RadioButton { Style = (Style)Application.Current.FindResource(style), GroupName = group, Content = text, Tag = tag, HorizontalContentAlignment = HorizontalAlignment.Center };
            b.Checked += (_, __) => { if (!Filling) pick(); };
            Add(() => { b.IsChecked = isOn(); b.IsEnabled = enabled(); });
            where.Children.Add(b);
            return b;
        }

        /// <summary>A row of options that are all visible, with the chosen one highlighted.</summary>
        public Border Segments(string group, string[] options, Func<int> selected, Action<int> pick, Func<bool> enabled = null)
        {
            var row = new UniformGrid { Rows = 1 };
            for (int i = 0; i < options.Length; i++) { int n = i; Choice(row, group, options[i], () => pick(n), () => selected() == n, enabled ?? (() => true), "Seg"); }
            return new Border { Style = (Style)Application.Current.FindResource("SegBox"), Child = row, Width = options.Length > 3 ? 310 : 236 };
        }

        void Noise(byte mode, byte s, byte l) => _ = Buds.Write(Item.Noise, new[] { mode, s, l });
        public void SetScene(byte s) => Noise(1, s, s <= 3 ? level : (byte)0);

        public void Modes(Panel where)
        {
            void One(string name, int mode, Geometry icon, Action pick) => Choice(where, "mode", name, pick, () => Has(Item.Noise) && V(Item.Noise, 0) == mode, () => Has(Item.Noise), "Mode", icon);
            One("Noise cancelling", 1, Icons.Cancel, () => SetScene(scene));
            One("Transparency", 3, Icons.Hear, () => Noise(3, 1, 4));
            One("Off", 2, Icons.Off, () => Noise(2, 0, 0));
        }

        public void ScenePicker(Panel where, string style)
        {
            foreach (var x in Scenes)
                Choice(where, "scene", x.name, () => SetScene(x.id), () => Cancelling && V(Item.Noise, 1) == x.id, () => Has(Item.Noise), style, Icons.Scene(x.id));
        }

        bool Cancelling => Has(Item.Noise) && V(Item.Noise, 0) == 1;
        public bool HasStrength => Cancelling && V(Item.Noise, 1) >= 1 && V(Item.Noise, 1) <= 3;
        /// <summary>Why the strength can't be chosen right now. The buttons stay in place so nothing jumps.</summary>
        public string StrengthNote => Only(core.Buds.Battery) != null && !Cancelling ? "Needs both earbuds" : !Cancelling || HasStrength ? "" : V(Item.Noise, 1) == 5 ? "Set automatically" : "Fixed for wind";

        public void Strength(Panel where)
        {
            string[] names = { "Weak", "Medium", "Strong" };
            for (int i = 0; i < 3; i++) { byte n = (byte)i; Choice(where, "strength", names[i], () => Noise(1, V(Item.Noise, 1), n), () => HasStrength && V(Item.Noise, 2) == n, () => HasStrength, "Seg"); }
        }

        public Gauge[] Battery(Panel where)
        {
            var g = new[] { new Gauge("Left"), new Gauge("Right"), new Gauge("Case") };
            foreach (var x in g) where.Children.Add(x);
            Add(() =>
            {
                var b = Buds.Battery;
                bool single = b == null && Buds.WindowsBattery != null;
                g[1].Visibility = g[2].Visibility = Show(!single);
                for (int i = 0; i < 3; i++) g[i].Show(Percent(b, i), b != null && (b[i] & 0x80) != 0);
                if (single) g[0].Show(Buds.WindowsBattery, false, "Earbuds");
            });
            return g;
        }
        public static int? Percent(byte[] b, int i) { int p = b == null ? 0 : b[i] & 0x7F; return p >= 1 && p <= 100 ? p : (int?)null; }

        /// <summary>"Left" or "Right" when only that earbud is on. The N20 then keeps noise control off and ignores changes to it.</summary>
        public static string Only(byte[] b) => b == null || Percent(b, 0) == null == (Percent(b, 1) == null) ? null : Percent(b, 1) == null ? "Left" : "Right";

        public static (string state, string title, string text) Status(Buds b)
        {
            switch (b.State)
            {
                case LinkState.Searching: return ("Looking for earbuds…", "Looking for your earbuds", "This takes a few seconds.");
                case LinkState.NotPaired: return ("Not paired", "No N20 is paired with this computer", "Pair the earbuds in Windows Settings > Bluetooth & devices, then come back.");
                case LinkState.Away: return ("Not connected", "The earbuds aren't connected", "Take them out of the case. If they don't connect by themselves, connect them in Windows Bluetooth settings.");
                case LinkState.Connecting: return ("Connecting…", "Connecting to the earbuds' controls", "This can take up to 20 seconds.");
                case LinkState.NoControl: return ("Sound only", "Sound works, but the earbuds aren't answering the app", "It keeps trying. If this stays, close the QCY app on your phone: the earbuds take orders from one app at a time.");
                default: return (Only(b.Battery) is string one ? one + " earbud only" : "Connected", "", "");
            }
        }
    }

    /// <summary>A small Mac-style dialog.</summary>
    sealed class Sheet : Window
    {
        bool yes;
        Sheet(Window owner, string title, string text, string ok, string cancel, CheckBox box)
        {
            Title = title; Width = 300; SizeToContent = SizeToContent.Height; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = owner == null;
            if (owner != null && owner.IsVisible) { Owner = owner; WindowStartupLocation = WindowStartupLocation.CenterOwner; } else { WindowStartupLocation = WindowStartupLocation.CenterScreen; Topmost = true; }
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); FontSize = 13.5; UseLayoutRounding = true;
            SetResourceReference(BackgroundProperty, "Bg"); SetResourceReference(ForegroundProperty, "Text");
            var p = new StackPanel { Margin = new Thickness(22, 24, 22, 20) };
            p.Children.Add(new Image { Source = System.Windows.Media.Imaging.BitmapFrame.Create(AppIcon(), System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Decoder.Frames.OrderByDescending(f => f.Width).First(), Width = 64, Height = 64, Margin = new Thickness(0, 0, 0, 14) });
            p.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.Bold, FontSize = 15, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
            p.Children.Add(new TextBlock { Text = text, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 16) });
            if (box != null)
            {
                var d = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
                DockPanel.SetDock(box, Dock.Right);
                d.Children.Add(box); d.Children.Add(new TextBlock { Text = AutomationProperties.GetName(box), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
                p.Children.Add(d);
            }
            var y = new Button { Content = ok, IsDefault = true, Padding = new Thickness(14, 8, 14, 8) };
            y.SetResourceReference(BackgroundProperty, "Accent"); y.SetResourceReference(ForegroundProperty, "OnAccent");
            y.Click += (_, __) => { yes = true; Close(); };
            p.Children.Add(y);
            if (cancel != null) { var n = new Button { Content = cancel, IsCancel = true, Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 8, 0, 0) }; n.Click += (_, __) => Close(); p.Children.Add(n); }
            Content = p;
            MouseLeftButtonDown += (_, __) => DragMove();
            SourceInitialized += (_, __) => Theme.Dress(this, false);
        }
        internal static System.IO.Stream AppIcon() => Application.GetResourceStream(new Uri("pack://application:,,,/app.ico")).Stream;

        public static bool Ask(Window owner, string title, string text, string ok, string cancel = null, CheckBox box = null) { var s = new Sheet(owner, title, text, ok, cancel, box); s.ShowDialog(); return s.yes; }
        internal static Window Preview(string title, string text, string ok, string cancel, CheckBox box) => new Sheet(null, title, text, ok, cancel, box);
    }
}
