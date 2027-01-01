using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace N20Control
{
    enum UpdateState { Idle, Checking, Latest, Downloading, Ready, NoReleases, Failed }

    /// <summary>
    /// Updates from the project's GitHub releases. The new exe replaces the old one only if its SHA-256 matches
    /// the one GitHub lists for it. The running program keeps going; the new one starts next time.
    /// </summary>
    sealed class Updater
    {
        public static readonly string Repo = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "GitHubRepo").Value;
        static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        readonly string api, downloads, exe;
        readonly Version current;

        public UpdateState State { get; private set; }
        public string NewVersion { get; private set; }
        public event Action Changed;

        public Updater() : this($"https://api.github.com/repos/{Repo}/releases/latest", $"https://github.com/{Repo}/releases/download/", Setup.Real.Exe, Setup.Version) { }
        public Updater(string api, string downloads, string exe, Version current) { this.api = api; this.downloads = downloads; this.exe = exe; this.current = current; }

        static Updater() => http.DefaultRequestHeaders.Add("User-Agent", "N20Control");

        void Set(UpdateState s) { State = s; Changed?.Invoke(); }

        public async Task Check()
        {
            if (State == UpdateState.Checking || State == UpdateState.Downloading || State == UpdateState.Ready) return;
            string temp = exe + ".new";
            try
            {
                Set(UpdateState.Checking);
                string json;
                using (var r = await http.GetAsync(api))
                {
                    if (r.StatusCode == System.Net.HttpStatusCode.NotFound) { Set(UpdateState.NoReleases); return; }
                    r.EnsureSuccessStatusCode();
                    json = await r.Content.ReadAsStringAsync();
                }
                var rel = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = 8 << 20 }.DeserializeObject(json);
                var latest = new Version(((string)rel["tag_name"]).TrimStart('v'));
                if (latest <= new Version(current.Major, current.Minor, current.Build)) { Set(UpdateState.Latest); return; }
                var asset = ((IEnumerable)rel["assets"]).Cast<Dictionary<string, object>>().First(a => (string)a["name"] == "N20Control.exe");
                string url = (string)asset["browser_download_url"], digest = asset.TryGetValue("digest", out var d) ? d as string : null;
                if (!url.StartsWith(downloads, StringComparison.OrdinalIgnoreCase) || digest == null || !digest.StartsWith("sha256:")) throw new InvalidDataException("Unexpected release");

                Set(UpdateState.Downloading);
                var bytes = await http.GetByteArrayAsync(url);
                using (var sha = SHA256.Create())
                    if (!BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").Equals(digest.Substring(7), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Download is damaged");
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
