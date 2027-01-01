using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace N20Control
{
    public partial class App : Application
    {
        [DllImport("user32")] static extern bool AllowSetForegroundWindow(int pid);
        const string Name = "N20Control.";
        Mutex single;
        EventWaitHandle show, quit;
        Core core; Tray tray; Popover popover; MainWindow main;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            bool Has(string a) => e.Args.Contains(a);
            if (Has("--selftest") || Has("--hwtest")) { RunTests(e.Args.Last(), Has("--hwtest")); return; }

            if (Has("--pictures")) { Pictures.Draw(e.Args.Last()).ContinueWith(t => Dispatcher.BeginInvoke((Action)(() => { if (t.Exception != null) File.WriteAllText(Path.Combine(e.Args.Last(), "error.txt"), t.Exception.ToString()); Shutdown(t.Exception == null ? 0 : 1); }))); return; }

            core = new Core(Core.Folder);
            Theme.Apply(core.Memory);
            if (Has("--install")) { Setup.Real.Install(); Shutdown(); return; } // no questions, for scripts
            if (Has("--uninstall")) { AskUninstall(null); if (!Dispatcher.HasShutdownStarted) Shutdown(); return; }
            if (Has("--demo")) { core = new Core(Path.Combine(Path.GetTempPath(), "N20Control-demo")); Theme.Apply(core.Memory); _ = core.Buds.StartDemo(new DemoLink()); Start(true); return; }

            single = new Mutex(false, Name + "single");
            bool mine = Take(Has("--restarted") ? 10000 : 0);
            // A newer download was opened while the installed version runs: close that one and offer to replace it.
            if (!mine && !Setup.Real.RunningInstalled && Setup.Real.IsInstalled && new Version(FileVersionInfo.GetVersionInfo(Setup.Real.Exe).FileVersion) < Setup.Version && Signal("quit")) mine = Take(8000);
            if (!mine)
            {
                // Already running: the taskbar shortcut was clicked, so the running app opens or closes its small window.
                AllowSetForegroundWindow(-1);
                if (!Has("--background")) Signal("show");
                Shutdown(); return;
            }
            var setup = Setup.Real;
            if (!setup.RunningInstalled && !Has("--portable") && AskInstall(null)) return;
            if (setup.RunningInstalled) { core.Updater.CleanUp(); setup.Register(); }

            show = new EventWaitHandle(false, EventResetMode.AutoReset, Name + "show");
            quit = new EventWaitHandle(false, EventResetMode.AutoReset, Name + "quit");
            Listen(show, () => popover.Toggle());
            Listen(quit, Quit);
            core.Buds.Run();
            Start(!Has("--background"));
            if (Has("--settings")) ShowMain(5);
            if (setup.RunningInstalled)
            {
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
                t.Tick += async (_, __) => { t.Interval = TimeSpan.FromHours(24); await AutoUpdate(); };
                t.Start();
            }
        }

        bool Take(int ms) { try { return single.WaitOne(ms); } catch (AbandonedMutexException) { return true; } }
        static bool Signal(string what) { if (!EventWaitHandle.TryOpenExisting(Name + what, out var h)) return false; using (h) h.Set(); return true; }
        void Listen(EventWaitHandle h, Action a) => ThreadPool.RegisterWaitForSingleObject(h, (_, __) => Dispatcher.BeginInvoke(a), null, -1, false);

        void Start(bool open)
        {
            popover = new Popover(core, () => ShowMain(0));
            tray = new Tray(core, popover.Toggle, () => ShowMain(0), Quit);
            SystemEvents.UserPreferenceChanged += OnWindowsTheme;
            if (open) popover.Open();
        }

        void OnWindowsTheme(object o, UserPreferenceChangedEventArgs e) { if (e.Category == UserPreferenceCategory.General) Dispatcher.BeginInvoke(new Action(() => { Theme.Apply(core.Memory); core.Notify(); })); }

        internal void ShowMain(int page)
        {
            if (main == null) { main = new MainWindow(core); main.Closed += (_, __) => main = null; main.Show(); }
            main.GoTo(page);
            if (main.WindowState == WindowState.Minimized) main.WindowState = WindowState.Normal;
            main.Activate();
        }

        async Task AutoUpdate()
        {
            if (!core.Memory.AutoUpdate) return;
            await core.Updater.Check();
            // Switch over at once when nobody is looking; otherwise the preferences page offers a restart.
            if (core.Updater.State == UpdateState.Ready && main == null && !popover.IsVisible && !core.Sound.Playing) Restart(false);
        }

        internal void Restart(bool open)
        {
            Process.Start(new ProcessStartInfo(Setup.Real.Exe, "--restarted " + (open ? "--settings" : "--background")) { UseShellExecute = false });
            Quit();
        }

        internal void Quit()
        {
            SystemEvents.UserPreferenceChanged -= OnWindowsTheme;
            core.Sound.Dispose();
            tray?.Dispose();
            if (single != null) { try { single.ReleaseMutex(); } catch (ApplicationException) { } }
            Shutdown();
        }

        /// <summary>True when the app was installed and the installed copy takes over from this one.</summary>
        internal bool AskInstall(Window owner)
        {
            var setup = Setup.Real;
            var login = new CheckBox { IsChecked = setup.OpenAtLogin };
            AutomationProperties.SetName(login, "Open when I sign in");
            bool old = setup.IsInstalled;
            if (!Sheet.Ask(owner, old ? "Replace the installed N20 Control?" : "Install N20 Control?", $"Version {Setup.Version.ToString(3)}. An unofficial app for the QCY MeloBuds N20. It installs just for you and updates itself from GitHub.", old ? "Replace" : "Install", "Use without installing", login)) return false;
            try { setup.Install(); setup.OpenAtLogin = login.IsChecked == true; }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Sheet.Ask(owner, "Couldn't install", e.Message, "OK"); return false; }
            Process.Start(new ProcessStartInfo(setup.Exe, "--restarted") { UseShellExecute = false });
            Quit();
            return true;
        }

        internal void AskUninstall(Window owner)
        {
            var wipe = new CheckBox();
            AutomationProperties.SetName(wipe, "Also delete my saved sound and place");
            if (!Sheet.Ask(owner, "Uninstall N20 Control?", "The app is removed from this computer. Your earbuds keep their settings.", "Uninstall", "Cancel", wipe)) return;
            if (single == null)
            {
                // Started from Windows Settings: close the running copy first.
                single = new Mutex(false, Name + "single");
                Signal("quit");
                if (!Take(8000)) { Sheet.Ask(owner, "N20 Control is still open", "Quit it from its icon next to the clock, then try again.", "OK"); return; }
            }
            try { Setup.Real.Uninstall(wipe.IsChecked == true); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Sheet.Ask(owner, "Couldn't uninstall", e.Message, "OK"); return; }
            Quit();
        }

        async void RunTests(string dir, bool hardware)
        {
            // Tests keep their own memory, so they can never change the user's.
            core = new Core(Path.Combine(Path.GetTempPath(), "N20Control-test-" + Process.GetCurrentProcess().Id));
            core.Memory.Theme = "dark"; Theme.Apply(core.Memory);
            int failed;
            using (var log = new StreamWriter(Path.Combine(dir, hardware ? "hwtest.txt" : "selftest.txt")) { AutoFlush = true })
                try { failed = hardware ? await SelfTest.Hardware(core, log) : await SelfTest.Run(core, dir, log); }
                catch (Exception x) { log.WriteLine("FAIL crashed: " + x); failed = 1; }
            Shutdown(failed);
        }
    }
}
