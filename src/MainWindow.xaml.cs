using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace N20Control
{
    public partial class MainWindow : Window
    {
        internal readonly Core Core;
        internal Buds Buds => Core.Buds;
        Store Memory => Core.Memory;
        readonly Binder ui;
        readonly DispatcherTimer eqTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        internal readonly List<Slider> EqSliders = new List<Slider>();
        internal Gauge[] Gauges;
        bool Filling => ui.Filling;

        static readonly KeyValuePair<byte, string>[] Actions = new Dictionary<byte, string> { [0] = "Nothing", [1] = "Play / pause", [2] = "Previous track", [3] = "Next track", [4] = "Voice assistant", [5] = "Volume up", [6] = "Volume down", [11] = "Noise control" }.ToArray();

        internal MainWindow(Core core)
        {
            Core = core;
            ui = new Binder(core);
            InitializeComponent();
            Ask = q => Sheet.Ask(this, "N20 Control", q, "Continue", "Cancel");
            BuildNoise(); BuildEq(); BuildKeys(); BuildSettings(); BuildFind(); BuildPrefs();
            eqTimer.Tick += (_, __) => { eqTimer.Stop(); SendCustomEq(); };
            SourceInitialized += (_, __) => Theme.Dress(this, true);
            Core.Changed += Refresh;
            Closed += (_, __) => Core.Changed -= Refresh;
            Refresh();
        }

        // ---- building blocks ----

        bool Has(byte item) => ui.Has(item);
        byte V(byte item, int i) => ui.V(item, i);

        internal readonly Dictionary<string, FrameworkElement> Rows = new Dictionary<string, FrameworkElement>();
        StackPanel group;

        /// <summary>Starts a card that holds the rows that follow.</summary>
        void Group(Panel where, string title)
        {
            group = new StackPanel();
            where.Children.Add(new TextBlock { Style = (Style)FindResource("Group"), Text = title });
            where.Children.Add(new Border { Style = (Style)FindResource("Card"), Child = group });
        }

        void Line() { if (group.Children.Count > 0) group.Children.Add(new Border { Style = (Style)FindResource("Divider") }); }

        /// <summary>A row with a title, a note and one control. Settings of the earbuds name their item; preferences of the app do not.</summary>
        TextBlock Row(string title, string note, FrameworkElement control, byte? item = null)
        {
            Line();
            var d = new DockPanel { Margin = new Thickness(3, 0, 3, 0), MinHeight = 34 };
            DockPanel.SetDock(control, Dock.Right);
            control.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(control, title);
            var n = new TextBlock { Style = (Style)FindResource("Note"), Text = note };
            var s = new StackPanel { Margin = new Thickness(0, 0, 20, 0), VerticalAlignment = VerticalAlignment.Center };
            s.Children.Add(new TextBlock { Style = (Style)FindResource("H2"), Text = title });
            s.Children.Add(n);
            d.Children.Add(control); d.Children.Add(s);
            if (item is byte i) ui.Add(() =>
            {
                control.IsEnabled = Has(i);
                n.Text = Buds.Ready && Buds.Get(i) == null ? "Your earbuds didn't report this setting." : note;
            });
            group.Children.Add(d);
            Rows[title] = control;
            return n;
        }

        void Toggle(string title, string note, byte item, Func<bool> read, Func<bool, byte[]> value, bool restarts)
        {
            var c = new CheckBox();
            Row(title, note, c, item);
            ui.Add(() => c.IsChecked = Has(item) && read());
            c.Click += (_, __) =>
            {
                bool on = c.IsChecked == true;
                if (restarts && !Ask("The earbuds restart to change this, so the sound stops for a few seconds.")) { c.IsChecked = !on; return; }
                _ = Buds.Write(item, value(on));
            };
        }

        void Pick(string title, string note, byte item, (string text, byte[] value)[] options, Func<byte[], byte[], bool> same)
        {
            Row(title, note, ui.Segments(title, options.Select(o => o.text).ToArray(), () => Has(item) ? Array.FindIndex(options, o => same(o.value, Buds.Get(item))) : -1, i => _ = Buds.Write(item, options[i].value)), item);
        }

        internal Func<string, bool> Ask;
        internal ColorPicker Picker;

        // ---- pages ----

        void BuildNoise()
        {
            Gauges = ui.Battery(BatteryRow);
            ui.Modes(ModeRow);
            ui.ScenePicker(SceneRow, "Scene");
            ui.Strength(StrengthRow);
            ui.Add(() =>
            {
                byte m = V(Item.Noise, 0), s = V(Item.Noise, 1);
                bool on = Has(Item.Noise);
                StrengthNote.Text = ui.StrengthNote;
                SceneNote.Text = !on ? "Available once the app can control the earbuds." : m != 1 && Binder.Only(Buds.Battery) is string one ? $"Only the {one.ToLowerInvariant()} earbud is on. Noise control needs both." : m == 3 ? "Transparency lets outside sound in, so you can hear people and traffic." : m == 2 ? "Noise control is off. The battery lasts longest this way."
                    : Binder.Scenes.FirstOrDefault(x => x.id == s).note ?? "";
            });
        }

        void BuildEq()
        {
            bool On() => Has(Item.Eq);
            foreach (var p in Presets.All)
                ui.Choice(PresetRow, "preset", p.Key, () => { eqTimer.Stop(); _ = Buds.Write(Item.Eq, p.Value.Encode()); }, () => On() && V(Item.Eq, 0) == p.Value.Index, On, "Chip");
            ui.Choice(PresetRow, "preset", "Custom", SendCustomEq, () => On() && V(Item.Eq, 0) == EqCurve.CustomIndex, On, "Chip");
            for (int i = 0; i < 10; i++)
            {
                int hz = EqCurve.Freqs[i], n = i;
                var value = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, FontSize = 12.5 };
                var label = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, Style = (Style)FindResource("Note"), Text = hz >= 1000 ? hz / 1000 + "k" : hz.ToString() };
                var s = new Slider { Orientation = Orientation.Vertical, Minimum = -EqCurve.MaxDb, Maximum = EqCurve.MaxDb, SmallChange = 1, LargeChange = 1, IsSnapToTickEnabled = true, TickFrequency = 1, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 6), Value = Memory.Eq[i] };
                AutomationProperties.SetName(s, hz + " hertz");
                void Text() => value.Text = s.Value.ToString("+0;-0;0");
                s.ValueChanged += (_, __) => { Text(); if (Filling) return; Memory.Eq[n] = (int)s.Value; eqTimer.Stop(); eqTimer.Start(); };
                Text();
                var d = new DockPanel();
                DockPanel.SetDock(value, Dock.Top); DockPanel.SetDock(label, Dock.Bottom);
                d.Children.Add(value); d.Children.Add(label); d.Children.Add(s);
                EqRow.Children.Add(d); EqSliders.Add(s);
                ui.Add(() => s.IsEnabled = On());
            }
            ui.Add(() =>
            {
                FlatButton.IsEnabled = On();
                bool mine = V(Item.Eq, 0) == EqCurve.CustomIndex;
                EqNote.Text = !On() ? "Available once the app can control the earbuds." : mine ? "Each slider is one tone, from deep bass to high treble, in decibels." : "Move a slider to switch from the preset to your own sound.";
                var g = On() && mine && !eqTimer.IsEnabled ? EqCurve.Decode(Buds.Get(Item.Eq))?.SliderGains() : null;
                if (g == null) return;
                for (int i = 0; i < 10; i++) EqSliders[i].Value = g[i];
                Memory.Eq = g;
            });
        }

        void SendCustomEq() { Memory.Save(); _ = Buds.Write(Item.Eq, EqCurve.Custom(Memory.Eq).Encode()); }

        void FlatClick(object o, RoutedEventArgs e) { foreach (var s in EqSliders) s.Value = 0; eqTimer.Stop(); SendCustomEq(); }

        internal readonly Dictionary<byte, ComboBox> Slots = new Dictionary<byte, ComboBox>();

        void BuildKeys()
        {
            void Put(FrameworkElement e, int r, int c) { Grid.SetRow(e, r); Grid.SetColumn(e, c); KeyGrid.Children.Add(e); }
            int At(byte k) { var t = Buds.Get(Item.Keys); if (Buds.Ready && t != null) for (int i = 0; i + 1 < t.Length; i += 2) if (t[i] == k) return i + 1; return -1; }

            for (int i = 0; i < 5; i++) KeyGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            string[] sides = { "Left earbud", "Right earbud" };
            for (int i = 0; i < 2; i++) Put(new TextBlock { Text = sides[i], Style = (Style)FindResource("Head"), Margin = new Thickness(17, 0, 0, 4) }, 0, i + 1);
            int r = 1;
            foreach (var (name, key) in new[] { ("Touch", 1), ("Double touch", 3), ("Triple touch", 5), ("Long press", 9) })
            {
                Put(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 0, 0) }, r, 0);
                for (int side = 0; side < 2; side++)
                {
                    byte k = (byte)(key + side);
                    var c = new ComboBox();
                    AutomationProperties.SetName(c, name + ", " + sides[side].ToLowerInvariant());
                    foreach (var a in Actions) c.Items.Add(new ComboBoxItem { Content = a.Value });
                    ui.Add(() =>
                    {
                        int at = At(k);
                        c.IsEnabled = at >= 0;
                        c.Tag = at < 0 ? "–" : "Other"; // shown when the earbuds report an action that isn't in the list
                        c.SelectedIndex = at < 0 ? -1 : Array.FindIndex(Actions, a => a.Key == Buds.Get(Item.Keys)[at]);
                    });
                    c.SelectionChanged += (_, __) =>
                    {
                        int at = At(k);
                        if (Filling || c.SelectedIndex < 0 || at < 0) return;
                        byte act = Actions[c.SelectedIndex].Key;
                        Buds.Get(Item.Keys)[at] = act;
                        _ = Buds.Write(Item.Keys, new[] { k, act });
                    };
                    // Scrolling the page must not change a setting the mouse happens to be over.
                    c.PreviewMouseWheel += (_, e) =>
                    {
                        if (c.IsDropDownOpen) return;
                        e.Handled = true;
                        KeyGrid.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
                    };
                    Slots[k] = c;
                    Put(c, r, side + 1);
                }
                r++;
            }
        }

        void BuildSettings()
        {
            Group(SettingsList, "Sound and connection");
            // Game mode is item 4A on current N20 firmware; item 09 is the older switch.
            var c = new CheckBox();
            Row("Game mode", "Less delay between picture and sound.", c, Item.GameConfig);
            bool Cfg() => Buds.Get(Item.GameConfig) != null;
            ui.Add(() => { c.IsEnabled = Has(Item.GameConfig) || Has(Item.Game); c.IsChecked = Cfg() ? V(Item.GameConfig, 0) == 1 : V(Item.Game, 0) == 1; });
            c.Click += (_, __) =>
            {
                bool on = c.IsChecked == true;
                if (!Cfg()) { _ = Buds.Write(Item.Game, new[] { (byte)(on ? 1 : 2) }); return; }
                if (!Ask("The earbuds restart to change this, so the sound stops for a few seconds.")) { c.IsChecked = !on; return; }
                _ = Buds.Write(Item.GameConfig, new[] { (byte)(on ? 1 : 0), V(Item.GameConfig, 1) });
            };
            Toggle("Connect two devices", "Stay connected to your laptop and phone together.", Item.Multipoint, () => V(Item.Multipoint, 0) == 1, on => new[] { (byte)(on ? 1 : 0) }, true);

            var bal = new Slider { Width = 190, Minimum = 0, Maximum = 100, SmallChange = 1, LargeChange = 10, IsSnapToTickEnabled = true, TickFrequency = 5 };
            Row("Left / right balance", "Keep it in the middle for equal volume.", bal, Item.Balance);
            ui.Add(() => bal.Value = Has(Item.Balance) ? V(Item.Balance, 0) : 50);
            bal.ValueChanged += (_, __) => { if (!Filling) _ = Buds.Write(Item.Balance, new[] { (byte)bal.Value }); };

            Pick("Beep volume", "How loud the earbuds' own beeps and voice are.", Item.BeepVolume, new[] { ("Low", new byte[] { 3, 0 }), ("Medium", new byte[] { 5, 0 }), ("High", new byte[] { 8, 0 }) }, (a, b) => a[0] == b[0]);
            Group(SettingsList, "Power and touch");
            Toggle("Sleep mode", "Turns touch off so a pillow can't press anything. Put the earbuds in the case to leave it.", Item.Sleep, () => V(Item.Sleep, 0) == 1, on => new[] { (byte)(on ? 1 : 2) }, false);
            bool Same2(byte[] a, byte[] b) => b.Length >= 2 && a[0] == b[0] && a[1] == b[1];
            (string, byte[]) Min(int m, int size) { var v = new byte[size]; v[0] = (byte)m; return (m + " min", v); }
            Pick("Switch off when disconnected", "How long to wait before turning off.", Item.AutoOff, new[] { Min(5, 2), Min(10, 2), Min(30, 2), Min(60, 2), ("Never", new byte[] { 0xFF, 0xFF }) }, Same2);
            Pick("Sleep timer", "Turns the earbuds off after this time.", Item.Timer, new[] { ("Off", new byte[] { 0xFF, 0xFF, 0, 0 }), Min(15, 4), Min(30, 4), Min(60, 4), Min(90, 4) }, Same2);
        }

        void BuildFind()
        {
            foreach (var (name, l, r) in new[] { ("Both earbuds", true, true), ("Left only", true, false), ("Right only", false, true) })
                ui.Choice(SideRow, "side", name, () => { Core.Left = l; Core.Right = r; if (Core.Sound.Playing) Core.StartSound(); }, () => Core.Left == l && Core.Right == r, () => true, "Seg");
            ui.Add(() =>
            {
                FindButton.IsEnabled = Buds.AudioConnected && !Buds.Demo;
                FindButton.Content = Core.Sound.Playing ? "Stop" : "Play sound";
                FindNote.Text = Core.SoundError ?? (Buds.AudioConnected ? "Not loud enough? Turn up the Windows volume while it plays." : "The earbuds have to be connected and out of the case to play a sound.");
                SeenText.Text = Buds.AudioConnected ? "Connected now" : Memory.Seen is DateTime t ? t.ToString("dddd d MMMM, HH:mm") : "Not seen yet";
                PlaceToggle.IsChecked = Memory.RememberPlace;
                bool place = Memory.RememberPlace && Memory.Lat != null && Memory.Lon != null;
                PlaceText.Text = place ? $"Place saved {Memory.PlaceTime:d MMMM, HH:mm}" : "No place saved.";
                MapButton.Visibility = Binder.Show(place);
            });
        }

        void FindClick(object o, RoutedEventArgs e) => Core.ToggleSound();

        async void PlaceClick(object o, RoutedEventArgs e)
        {
            Memory.RememberPlace = PlaceToggle.IsChecked == true;
            if (!Memory.RememberPlace) { Memory.Lat = Memory.Lon = null; Memory.PlaceTime = null; }
            Memory.Save();
            Refresh();
            if (Memory.RememberPlace && Buds.AudioConnected && !await Core.SavePlace()) PlaceText.Text = "Windows didn't give a location. Turn on location for desktop apps in Windows Settings > Privacy & security > Location.";
        }

        void MapClick(object o, RoutedEventArgs e)
        {
            string a = Memory.Lat.Value.ToString("F5", CultureInfo.InvariantCulture), b = Memory.Lon.Value.ToString("F5", CultureInfo.InvariantCulture);
            Process.Start(new ProcessStartInfo($"https://www.openstreetmap.org/?mlat={a}&mlon={b}#map=17/{a}/{b}") { UseShellExecute = true });
        }

        void BuildPrefs()
        {
            void Save() { Memory.Save(); Theme.Apply(Memory); Core.Notify(); }
            Border Option((string text, string value)[] o, Func<string> get, Action<string> set) => ui.Segments(o[0].value, o.Select(x => x.text).ToArray(), () => Array.FindIndex(o, x => x.value == get()), i => { set(o[i].value); Save(); });

            Group(PrefsList, "Look");
            Row("Appearance", "Automatic follows Windows.", Option(new[] { ("Automatic", "auto"), ("Light", "light"), ("Dark", "dark") }, () => Memory.Theme, v => Memory.Theme = v));
            var colors = new StackPanel { Orientation = Orientation.Horizontal };
            var colorNote = Row("Color", "", colors);
            foreach (var a in Theme.Accents)
                ui.Choice(colors, "accent", a.name, () => { Memory.Accent = a.id; Save(); }, () => Theme.Accent.id == a.id, () => true, "Swatch", new System.Windows.Media.BrushConverter().ConvertFromString(a.color)).ToolTip = a.name;
            var own = ui.Choice(colors, "accent", "Custom", () => { Memory.Accent = "custom"; Save(); }, () => Theme.Accent.id == "custom", () => true, "Swatch");
            own.ToolTip = "Pick any color";
            Picker = new ColorPicker(own, c => { Memory.Custom = c; Memory.Accent = "custom"; Theme.Apply(Memory); Core.Notify(); }, Memory.Save);
            own.Click += (_, __) => Picker.Open(Memory.Custom);
            string wheel = null;
            ui.Add(() =>
            {
                colorNote.Text = Theme.Accent.id == "custom" ? "Custom, " + Memory.Custom : Theme.Accent.name;
                if (wheel != Memory.Custom) own.Tag = ColorPicker.Wheel(Theme.Parse(wheel = Memory.Custom) ?? System.Windows.Media.Colors.MediumPurple);
            });

            Group(PrefsList, "Battery on the taskbar");
            Row("Show", "Next to the clock. If you can't see it, drag it out of the ^ menu there.", Option(new[] { ("Icon only", "icon"), ("Lowest", "lowest"), ("Both", "both") }, () => Memory.Taskbar, v => Memory.Taskbar = v));
            Line();
            var art = new UniformGrid { Rows = 1 };
            group.Children.Add(art);
            foreach (var (id, name) in TrayArt.Styles)
            {
                var b = ui.Choice(art, "art", name, () => { Memory.TrayStyle = id; Save(); }, () => Memory.TrayStyle == id, () => Memory.Taskbar != "icon", "Art");
                string drawn = null;
                ui.Add(() =>
                {
                    var (l, r) = Tray.Levels(Buds);
                    if (l == null && r == null) l = r = 85; // an example until the earbuds are connected
                    string key = $"{l} {r} {Theme.TaskbarLight} {Theme.Accent.color} {Theme.Accent.onLight}";
                    if (key == drawn) return;
                    drawn = key;
                    int? low = l == null || r == null ? l ?? r : Math.Min(l.Value, r.Value);
                    b.Tag = TrayArt.Picture(id, id == "buds" ? l : low, id == "buds" ? r : low, 64, Theme.TaskbarLight);
                });
            }

            Group(PrefsList, "App");
            var setup = Setup.Real;
            var login = new CheckBox();
            Row("Open when I sign in", setup.RunningInstalled ? "Keeps the battery on the taskbar from the start." : "Available once the app is installed.", login);
            ui.Add(() => { login.IsEnabled = setup.RunningInstalled && !Buds.Demo; login.IsChecked = setup.RunningInstalled && setup.OpenAtLogin; });
            login.Click += (_, __) => setup.OpenAtLogin = login.IsChecked == true;

            var auto = new CheckBox();
            Row("Update automatically", "Checks GitHub once a day and installs new versions.", auto);
            ui.Add(() => auto.IsChecked = Memory.AutoUpdate);
            auto.Click += (_, __) => { Memory.AutoUpdate = auto.IsChecked == true; Memory.Save(); };

            var check = new Button();
            var status = Row("Version " + Setup.Version.ToString(3), "", check);
            ui.Add(() =>
            {
                var u = Core.Updater;
                bool busy = u.State == UpdateState.Checking || u.State == UpdateState.Downloading;
                check.Content = u.State == UpdateState.Ready ? "Restart" : "Check for updates";
                check.IsEnabled = setup.RunningInstalled && !busy && !Buds.Demo;
                status.Text = !setup.RunningInstalled ? "Install the app to get updates." : u.State == UpdateState.Checking ? "Checking…" : u.State == UpdateState.Downloading ? "Downloading the new version…"
                    : u.State == UpdateState.Latest ? "You have the latest version." : u.State == UpdateState.Ready ? $"Version {u.NewVersion} is ready. Restart to use it."
                    : u.State == UpdateState.NoReleases ? "No version has been published on GitHub yet." : u.State == UpdateState.Failed ? "Couldn't update. Check your internet connection and try again." : "Updates come from GitHub.";
            });
            check.Click += (_, __) => { if (Core.Updater.State == UpdateState.Ready) ((App)Application.Current).Restart(true); else _ = Core.Updater.Check(); };

            bool here = setup.RunningInstalled;
            var setupButton = new Button { Content = here ? "Uninstall…" : "Install…", IsEnabled = !Buds.Demo };
            Row(here ? "Uninstall" : "Install", here ? "Removes the app from this computer. Your earbuds keep their settings." : "Adds the app to the Start menu and turns on updates.", setupButton);
            setupButton.Click += (_, __) => { if (here) ((App)Application.Current).AskUninstall(this); else ((App)Application.Current).AskInstall(this); };
        }

        // ---- shell ----

        void CloseClick(object o, RoutedEventArgs e) => Close();
        void MinimizeClick(object o, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        void ZoomClick(object o, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        // A maximized window without the standard frame hangs over the screen edge by the width of that frame.
        void OnState(object o, EventArgs e) => Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);

        void NavChecked(object o, RoutedEventArgs e) { if (Pages != null) ShowPage(int.Parse((string)((RadioButton)o).Tag)); }
        internal void GoTo(int n) => ((RadioButton)Nav.Children[n]).IsChecked = true;
        void ShowPage(int n) { for (int i = 0; i < Pages.Children.Count; i++) Pages.Children[i].Visibility = Binder.Show(i == n); }
        void RetryClick(object o, RoutedEventArgs e) => Buds.RetryNow();

        void Refresh()
        {
            ui.Refresh();
            var (state, title, text) = Binder.Status(Buds);
            StateText.Text = state; BannerTitle.Text = title; BannerText.Text = text;
            Banner.Visibility = Binder.Show(!Buds.Ready);
            RetryButton.Visibility = Binder.Show(Buds.State == LinkState.NoControl || Buds.State == LinkState.Away);
            var fw = Buds.Get(Item.Firmware);
            VersionText.Text = Buds.Ready && fw?.Length >= 3 ? $"Firmware {fw[0]}.{fw[1]}.{fw[2]}" : "";
        }
    }
}
