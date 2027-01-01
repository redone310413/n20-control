using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Text.RegularExpressions;

namespace N20Control
{
    enum UpdateState { Idle, Checking, Latest, Downloading, Ready, NoReleases, Failed }

    /// <summary>
    /// Updates from the project's GitHub releases. The new exe replaces the old one only if its SHA-256 matches
    /// the one published next to it. It reads the ordinary release pages: GitHub's API allows only 60 requests an hour
    /// per address, which people behind a shared one use up together. The running program keeps going; the new one starts next time.
    /// </summary>
    sealed class Updater
    {
        public static readonly string Repo = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "GitHubRepo").Value;
        static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        readonly string releases, exe;
        readonly Version current;

        public UpdateState State { get; private set; }
        public string NewVersion { get; private set; }
        public event Action Changed;

        public Updater() : this($"https://github.com/{Repo}/releases", Setup.Real.Exe, Setup.Version) { }
        public Updater(string releases, string exe, Version current) { this.releases = releases; this.exe = exe; this.current = current; }

        static Updater() => http.DefaultRequestHeaders.Add("User-Agent", "N20Control");

        void Set(UpdateState s) { State = s; Changed?.Invoke(); }

        public async Task Check()
        {
            if (State == UpdateState.Checking || State == UpdateState.Downloading || State == UpdateState.Ready) return;
            string temp = exe + ".new";
            try
            {
                Set(UpdateState.Checking);
                string page;
                // ".../releases/latest" leads to ".../releases/tag/v1.2.3", or to the plain list if there is no release.
                using (var ask = new HttpRequestMessage(HttpMethod.Head, releases + "/latest"))
                using (var r = await http.SendAsync(ask)) { r.EnsureSuccessStatusCode(); page = r.RequestMessage.RequestUri.AbsolutePath; }
                if (page.EndsWith("/releases")) { Set(UpdateState.NoReleases); return; }
                var tag = Regex.Match(page, @"/releases/tag/v(\d+\.\d+\.\d+)$");
                if (!tag.Success) throw new InvalidDataException("Unexpected release");
                var latest = new Version(tag.Groups[1].Value);
                if (latest <= new Version(current.Major, current.Minor, current.Build)) { Set(UpdateState.Latest); return; }

                Set(UpdateState.Downloading);
                string file = $"{releases}/download/v{latest}/N20Control.exe";
                string hash = (await http.GetStringAsync(file + ".sha256")).Trim();
                var bytes = await http.GetByteArrayAsync(file);
                using (var sha = SHA256.Create())
                    if (!BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").Equals(hash, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Download is damaged");
                File.WriteAllBytes(temp, bytes);
                // Windows lets a running program be renamed, just not overwritten.
                File.Delete(exe + ".old");
                File.Move(exe, exe + ".old");
                try { File.Move(temp, exe); } catch { File.Move(exe + ".old", exe); throw; }
                NewVersion = latest.ToString();
                Set(UpdateState.Ready);
            }
            catch (Exception) { try { File.Delete(temp); } catch { } Set(UpdateState.Failed); }
        }

        public void CleanUp() { try { File.Delete(exe + ".old"); } catch { } }
    }
}
