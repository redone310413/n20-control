using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace N20Control
{
    /// <summary>--pictures: draws the screenshots of the README from the real windows, with pretend earbuds.</summary>
    static class Pictures
    {
        sealed class Shot { public BitmapSource Image; public double W, H; }

        public static async Task Draw(string dir)
        {
            Directory.CreateDirectory(dir);
            var core = new Core(Path.Combine(Path.GetTempPath(), "N20Control-pictures"));
            var m = core.Memory;
            void Look(string theme, string accent, string custom = "#AF6BFF") { m.Theme = theme; m.Accent = accent; m.Custom = custom; Theme.Apply(m); core.Notify(); }
            m.Eq = new[] { 5, 4, 2, 0, -1, 0, 1, 2, 3, 3 };
            Look("dark", "orange");
            var w = new MainWindow(core) { ShowActivated = false, Left = -6000, WindowStartupLocation = WindowStartupLocation.Manual, Width = 860 };
            w.Show();
            var pop = new Popover(core, () => { }) { Pinned = true, ShowActivated = false };
            pop.Show();
            pop.Left = -6000;
            await core.Buds.StartDemo(new DemoLink());
            RadioButton B(Panel p, string t) => p.Children.OfType<RadioButton>().First(x => (string)x.Content == t);
            async Task<Shot> Page(int n, double height) { w.GoTo(n); w.Height = height; w.FindButton.IsEnabled = true; await Task.Delay(250); return Take(w.Root, 0); }
            async Task<Shot> Small() { pop.FindButton.IsEnabled = true; await Task.Delay(250); pop.FindButton.IsEnabled = true; await Task.Delay(50); return Take(pop.Root, 14); }
            void Alone(string name, Shot s) => Save(Path.Combine(dir, name + ".png"), s.W + 48, s.H + 52, null, (s, 24, 20));

            B(w.SceneRow, "Commute").IsChecked = true;
            await Task.Delay(1800);
            var big = await Page(0, 600); var small = await Small();
            Save(Path.Combine(dir, "overview.png"), 1324, 716, new LinearGradientBrush(Color.FromRgb(0xFF, 0xB0, 0x6B), Color.FromRgb(0xC9, 0x4B, 0x1E), 45), (big, 52, 58), (small, 936, 52));
            Alone("touch", await Page(2, 600)); Alone("find", await Page(3, 600)); Alone("settings", await Page(4, 660));
            w.EqSliders[0].Value = 4; w.EqSliders[0].Value = 5;
            await Task.Delay(1800);
            Alone("equalizer", await Page(1, 600));
            Look("light", "blue");
            Alone("preferences", await Page(5, 880));

            B(w.PresetRow, "Default").IsChecked = true;
            await Task.Delay(1500);
            Look("dark", "green"); var a = await Small();
            B(w.ModeRow, "Transparency").IsChecked = true; Look("light", "blue"); await Task.Delay(1800); var b = await Small();
            B(w.ModeRow, "Noise cancelling").IsChecked = true; B(w.SceneRow, "Indoor").IsChecked = true; Look("dark", "custom"); await Task.Delay(1800); var c = await Small();
            double step = a.W + 28;
            Save(Path.Combine(dir, "colors.png"), step * 3 + 28, a.H + 56, null, (a, 28, 22), (b, 28 + step, 22), (c, 28 + 2 * step, 22));

            Look("dark", "orange");
            Save(Path.Combine(dir, "taskbar.png"), 860, 170, null, (Icons(), 20, 16));
            w.Close(); pop.Close();
        }

        static Shot Take(FrameworkElement r, double pad)
        {
            double W = r.ActualWidth + 2 * pad, H = r.ActualHeight + 2 * pad;
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen())
            {
                var box = new RectangleGeometry(new Rect(0, 0, W, H), 12, 12);
                dc.PushClip(box);
                dc.DrawRectangle((Brush)Application.Current.Resources["Bg"], null, box.Rect);
                var all = new Rect(0, 0, r.ActualWidth, r.ActualHeight);
                dc.DrawRectangle(new VisualBrush(r) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(pad, pad, all.Width, all.Height) }, null, new Rect(pad, pad, all.Width, all.Height));
                dc.Pop();
                dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(50, 128, 128, 128)), 1), new Rect(0.5, 0.5, W - 1, H - 1), 11.5, 11.5);
            }
            return new Shot { Image = Render(v, W, H), W = W, H = H };
        }

        /// <summary>The five taskbar icons side by side, enlarged.</summary>
        static Shot Icons()
        {
            const double W = 820, H = 126;
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen())
            {
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), null, new Rect(0, 0, W, H), 12, 12);
                for (int i = 0; i < TrayArt.Styles.Length; i++)
                {
                    double x = W * (i + 0.5) / TrayArt.Styles.Length;
                    dc.DrawImage(TrayArt.Picture(TrayArt.Styles[i].id, 85, 85, 112, false), new Rect(x - 28, 20, 56, 56));
                    var t = new FormattedText(TrayArt.Styles[i].name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 14, Brushes.Gainsboro, 2);
                    dc.DrawText(t, new Point(x - t.Width / 2, 90));
                }
            }
            return new Shot { Image = Render(v, W, H), W = W, H = H };
        }

        static void Save(string file, double width, double height, Brush back, params (Shot shot, double x, double y)[] parts)
        {
            var all = new ContainerVisual();
            if (back != null) { var b = new DrawingVisual(); using (var dc = b.RenderOpen()) dc.DrawRoundedRectangle(back, null, new Rect(0, 0, width, height), 20, 20); all.Children.Add(b); }
            foreach (var (s, x, y) in parts)
            {
                var v = new DrawingVisual { Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 5, Direction = 270, Opacity = 0.4 } };
                using (var dc = v.RenderOpen()) dc.DrawImage(s.Image, new Rect(x, y, s.W, s.H));
                all.Children.Add(v);
            }
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(Render(all, width, height)));
            using (var f = File.Create(file)) enc.Save(f);
        }

        static RenderTargetBitmap Render(Visual v, double w, double h)
        {
            var b = new RenderTargetBitmap((int)Math.Round(w * 2), (int)Math.Round(h * 2), 192, 192, PixelFormats.Pbgra32);
            b.Render(v); b.Freeze();
            return b;
        }
    }
}
