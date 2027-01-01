using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.Devices.Geolocation;

namespace N20Control
{
    /// <summary>Loops a beep on the earbuds' own sound output, whatever the default output is.</summary>
    sealed class FindSound : IDisposable
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Caps { public ushort Mid, Pid; public uint Ver; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; public uint Formats; public ushort Channels, Res; public uint Support; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct Format { public ushort Tag, Channels; public uint Rate, Bytes; public ushort Align, Bits, Extra; }
        [StructLayout(LayoutKind.Sequential)]
        struct Header { public IntPtr Data; public uint Length, Recorded; public IntPtr User; public uint Flags, Loops; public IntPtr Next, Reserved; }
        [DllImport("winmm")] static extern uint waveOutGetNumDevs();
        [DllImport("winmm", CharSet = CharSet.Unicode, EntryPoint = "waveOutGetDevCapsW")] static extern int waveOutGetDevCaps(UIntPtr id, out Caps c, int size);
        [DllImport("winmm")] static extern int waveOutOpen(out IntPtr h, uint id, ref Format f, IntPtr cb, IntPtr inst, uint flags);
        [DllImport("winmm")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm")] static extern int waveOutReset(IntPtr h);
        [DllImport("winmm")] static extern int waveOutClose(IntPtr h);

        const int Rate = 44100;
        IntPtr handle, header, data;
        public bool Playing => handle != IntPtr.Zero;

        /// <summary>The earbuds' music output. The low-quality "Hands-Free" one is only a second choice.</summary>
        public static int FindOutput()
        {
            var all = Enumerable.Range(0, (int)waveOutGetNumDevs()).Select(i => { waveOutGetDevCaps((UIntPtr)(uint)i, out var c, Marshal.SizeOf<Caps>()); return new { i, n = c.Name ?? "" }; })
                .Where(x => x.n.Contains("N20")).ToList();
            return (all.FirstOrDefault(x => x.n.StartsWith("Headphones")) ?? all.FirstOrDefault())?.i ?? -1;
        }

        static short[] Beep(bool left, bool right)
        {
            var s = new short[Rate * 2]; // one second, stereo
            for (int i = 0; i < Rate; i++)
            {
                double t = (double)i / Rate, p = t % 0.25;
                if (t >= 0.75 || p >= 0.15) continue;
                double edge = Math.Min(1, Math.Min(p, 0.15 - p) / 0.005);
                short v = (short)(Math.Sin(2 * Math.PI * (2200 + 500 * (int)(t / 0.25)) * t) * edge * 27000);
                if (left) s[2 * i] = v;
                if (right) s[2 * i + 1] = v;
            }
            return s;
        }

        public bool Play(int device, bool left, bool right)
        {
            Stop();
            var f = new Format { Tag = 1, Channels = 2, Rate = Rate, Bytes = Rate * 4, Align = 4, Bits = 16 };
            if (device < 0 || waveOutOpen(out handle, (uint)device, ref f, IntPtr.Zero, IntPtr.Zero, 0) != 0) { handle = IntPtr.Zero; return false; }
            var s = Beep(left, right);
            data = Marshal.AllocHGlobal(s.Length * 2);
            Marshal.Copy(s, 0, data, s.Length);
            int size = Marshal.SizeOf<Header>();
            header = Marshal.AllocHGlobal(size);
            Marshal.StructureToPtr(new Header { Data = data, Length = (uint)s.Length * 2 }, header, false);
            waveOutPrepareHeader(handle, header, size);
            var h = Marshal.PtrToStructure<Header>(header);
            h.Flags |= 4 | 8; h.Loops = uint.MaxValue; // begin loop, end loop
            Marshal.StructureToPtr(h, header, false);
            if (waveOutWrite(handle, header, size) == 0) return true;
            Stop();
            return false;
        }

        public void Stop()
        {
            if (handle == IntPtr.Zero) return;
            waveOutReset(handle);
            waveOutUnprepareHeader(handle, header, Marshal.SizeOf<Header>());
            waveOutClose(handle);
            Marshal.FreeHGlobal(header); Marshal.FreeHGlobal(data);
            handle = header = data = IntPtr.Zero;
        }
        public void Dispose() => Stop();
    }

    /// <summary>The app's small memory: preferences, when and where the earbuds were last seen, and the user's own EQ curve.</summary>
    sealed class Store
    {
        readonly string file;
        public DateTime? Seen; public bool RememberPlace; public double? Lat, Lon; public DateTime? PlaceTime; public int[] Eq = new int[10];
        public string Theme = "auto", Accent = "orange", Custom = "#AF6BFF", Taskbar = "lowest", TrayStyle = "percent"; public bool AutoUpdate = true;

        public Store(string path)
        {
            file = path;
            try
            {
                foreach (var p in File.ReadAllLines(file).Select(l => l.Split(new[] { '=' }, 2)).Where(p => p.Length == 2))
                    switch (p[0])
                    {
                        case "seen": Seen = Date(p[1]); break;
                        case "remember": RememberPlace = p[1] == "1"; break;
                        case "theme": Theme = p[1]; break;
                        case "accent": Accent = p[1]; break;
                        case "custom": Custom = p[1]; break;
                        case "traystyle": TrayStyle = p[1]; break;
                        case "taskbar": Taskbar = p[1]; break;
                        case "autoupdate": AutoUpdate = p[1] == "1"; break;
                        case "lat": Lat = double.Parse(p[1], CultureInfo.InvariantCulture); break;
                        case "lon": Lon = double.Parse(p[1], CultureInfo.InvariantCulture); break;
                        case "placetime": PlaceTime = Date(p[1]); break;
                        case "eq": var g = p[1].Split(',').Select(int.Parse).ToArray(); if (g.Length == 10) Eq = g; break;
                    }
            }
            catch (Exception e) when (e is IOException || e is FormatException || e is UnauthorizedAccessException) { }
        }
        static DateTime Date(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

        public void Save()
        {
            string I(IFormattable v) => v.ToString(null, CultureInfo.InvariantCulture);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllLines(file, new[] {
                    Seen is DateTime s ? "seen=" + s.ToString("o") : "", "remember=" + (RememberPlace ? 1 : 0),
                    Lat is double a ? "lat=" + I(a) : "", Lon is double o ? "lon=" + I(o) : "", PlaceTime is DateTime t ? "placetime=" + t.ToString("o") : "",
                    "theme=" + Theme, "accent=" + Accent, "custom=" + Custom, "traystyle=" + TrayStyle, "taskbar=" + Taskbar, "autoupdate=" + (AutoUpdate ? 1 : 0), "eq=" + string.Join(",", Eq) });
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        /// <summary>Asks Windows for the laptop's position. Returns false if the user has not allowed it.</summary>
        public async Task<bool> UpdatePlace()
        {
            if (await Geolocator.RequestAccessAsync() != GeolocationAccessStatus.Allowed) return false;
            var p = (await new Geolocator().GetGeopositionAsync()).Coordinate.Point.Position;
            Lat = p.Latitude; Lon = p.Longitude; PlaceTime = DateTime.Now;
            Save();
            return true;
        }
    }
}
