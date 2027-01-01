using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using Microsoft.Win32;

namespace N20Control
{
    /// <summary>Installs for the current user only, so Windows never asks for an administrator.</summary>
    sealed class Setup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        readonly string id, startMenu, settings;
        public readonly string Dir;
        public string Exe => Path.Combine(Dir, "N20Control.exe");
        string UninstallKey => @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + id;
        string Shortcut => Path.Combine(startMenu, "N20 Control.lnk");

        public static readonly Setup Real = new Setup("N20Control",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "N20Control"),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs), Core.Folder);

        public Setup(string id, string dir, string startMenu, string settings) { this.id = id; Dir = dir; this.startMenu = startMenu; this.settings = settings; }

        public static string Running => Assembly.GetExecutingAssembly().Location;
        public static Version Version => Assembly.GetExecutingAssembly().GetName().Version;
        public bool IsInstalled => File.Exists(Exe);
        public bool RunningInstalled => string.Equals(Path.GetFullPath(Running), Path.GetFullPath(Exe), StringComparison.OrdinalIgnoreCase);

        public void Install()
        {
            Directory.CreateDirectory(Dir);
            File.Copy(Running, Exe, true);
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            var l = shell.CreateShortcut(Shortcut);
            l.TargetPath = Exe; l.WorkingDirectory = Dir; l.Description = "Control your MeloBuds N20";
            l.Save();
            Register();
        }

        /// <summary>The entry in Windows Settings > Apps. Refreshed after an update so the version there is right.</summary>
        public void Register()
        {
            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "N20 Control");
                k.SetValue("DisplayVersion", Version.ToString(3));
                k.SetValue("Publisher", "N20 Control (unofficial)");
                k.SetValue("DisplayIcon", Exe);
                k.SetValue("InstallLocation", Dir);
                k.SetValue("UninstallString", $"\"{Exe}\" --uninstall");
                k.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024), RegistryValueKind.DWord);
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        public bool OpenAtLogin
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k?.GetValue(id) != null; }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                    if (value) k.SetValue(id, $"\"{Exe}\" --background"); else k.DeleteValue(id, false);
            }
        }

        /// <summary>Removes only what the app put there. The program file goes last, once this process has ended.</summary>
        public void Uninstall(bool settingsToo)
        {
            OpenAtLogin = false;
            File.Delete(Shortcut);
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
            if (settingsToo)
            {
                File.Delete(Path.Combine(settings, "memory.txt"));
                try { Directory.Delete(settings); } catch (IOException) { }
            }
            string files = $"del /q \"{Exe}\" \"{Exe}.old\" \"{Exe}.new\"";
            Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c \"ping -n 3 127.0.0.1 >nul & {files} 2>nul & rmdir \"{Dir}\" 2>nul\"")
            { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() });
        }
    }
}
