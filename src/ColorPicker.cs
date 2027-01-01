using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace N20Control
{
    /// <summary>A small flyout: a field of shades, a hue bar and the colour's code. Reports every change while it is open.</summary>
    sealed class ColorPicker : Popup
    {
        const double W = 228, H = 140;
        double hue, sat, val;
        bool filling;
        readonly Action<string> changed;
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        readonly SolidColorBrush pure = new SolidColorBrush(), now = new SolidColorBrush();
        readonly Ellipse knob = new Ellipse { Width = 18, Height = 18, Stroke = Brushes.White, StrokeThickness = 3, IsHitTestVisible = false, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 5, ShadowDepth = 1, Opacity = 0.45 } };
        internal readonly Slider Hue = new Slider { Maximum = 360, SmallChange = 2, LargeChange = 15, Margin = new Thickness(0, 12, 0, 12) };
        internal readonly TextBox Code = new TextBox { MaxLength = 7, Width = 92 };

        public ColorPicker(UIElement target, Action<string> changed, Action closed)
        {
            this.changed = changed;
            PlacementTarget = target; Placement = PlacementMode.Bottom; VerticalOffset = 8; HorizontalOffset = -(W + 30 - 34);
            StaysOpen = false; AllowsTransparency = true; PopupAnimation = PopupAnimation.Fade;
            timer.Tick += (_, __) => Send();
            Closed += (_, __) => { if (timer.IsEnabled) Send(); closed(); };

            var field = new Grid { Width = W, Height = H, Cursor = Cursors.Cross, Background = Brushes.Transparent };
            foreach (var b in new Brush[] { pure, new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0), new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) })
                field.Children.Add(new Border { CornerRadius = new CornerRadius(8), Background = b });
            var canvas = new Canvas(); canvas.Children.Add(knob); field.Children.Add(canvas);
            void Move(Point p) { sat = Math.Max(0, Math.Min(1, p.X / W)); val = 1 - Math.Max(0, Math.Min(1, p.Y / H)); Changed(); }
            field.MouseLeftButtonDown += (_, e) => { field.CaptureMouse(); Move(e.GetPosition(field)); e.Handled = true; };
            field.MouseMove += (_, e) => { if (field.IsMouseCaptured) Move(e.GetPosition(field)); };
            field.MouseLeftButtonUp += (_, __) => field.ReleaseMouseCapture();

            Hue.Style = (Style)Application.Current.FindResource("Hue");
            AutomationProperties.SetName(Hue, "Hue");
            Hue.ValueChanged += (_, __) => { if (filling) return; hue = Hue.Value; Changed(); };

            AutomationProperties.SetName(Code, "Color code");
            Code.TextChanged += (_, __) => { if (!filling && Theme.Parse(Code.Text) is Color c) { Load(c, false); timer.Start(); } };
            Code.KeyDown += (_, e) => { if (e.Key == Key.Enter) IsOpen = false; };
            Code.LostKeyboardFocus += (_, __) => Show(true);

            var row = new DockPanel();
            DockPanel.SetDock(Code, Dock.Right);
            row.Children.Add(Code);
            row.Children.Add(new Border { Height = 32, CornerRadius = new CornerRadius(8), Background = now, Margin = new Thickness(0, 0, 10, 0) });
            var all = new StackPanel { Width = W };
            all.Children.Add(field); all.Children.Add(Hue); all.Children.Add(row);
            var box = new Border { Margin = new Thickness(14), Padding = new Thickness(14), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Child = all, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Opacity = 0.35 } };
            box.SetResourceReference(Border.BackgroundProperty, "Menu"); box.SetResourceReference(Border.BorderBrushProperty, "Hair");
            box.KeyDown += (_, e) => { if (e.Key == Key.Escape) { IsOpen = false; e.Handled = true; } };
            Child = box;
        }

        public void Open(string code) { Load(Theme.Parse(code) ?? Colors.MediumPurple, true); IsOpen = true; }

        void Changed() { Show(true); if (!timer.IsEnabled) timer.Start(); }
        void Send() { timer.Stop(); changed(Theme.Code(FromHsv(hue, sat, val))); }

        void Load(Color c, bool text)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
            if (d > 0) hue = (max == r ? (g - b) / d + 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4) % 6 * 60; // greys keep the last hue
            sat = max == 0 ? 0 : d / max; val = max;
            Show(text);
        }

        void Show(bool text)
        {
            var c = FromHsv(hue, sat, val);
            pure.Color = FromHsv(hue, 1, 1); now.Color = c; knob.Fill = now;
            Canvas.SetLeft(knob, sat * W - 9); Canvas.SetTop(knob, (1 - val) * H - 9);
            filling = true; Hue.Value = hue; if (text) Code.Text = Theme.Code(c); filling = false;
        }

        internal static Color FromHsv(double h, double s, double v)
        {
            byte F(double n) { double k = (n + h / 60) % 6; return (byte)Math.Round(255 * (v - v * s * Math.Max(0, Math.Min(1, Math.Min(k, 4 - k))))); }
            return Color.FromRgb(F(5), F(3), F(1));
        }

        /// <summary>The button that opens the picker: a colour wheel with the chosen colour in the middle.</summary>
        public static Brush Wheel(Color middle)
        {
            const int n = 88;
            var px = new byte[n * n * 4];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    double dx = x - (n - 1) / 2.0, dy = y - (n - 1) / 2.0, far = Math.Sqrt(dx * dx + dy * dy) / (n / 2.0), mix = Math.Max(0, Math.Min(1, (far - 0.56) * 22));
                    var w = FromHsv((Math.Atan2(dy, dx) * 180 / Math.PI + 450) % 360, 0.85, 1);
                    int i = (y * n + x) * 4;
                    px[i] = (byte)(middle.B + (w.B - middle.B) * mix); px[i + 1] = (byte)(middle.G + (w.G - middle.G) * mix); px[i + 2] = (byte)(middle.R + (w.R - middle.R) * mix); px[i + 3] = 255;
                }
            var b = new ImageBrush(BitmapSource.Create(n, n, 96, 96, PixelFormats.Bgra32, null, px, n * 4));
            b.Freeze();
            return b;
        }
    }
}
