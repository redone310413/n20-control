using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace N20Control
{
    static class SelfTest
    {
        static string Hex(byte[] b) => BitConverter.ToString(b).Replace("-", "").ToLowerInvariant();
        static byte[] Un(string s) => Enumerable.Range(0, s.Length / 2).Select(i => Convert.ToByte(s.Substring(i * 2, 2), 16)).ToArray();

        public static async Task<int> Run(Core core, string dir, TextWriter log)
        {
            int failed = 0;
            void Check(string what, bool ok) { log.WriteLine((ok ? "ok   " : "FAIL ") + what); log.Flush(); if (!ok) failed++; }
            bool Refuses(Action a) { try { a(); return false; } catch (InvalidOperationException) { return true; } }

            // Bytes documented by projects that tested them on real QCY earbuds.
            Check("read noise frame", Hex(Rcsp.Read(1, Item.Noise)) == "fedcbac0ff000401fe0117ef");
            Check("adaptive frame", Hex(Rcsp.Write(1, Item.Noise, new byte[] { 1, 5, 0 })) == "fedcbac0ff0006011703010500ef");
            Check("off frame", Hex(Rcsp.Write(1, Item.Noise, new byte[] { 2, 0, 0 })) == "fedcbac0ff0006011703020000ef");
            Check("30 minute timer frame", Hex(Rcsp.Write(1, Item.Timer, new byte[] { 30, 0, 0, 0 })) == "fedcbac0ff00070114041e000000ef");
            Check("acknowledge frame", Hex(Rcsp.Ack(new Frame { Op = 0xC4, Sn = 7 })) == "fedcba00c400020007ef");
            foreach (byte bad in new byte[] { 1, 2, 3, 0x0D, 0x18, 0x25, 0x26 }) Check($"refuses item {bad:X2}", Refuses(() => Rcsp.Write(1, bad, new byte[0])));
            Check("refuses power-off timer", Refuses(() => Rcsp.Write(1, Item.Timer, new byte[4])));

            var rd = new FrameReader();
            var two = Un("00fefedcba00ff00070001170301 0102efc2".Replace(" ", "")).Concat(Un("fedcbac0c4000107ef")).ToArray();
            var got = two.SelectMany(b => rd.Feed(new[] { b })).ToList();
            Check("frames from single bytes with noise around", got.Count == 2 && Hex(got[0].Data) == "1703010102" && got[1].WantsAnswer && got[1].Sn == 7);
            var c = EqCurve.Custom(new[] { 3, 0, 0, 0, -9, 0, 0, 0, 0, 0 });
            Check("custom EQ bytes", Hex(c.Encode()).StartsWith("ffd4fe" + "1f002c01460002" + "3e000000460002") && c.Encode().Length == 73);
            Check("EQ clamps and round-trips", EqCurve.Decode(c.Encode()).SliderGains().SequenceEqual(new[] { 3, 0, 0, 0, -8, 0, 0, 0, 0, 0 }));
            Check("presets round-trip", Presets.All.All(p => Hex(EqCurve.Decode(p.Value.Encode()).Encode()) == Hex(p.Value.Encode())));
            var ad = Advert.Parse(Un("4d4aad806e5e5c005c9a0fac8460b0a48902ac84602ba589"));
            Check("advert", ad.Model == 0x4D4A && ad.Mac1 == 0x84AC6089A4B0 && ad.Mac2 == 0x84AC6089A52B && ad.Battery[0] == 94 && ad.HasBattery);

            await Updates(Check);
            await Install(Check);

            // The whole app against pretend earbuds.
            int page = 0;
            var w = new MainWindow(core) { ShowActivated = false, Left = -4000, WindowStartupLocation = WindowStartupLocation.Manual };
            w.Show();
            var pop = new Popover(core, () => { }) { Pinned = true, ShowActivated = false };
            pop.Show();
            async Task Snap(int p, string name) { w.GoTo(page = p); await Task.Delay(150); Picture(w.Root, Path.Combine(dir, name + ".png")); }
            Check("starts by showing it is not ready", !w.Buds.Ready && w.Banner.Visibility == Visibility.Visible && pop.Message.Visibility == Visibility.Visible && pop.Controls.Visibility == Visibility.Hidden);
            await Snap(0, "waiting"); Picture(pop.Root, Path.Combine(dir, "small-waiting.png"));
            double tall = pop.ActualHeight;
            async Task SameSize(string when) { await Task.Delay(60); Check("small window keeps its size: " + when, Math.Abs(pop.ActualHeight - tall) < 0.6); }
            var demo = new DemoLink();
            await w.Buds.StartDemo(demo);
            Check("ready, banner gone", w.Buds.Ready && w.Banner.Visibility == Visibility.Collapsed && pop.Controls.Visibility == Visibility.Visible);
            RadioButton B(Panel p, string t) => p.Children.OfType<RadioButton>().First(x => (string)x.Content == t);
            await SameSize("adaptive"); Picture(pop.Root, Path.Combine(dir, "small-adaptive.png"));
            string Dev(byte i) => Hex(demo.Values[i]);
            Check("shows adaptive", B(w.ModeRow, "Noise cancelling").IsChecked == true && B(w.SceneRow, "Adaptive").IsChecked == true && !B(w.StrengthRow, "Weak").IsEnabled && w.StrengthNote.Text == "Set automatically");
            Check("one earbud is recognised", Binder.Only(new byte[] { 100, 0, 0 }) == "Left" && Binder.Only(new byte[] { 0, 0x80 | 50, 0 }) == "Right" && Binder.Only(new byte[] { 90, 85, 0 }) == null && Binder.Only(null) == null && Binder.Only(new byte[3]) == null);
            Check("battery text", w.Gauges[0].Percent == 90 && w.Gauges[2].Percent == 70 && w.Gauges[2].Charging && !w.Gauges[0].Charging);

            B(w.SceneRow, "Commute").IsChecked = true;
            await Task.Delay(1300);
            Check("commuting reaches earbuds", Dev(Item.Noise) == "010202" && B(w.StrengthRow, "Strong").IsEnabled && B(w.StrengthRow, "Strong").IsChecked == true);
            B(w.StrengthRow, "Weak").IsChecked = true; B(w.ModeRow, "Transparency").IsChecked = true; B(w.ModeRow, "Off").IsChecked = true; B(w.ModeRow, "Noise cancelling").IsChecked = true;
            await Task.Delay(6500);
            Check("fast clicks end on the last one", Dev(Item.Noise) == "010200" && B(w.ModeRow, "Noise cancelling").IsChecked == true);
            Check("small window follows", B(pop.ModeRow, "Noise cancelling").IsChecked == true && B(pop.SceneRow, "Commute").IsChecked == true && B(pop.StrengthRow, "Weak").IsChecked == true);
            await SameSize("commuting"); Picture(pop.Root, Path.Combine(dir, "small-commuting.png"));
            await Snap(0, "noise");
            B(pop.ModeRow, "Transparency").IsChecked = true;
            await Task.Delay(3800);
            Check("small window controls earbuds", Dev(Item.Noise) == "030104" && B(w.ModeRow, "Transparency").IsChecked == true && B(pop.SceneRow, "Noisy").IsChecked == false);
            await SameSize("transparency");
            await Snap(0, "transparency");

            B(w.PresetRow, "Rock").IsChecked = true;
            await Task.Delay(1500);
            Check("rock preset", demo.Values[Item.Eq][0] == 4 && B(pop.EqRow, "Rock").IsChecked == true);
            w.EqSliders[0].Value = 5; w.EqSliders[9].Value = -4; w.EqSliders[5].Value = 2;
            await Task.Delay(2000);
            var g = EqCurve.Decode(demo.Values[Item.Eq]);
            Check("sliders become my sound", g.Index == 255 && g.Master == -5 && g.SliderGains()[9] == -4 && B(w.PresetRow, "Custom").IsChecked == true);
            await Snap(1, "equalizer");

            string Shown(byte k) => (string)((ComboBoxItem)w.Slots[k].SelectedItem)?.Content;
            void PickKey(byte k, string t) => w.Slots[k].SelectedItem = w.Slots[k].Items.Cast<ComboBoxItem>().First(x => (string)x.Content == t);
            Check("touch table read", Shown(10) == "Noise control");
            PickKey(1, "Volume up");
            PickKey(2, "Volume down");
            await Task.Delay(1500);
            Check("two quick touch changes both arrive", Dev(Item.Keys).StartsWith("01050206") && Shown(1) == "Volume up");
            await Snap(2, "touch");
            await Snap(3, "find");
            void Pick(string row, string option) => B((Panel)((Border)w.Rows[row]).Child, option).IsChecked = true;
            w.Ask = _ => false;
            void Click(string row) { var t = (CheckBox)w.Rows[row]; t.IsChecked = !t.IsChecked; t.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); }
            Click("Game mode");
            await Task.Delay(300);
            Check("cancelled restart changes nothing", Dev(Item.GameConfig) == "0000" && ((CheckBox)w.Rows["Game mode"]).IsChecked == false);
            w.Ask = _ => true;
            Click("Game mode"); Click("Connect two devices"); Click("Sleep mode");
            ((Slider)w.Rows["Left / right balance"]).Value = 40; Pick("Beep volume", "High"); Pick("Switch off when disconnected", "Never"); Pick("Sleep timer", "30 min");
            await Task.Delay(1700);
            Check("settings reach earbuds", Dev(Item.GameConfig) == "0100" && Dev(Item.Multipoint) == "00" && Dev(Item.Sleep) == "01" && Dev(Item.Balance) == "28" && Dev(Item.BeepVolume) == "0808" && Dev(Item.AutoOff) == "ffff" && Dev(Item.Timer) == "1e000000");
            await Snap(4, "settings");
            await Snap(5, "preferences");
            var box = new CheckBox(); System.Windows.Automation.AutomationProperties.SetName(box, "Open when I sign in");
            var ask = Sheet.Preview("Install N20 Control?", "Version 1.1.0. An unofficial app for the QCY MeloBuds N20. It installs just for you and updates itself from GitHub.", "Install", "Use without installing", box);
            ask.ShowActivated = false; ask.WindowStartupLocation = WindowStartupLocation.Manual; ask.Left = -4000; ask.Show();
            await Task.Delay(150); Picture((FrameworkElement)ask.Content, Path.Combine(dir, "install.png")); ask.Close();
            Pick("Appearance", "Light");
            Check("light theme is applied and saved", !Theme.Dark && core.Memory.Theme == "light");
            B((Panel)w.Rows["Color"], "Blue").IsChecked = true;
            Check("colour changes", Theme.Accent.id == "blue" && ((SolidColorBrush)Application.Current.Resources["Accent"]).Color == Color.FromRgb(0x0A, 0x74, 0xE8));
            await Snap(5, "light-preferences");
            await Snap(1, "light-equalizer"); await Snap(0, "light-noise");
            B((Panel)w.Rows["Color"], "Green").IsChecked = true;
            Check("green is applied", Theme.Accent.id == "green" && Application.Current.Resources["Good"].ToString() == Application.Current.Resources["Accent"].ToString());
            B((Panel)w.Rows["Color"], "Custom").IsChecked = true;
            w.Picker.Open(core.Memory.Custom);
            w.Picker.Code.Text = "#12"; w.Picker.Code.Text = "e0457b";
            await Task.Delay(200);
            Check("typed custom colour is applied", core.Memory.Accent == "custom" && core.Memory.Custom == "#E0457B" && Theme.Accent.color == "#E0457B");
            w.Picker.Hue.Value = 200;
            await Task.Delay(200);
            Check("hue bar changes the colour", core.Memory.Custom != "#E0457B" && Theme.Parse(core.Memory.Custom).Value.B > 200);
            w.Picker.IsOpen = false;
            bool codes = true, seen = true;
            foreach (string hex in new[] { "#000000", "#FFFFFF", "#808080", "#3E3E3E", "#DEDEDE", "#FF0000", "#00FF00", "#0000FF", "#FFFF00", "#123456", "#616161" })
                foreach (string t in new[] { "dark", "light" })
                {
                    core.Memory.Custom = hex; core.Memory.Theme = t; Theme.Apply(core.Memory);
                    w.Picker.Open(hex); codes &= w.Picker.Code.Text == hex; w.Picker.IsOpen = false;
                    Color fill = Theme.Parse(Theme.Accent.color).Value;
                    seen &= Theme.Contrast(fill, Theme.Parse(Theme.Accent.text).Value) >= 3.5 && !Theme.Blends(fill, t == "dark") && (hex != "#FF0000" || Theme.Accent.color == hex);
                }
            Check("color codes survive the picker", codes);
            Check("any custom colour stays readable", seen);
            core.Memory.Theme = "dark"; core.Memory.Accent = "orange"; Theme.Apply(core.Memory);

            // Every icon style, level, size and taskbar colour must draw something and stay inside its square.
            bool art = true;
            foreach (var st in TrayArt.Styles) foreach (int n in new[] { 16, 18, 20, 24, 32, 48 }) foreach (int p in new[] { 1, 9, 20, 85, 99, 100 }) foreach (bool lt in new[] { true, false })
                using (var b = TrayArt.Draw(st.id, p, p, n, lt)) { int ink = 0; for (int x = 0; x < n; x++) for (int y = 0; y < n; y++) if (b.GetPixel(x, y).A > 60) ink++; art &= b.Width == n && ink > n; }
            Check("all icon styles draw", art);
            var mem = Path.Combine(dir, "memory-test.txt");
            new Store(mem) { Theme = "light", Accent = "custom", Custom = "#123ABC", TrayStyle = "ring", Taskbar = "both", AutoUpdate = false, Eq = new[] { 1, 2, 3, 4, 5, 6, 7, 8, -8, 0 }, Lat = 1.5 }.Save();
            var m2 = new Store(mem);
            Check("preferences are remembered", m2.Theme == "light" && m2.Accent == "custom" && m2.Custom == "#123ABC" && m2.TrayStyle == "ring" && m2.Taskbar == "both" && !m2.AutoUpdate && m2.Eq[8] == -8 && m2.Lat == 1.5 && m2.Seen == null);
            log.WriteLine(failed == 0 ? "ALL PASSED" : failed + " FAILED");
            return failed;
        }

        public static async Task<int> Hardware(Core core, StreamWriter log)
        {
            int failed = 0;
            var b = core.Buds;
            b.Run();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!b.Ready && clock.Elapsed.TotalSeconds < 50) { await Task.Delay(250); if (b.State == LinkState.NoControl) b.RetryNow(); }
            log.WriteLine($"ready={b.Ready} after {clock.Elapsed.TotalSeconds:F1}s over {b.LinkName}; {b.LastError}");
            if (!b.Ready) return 1;
            foreach (var i in Item.Readable) log.WriteLine($"item {i:X2} = {(b.Get(i) is byte[] v ? Hex(v) : "no answer")}");
            byte[] noise = (byte[])b.Get(Item.Noise)?.Clone(), eq = (byte[])b.Get(Item.Eq)?.Clone();
            async Task Try(string what, byte item, byte[] v, int compare)
            {
                await b.Write(item, v);
                await Task.Delay(400);
                // Write shows our value first; only a fresh answer from the earbuds counts.
                b.Values.Remove(item);
                await b.Refetch(item);
                await Task.Delay(500);
                var got = b.Get(item);
                bool ok = got != null && got.Take(compare).SequenceEqual(v.Take(compare));
                log.WriteLine($"{(ok ? "ok   " : "FAIL ")}{what}: sent {Hex(v)} got {(got == null ? "nothing" : Hex(got))}");
                if (!ok) failed++;
            }
            if (noise != null)
            {
                foreach (var h in new[] { "010500", "010302", "010102", "010200", "010400", "030104", "020000" }) await Try("noise", Item.Noise, Un(h), 3);
                await Try("noise put back", Item.Noise, noise, 3);
            }
            if (eq != null)
            {
                var rock = Presets.All[3].Value.Encode(); await Try("EQ rock", Item.Eq, rock, rock.Length);
                var mine = EqCurve.Custom(new[] { 2, 1, 0, 0, 0, 0, 0, 0, 1, 2 }).Encode(); await Try("EQ custom", Item.Eq, mine, mine.Length);
                await Try("EQ put back", Item.Eq, eq, eq.Length);
            }
            log.WriteLine($"done after {clock.Elapsed.TotalSeconds:F1}s, {failed} failed");
            return failed;
        }

        static void Picture(FrameworkElement r, string file)
        {
            var bmp = new RenderTargetBitmap((int)(r.ActualWidth * 1.5), (int)(r.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
            var back = new DrawingVisual();
            using (var dc = back.RenderOpen())
            {
                var all = new Rect(0, 0, r.ActualWidth, r.ActualHeight);
                dc.DrawRectangle((Brush)Application.Current.Resources["Bg"], null, all);
                dc.DrawRectangle(new VisualBrush(r) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = all }, null, all);
            }
            bmp.Render(back);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var f = File.Create(file)) enc.Save(f);
        }

        /// <summary>The updater against a pretend GitHub on this computer.</summary>
        static async Task Updates(Action<string, bool> check)
        {
            string dir = Path.Combine(Path.GetTempPath(), "N20Control-update-" + Guid.NewGuid().ToString("N")), exe = Path.Combine(dir, "N20Control.exe"), host = "http://localhost:47820/";
            Directory.CreateDirectory(dir);
            byte[] fresh = { 1, 2, 3, 4 };
            string good; using (var sha = System.Security.Cryptography.SHA256.Create()) good = Hex(sha.ComputeHash(fresh));
            string tag = "v2.0.0", digest = good; bool none = false;
            using (var web = new System.Net.HttpListener())
            {
                web.Prefixes.Add(host); web.Start();
                _ = Task.Run(async () =>
                {
                    while (true)
                    {
                        System.Net.HttpListenerContext c;
                        try { c = await web.GetContextAsync(); } catch { return; }
                        string path = c.Request.Url.AbsolutePath;
                        if (path == "/releases/latest") c.Response.Redirect(host + (none ? "releases" : "releases/tag/" + tag));
                        bool isFile = path == $"/releases/download/{tag}/N20Control.exe";
                        c.Response.Close(c.Request.HttpMethod == "HEAD" ? new byte[0] : path.EndsWith(".sha256") ? System.Text.Encoding.ASCII.GetBytes(digest + "\r\n") : isFile ? fresh : new byte[0], false);
                    }
                });
                async Task<Updater> Go() { File.WriteAllBytes(exe, new byte[] { 9 }); var u = new Updater(host + "releases", exe, new Version(1, 1, 0, 0)); await u.Check(); return u; }
                bool Untouched() => File.ReadAllBytes(exe).Length == 1 && !File.Exists(exe + ".new");
                var a = await Go();
                check("update is installed", a.State == UpdateState.Ready && a.NewVersion == "2.0.0" && File.ReadAllBytes(exe).SequenceEqual(fresh));
                a.CleanUp();
                check("old version is cleaned up", !File.Exists(exe + ".old"));
                digest = new string('0', 64); check("damaged update is refused", (await Go()).State == UpdateState.Failed && Untouched());
                digest = ""; check("update without a fingerprint is refused", (await Go()).State == UpdateState.Failed && Untouched());
                digest = good; tag = "v9/../x"; check("odd release name is refused", (await Go()).State == UpdateState.Failed && Untouched());
                tag = "v1.1.0"; check("same version is left alone", (await Go()).State == UpdateState.Latest && Untouched());
                tag = "v1.0.9"; check("older version is left alone", (await Go()).State == UpdateState.Latest && Untouched());
                none = true; check("no releases yet", (await Go()).State == UpdateState.NoReleases && Untouched());
            }
            check("offline is handled", await Offline(exe));
            Directory.Delete(dir, true);
        }
        static async Task<bool> Offline(string exe) { var u = new Updater("http://localhost:47821", exe, new Version(1, 0, 0)); await u.Check(); return u.State == UpdateState.Failed; }

        /// <summary>A real install and uninstall, under another name and in a temporary folder.</summary>
        static async Task Install(Action<string, bool> check)
        {
            string root = Path.Combine(Path.GetTempPath(), "N20Control-setup-" + Guid.NewGuid().ToString("N")), id = "N20ControlTest", menu = Path.Combine(root, "menu"), data = Path.Combine(root, "data");
            Directory.CreateDirectory(menu); Directory.CreateDirectory(data);
            File.WriteAllText(Path.Combine(data, "memory.txt"), "");
            var s = new Setup(id, Path.Combine(root, "app"), menu, data);
            Microsoft.Win32.RegistryKey Entry() => Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + id);
            s.Install(); s.OpenAtLogin = true;
            using (var k = Entry()) check("installed and listed in Windows", s.IsInstalled && File.Exists(Path.Combine(menu, "N20 Control.lnk")) && (string)k?.GetValue("DisplayVersion") == Setup.Version.ToString(3) && s.OpenAtLogin);
            s.Uninstall(true);
            for (int i = 0; i < 60 && Directory.Exists(s.Dir); i++) await Task.Delay(100);
            using (var k = Entry()) check("uninstalled without leftovers", k == null && !Directory.Exists(s.Dir) && !Directory.Exists(data) && Directory.GetFiles(menu).Length == 0 && !s.OpenAtLogin);
            Directory.Delete(root, true);
        }
    }
}
