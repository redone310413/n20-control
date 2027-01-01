using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace N20Control
{
    /// <summary>The icon next to the clock.</summary>
    sealed class Tray : IDisposable
    {
        [DllImport("user32")] static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string name);
        [DllImport("user32")] static extern uint GetDpiForWindow(IntPtr h);
        /// <summary>The size the taskbar really shows, so Windows doesn't have to stretch and blur the icon.</summary>
        static int IconSize { get { uint dpi = GetDpiForWindow(FindWindow("Shell_TrayWnd", null)); return dpi == 0 ? SystemInformation.SmallIconSize.Width : (int)Math.Round(16 * dpi / 96.0); } }

        readonly Core core;
        readonly NotifyIcon[] icons = { new NotifyIcon(), new NotifyIcon() };
        readonly string[] drawn = new string[2];

        public Tray(Core core, Action click, Action settings, Action quit)
        {
            this.core = core;
            var menu = new ContextMenuStrip();
            menu.Items.Add("All settings", null, (_, __) => settings());
            menu.Items.Add("Quit N20 Control", null, (_, __) => quit());
            foreach (var i in icons) { i.ContextMenuStrip = menu; i.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) click(); }; }
            core.Changed += Refresh;
            Refresh();
        }

        public static (int? left, int? right) Levels(Buds b) => b.Battery == null ? (b.WindowsBattery, b.WindowsBattery) : (Binder.Percent(b.Battery, 0), Binder.Percent(b.Battery, 1));

        void Refresh()
        {
            var b = core.Buds;
            var (l, r) = Levels(b);
            string how = core.Memory.Taskbar, style = core.Memory.TrayStyle;
            string P(int? x) => x == null ? "–" : x + "%";
            string tip = "MeloBuds N20\n" + (l == null && r == null ? Binder.Status(b).state : b.Battery == null ? "Battery " + P(l) : $"Left {P(l)}  Right {P(r)}");
            bool any = how != "icon" && (l ?? r) != null;
            // The earbuds style already shows both sides in one icon.
            bool two = any && how == "both" && style != "buds";
            if (!any) Show(0, "", null, null, tip);
            else if (two) { Show(0, style, null, r, tip); Show(1, style, l, null, tip); } // Windows puts a newer icon to the left
            else if (style == "buds") Show(0, style, l, r, tip);
            else { int? low = new[] { l, r }.Where(x => x != null).Min(); Show(0, style, low, low, tip); }
            if (!two && icons[1].Visible) icons[1].Visible = false;
        }

        void Show(int i, string style, int? l, int? r, string tip)
        {
            var n = icons[i];
            n.Text = tip;
            int size = IconSize;
            string key = $"{style} {l} {r} {size} {Theme.TaskbarLight} {Theme.Accent.color} {Theme.Accent.onLight}";
            if (drawn[i] != key)
            {
                var old = n.Icon;
                using (var b = TrayArt.Draw(style, l, r, size, Theme.TaskbarLight)) n.Icon = Icon.FromHandle(b.GetHicon());
                if (old != null) { DestroyIcon(old.Handle); old.Dispose(); }
                drawn[i] = key;
            }
            if (!n.Visible) n.Visible = true;
        }

        public void Dispose() { foreach (var i in icons) { i.Visible = false; i.Dispose(); } }
    }

    /// <summary>The pictures for the icon. All sizes are in sixteenths of the icon.</summary>
    static class TrayArt
    {
        public static readonly (string id, string name)[] Styles = { ("buds", "Earbuds"), ("ring", "Ring"), ("percent", "Percent"), ("bar", "Bar"), ("badge", "Badge") };

        /// <param name="l">Left level. With only one side given, the picture is for that side.</param>
        public static Bitmap Draw(string style, int? l, int? r, int size, bool light)
        {
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                float u = size / 16f;
                var ink = light ? Color.FromArgb(29, 29, 31) : Color.White;
                var faint = Color.FromArgb(light ? 70 : 90, ink);
                int? level = l ?? r;
                switch (level == null ? "" : style)
                {
                    case "": Bud(g, u, false, null, ink, ink); Bud(g, u, true, null, ink, ink); break;
                    case "buds": Bud(g, u, false, l, faint, Tint(l, light)); Bud(g, u, true, r, faint, Tint(r, light)); break;
                    case "ring": Ring(g, u, level.Value, r != null && l == null, faint, Tint(level, light), ink); break;
                    case "percent":
                        Digits(g, level.Value, new RectangleF(0, 0, size, 9 * u), ink);
                        Percent(g, u, Tint(level, light));
                        break;
                    case "bar":
                        Digits(g, level.Value, new RectangleF(0, 0, size, 10 * u), ink);
                        float h = (float)Math.Round(3 * u), y = size - h - (float)Math.Floor(u * 0.5f);
                        Pill(g, new RectangleF(0, y, size, h), faint);
                        Pill(g, new RectangleF(0, y, Math.Max(h, size * level.Value / 100f), h), Tint(level, light));
                        break;
                    default:
                        var c = Tint(level, light);
                        using (var p = Rounded(new RectangleF(0, 0, size, size), 9 * u)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
                        Digits(g, level.Value, new RectangleF(size >= 20 ? 2 : 1, 3 * u, size - (size >= 20 ? 4 : 2), 10 * u), Pale(c) ? Color.FromArgb(29, 20, 8) : Color.White);
                        break;
                }
            }
            return bmp;
        }

        public static System.Windows.Media.ImageSource Picture(string style, int? l, int? r, int size, bool light)
        {
            using (var b = Draw(style, l, r, size, light))
            using (var m = new System.IO.MemoryStream())
            {
                b.Save(m, System.Drawing.Imaging.ImageFormat.Png);
                m.Position = 0;
                return System.Windows.Media.Imaging.BitmapFrame.Create(m, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            }
        }

        /// <summary>The app's colour, or red when it is time to charge.</summary>
        static Color Tint(int? p, bool light) => p == null ? Color.Gray : p <= 20 ? light ? Color.FromArgb(215, 0, 21) : Color.FromArgb(255, 69, 58) : Own(light);
        static Color Own(bool light)
        {
            var c = Theme.Visible(Theme.Parse(light || Theme.Accent.id == "custom" ? Theme.Accent.onLight : Theme.Accent.color).Value, light ? System.Windows.Media.Color.FromRgb(0xEE, 0xEE, 0xEE) : System.Windows.Media.Color.FromRgb(0x20, 0x20, 0x20), 3);
            return Color.FromArgb(c.R, c.G, c.B);
        }
        static bool Pale(Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B > 140;

        /// <summary>One earbud, filled from the bottom of the stem up to its battery level.</summary>
        static void Bud(Graphics g, float u, bool right, int? level, Color empty, Color full)
        {
            using (var p = new GraphicsPath(FillMode.Winding))
            {
                p.AddEllipse(0.3f, 0.8f, 7, 7);
                using (var stem = Rounded(new RectangleF(4.3f, 4, 3, 11.2f), 3)) p.AddPath(stem, false);
                using (var m = new Matrix(right ? -u : u, 0, 0, u, right ? 16 * u : 0, 0)) p.Transform(m);
                using (var b = new SolidBrush(empty)) g.FillPath(b, p);
                if (level == null) return;
                float top = (15.2f - 14.4f * level.Value / 100) * u;
                g.SetClip(new RectangleF(0, top, 16 * u, 16 * u - top));
                using (var b = new SolidBrush(full)) g.FillPath(b, p);
                g.ResetClip();
            }
        }

        static void Ring(Graphics g, float u, int level, bool right, Color empty, Color full, Color ink)
        {
            var r = new RectangleF(1.1f * u, 1.1f * u, 13.8f * u, 13.8f * u);
            using (var t = new Pen(empty, 2.2f * u)) g.DrawEllipse(t, r);
            using (var t = new Pen(full, 2.2f * u)) if (level >= 100) g.DrawEllipse(t, r); else g.DrawArc(t, r, -90, level * 3.6f);
            using (var p = new GraphicsPath(FillMode.Winding))
            {
                p.AddEllipse(4.9f, 4.1f, 4.4f, 4.4f);
                using (var stem = Rounded(new RectangleF(7.3f, 6, 2, 6), 2)) p.AddPath(stem, false);
                using (var m = new Matrix(right ? -u : u, 0, 0, u, right ? 15.2f * u : 0.8f * u, 0)) p.Transform(m);
                using (var b = new SolidBrush(ink)) g.FillPath(b, p);
            }
        }

        static void Percent(Graphics g, float u, Color c)
        {
            using (var line = new Pen(c, 1.5f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (var b = new SolidBrush(c))
            {
                g.DrawLine(line, 9.9f * u, 10.6f * u, 6.1f * u, 15 * u);
                g.FillEllipse(b, 4 * u, 10 * u, 2.9f * u, 2.9f * u);
                g.FillEllipse(b, 9.1f * u, 12.8f * u, 2.9f * u, 2.9f * u);
            }
        }

        static void Pill(Graphics g, RectangleF r, Color c) { using (var p = Rounded(r, r.Height)) using (var b = new SolidBrush(c)) g.FillPath(b, p); }

        static GraphicsPath Rounded(RectangleF r, float d)
        {
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static void Digits(Graphics g, int value, RectangleF box, Color c)
        {
            using (var brush = new SolidBrush(c))
            {
                if (value >= 100) { Hundred(g, brush, Rectangle.Round(box)); return; }
                using (var path = new GraphicsPath())
                using (var font = new FontFamily("Segoe UI"))
                {
                    path.AddString(value.ToString(), font, (int)FontStyle.Bold, 100, PointF.Empty, StringFormat.GenericTypographic);
                    var b = path.GetBounds();
                    float k = Math.Min(box.Width * 0.94f / b.Width, box.Height / b.Height);
                    using (var m = new Matrix(k, 0, 0, k, box.X + box.Width / 2 - (b.X + b.Width / 2) * k, box.Y + box.Height / 2 - (b.Y + b.Height / 2) * k)) path.Transform(m);
                    g.FillPath(brush, path);
                }
            }
        }

        /// <summary>No font fits three digits in so few pixels, so these are drawn on whole pixels with a clear gap between them.</summary>
        static void Hundred(Graphics g, Brush brush, Rectangle box)
        {
            int line = Math.Max(2, (int)Math.Round(box.Width / 10.0)), one = line + 1, gap = Math.Max(1, box.Width / 15), zero = (box.Width - one - 2 * gap) / 2, high = box.Height;
            int x = box.X + (box.Width - one - 2 * gap - 2 * zero) / 2, y = box.Y;
            g.FillRectangle(brush, x + 1, y, line, high);
            g.FillRectangle(brush, x, y + 1, 1, line);
            for (int i = 0; i < 2; i++)
                using (var p = new GraphicsPath())
                {
                    float hole = Math.Max(1, zero - 2 * line), side = (zero - hole) / 2;
                    int left = x + one + gap + i * (zero + gap);
                    using (var o = Rounded(new RectangleF(left, y, zero, high), zero * 0.8f)) p.AddPath(o, false);
                    using (var o = Rounded(new RectangleF(left + side, y + line, hole, high - 2 * line), hole * 0.8f)) p.AddPath(o, false);
                    g.FillPath(brush, p);
                }
        }
    }
}
