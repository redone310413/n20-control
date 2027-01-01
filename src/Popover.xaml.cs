using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace N20Control
{
    /// <summary>The small window that opens from the taskbar and closes when you click elsewhere.</summary>
    public partial class Popover : Window
    {
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
        [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [StructLayout(LayoutKind.Sequential)] struct BarData { public int Size; public IntPtr Hwnd; public uint Msg, Edge; public int L, T, R, B; public IntPtr Param; }
        [DllImport("shell32")] static extern UIntPtr SHAppBarMessage(uint msg, ref BarData d);

        readonly Core core;
        readonly Binder ui;
        DateTime hidden;
        System.Drawing.Point anchor;
        internal bool Pinned; // tests keep it open

        internal Popover(Core core, Action more)
        {
            this.core = core;
            ui = new Binder(core);
            InitializeComponent();
            ui.Battery(BatteryRow);
            ui.Modes(ModeRow);
            ui.Strength(StrengthRow);
            ui.ScenePicker(SceneRow, "Scene");
            foreach (var p in Presets.All)
                ui.Choice(EqRow, "preset", p.Key, () => _ = core.Buds.Write(Item.Eq, p.Value.Encode()), () => ui.Has(Item.Eq) && ui.V(Item.Eq, 0) == p.Value.Index, () => ui.Has(Item.Eq), "Chip");
            ui.Choice(EqRow, "preset", "Custom", () => _ = core.Buds.Write(Item.Eq, EqCurve.Custom(core.Memory.Eq).Encode()), () => ui.Has(Item.Eq) && ui.V(Item.Eq, 0) == EqCurve.CustomIndex, () => ui.Has(Item.Eq), "Chip");
            ui.Add(() =>
            {
                // Everything keeps its place in every state, so the window never changes size.
                var b = core.Buds;
                var (state, title, text) = Binder.Status(b);
                StateText.Text = state; MessageTitle.Text = title; MessageText.Text = text;
                Message.Visibility = Binder.Show(!b.Ready);
                Controls.Visibility = b.Ready ? Visibility.Visible : Visibility.Hidden;
                StrengthNote.Text = ui.StrengthNote;
                FindButton.IsEnabled = b.AudioConnected && !b.Demo;
                FindButton.Content = core.Sound.Playing ? "Stop the sound" : "Find my earbuds";
            });
            FindButton.Click += (_, __) =>
            {
                if (!core.Sound.Playing) { Pinned = true; bool go = Sheet.Ask(this, "Find my earbuds", "This plays a loud beep. Take the earbuds out of your ears first.", "Play sound", "Cancel"); Pinned = false; if (!go) return; }
                core.ToggleSound();
            };
            MoreButton.Click += (_, __) => { Hide(); more(); };
            core.Changed += ui.Refresh;
            SourceInitialized += (_, __) => { var h = Handle; SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80); Theme.Dress(this, true); }; // not in Alt+Tab
            SizeChanged += (_, __) => Place();
            Deactivated += (_, __) => { if (!Pinned) { hidden = DateTime.UtcNow; Hide(); } };
            KeyDown += (_, e) => { if (e.Key == Key.Escape) Hide(); };
            ui.Refresh();
        }

        IntPtr Handle => new WindowInteropHelper(this).Handle;

        public void Toggle()
        {
            // Clicking the taskbar already closed it by taking the focus; that click must not open it again.
            if (IsVisible) { Hide(); return; }
            if ((DateTime.UtcNow - hidden).TotalMilliseconds < 350) return;
            Open();
        }

        public void Open()
        {
            anchor = Forms.Cursor.Position;
            ui.Refresh();
            Show();
            Place();
            Activate();
            SetForegroundWindow(Handle);
        }

        /// <summary>Above the clicked taskbar spot, or in the corner by the clock.</summary>
        void Place()
        {
            if (Handle == IntPtr.Zero || ActualHeight == 0) return;
            var scr = Forms.Screen.FromPoint(anchor);
            var a = scr.WorkingArea; var f = scr.Bounds;
            double k = PresentationSource.FromVisual(this)?.CompositionTarget.TransformToDevice.M11 ?? 1;
            int w = (int)(ActualWidth * k), h = (int)(ActualHeight * k), gap = (int)(10 * k), bar = (int)(48 * k);
            var d = new BarData { Size = Marshal.SizeOf<BarData>() };
            bool autoHide = ((ulong)SHAppBarMessage(4, ref d) & 1) != 0;
            bool top = a.Top > f.Top;
            int bottom = a.Bottom - (autoHide && a.Bottom == f.Bottom ? bar : 0);
            bool onBar = top ? anchor.Y < a.Top : anchor.Y >= f.Bottom - bar;
            int x = onBar ? anchor.X - w / 2 : a.Right - w - gap;
            x = Math.Max(a.Left + gap, Math.Min(x, a.Right - w - gap));
            SetWindowPos(Handle, IntPtr.Zero, x, top ? a.Top + gap : bottom - h - gap, 0, 0, 0x0001 | 0x0004 | 0x0010);
        }
    }
}
