using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace N20Control
{
    /// <summary>QCY setting numbers the N20 (model 0x8074, JieLi chip) understands.</summary>
    static class Item
    {
        public const byte Game = 0x09, Sleep = 0x10, Timer = 0x14, Balance = 0x16, Noise = 0x17,
            BeepVolume = 0x1D, AutoOff = 0x1F, Eq = 0x22, Multipoint = 0x24, Keys = 0x2B,
            Battery = 0x2F, Firmware = 0x30, GameConfig = 0x4A, Request = 0xFE;

        public static readonly byte[] Readable = { Battery, Noise, Eq, Keys, GameConfig, Game, Sleep, Multipoint,
            Balance, BeepVolume, AutoOff, Timer, Firmware };

        // Anything else (factory reset, clear pairing, firmware update, rename...) can never be sent.
        static readonly byte[] Writable = { Noise, Eq, Keys, GameConfig, Game, Sleep, Multipoint, Balance, BeepVolume, AutoOff, Timer };

        public static void CheckWrite(byte item, byte[] v)
        {
            if (!Writable.Contains(item)) throw new InvalidOperationException($"Setting {item:X2} is not allowed");
            // A timer of 0 minutes switches the earbuds off at once.
            if (item == Timer && (v.Length != 4 || (v[0] | v[1]) == 0)) throw new InvalidOperationException("Bad timer value");
        }
    }

    sealed class Frame
    {
        public byte Flags, Op, Sn, Status;
        public byte[] Data;
        public bool IsCommand => (Flags & 0x80) != 0;
        public bool WantsAnswer => IsCommand && (Flags & 0x40) != 0;
    }

    /// <summary>JieLi RCSP framing: FE DC BA | flags | op | length (BE16) | body | EF.</summary>
    static class Rcsp
    {
        public const byte Custom = 0xFF, SetAttr = 0xC0, GetAttr = 0xC1;

        public static byte[] Build(byte flags, byte op, byte[] body)
        {
            var f = new byte[8 + body.Length];
            f[0] = 0xFE; f[1] = 0xDC; f[2] = 0xBA; f[3] = flags; f[4] = op;
            f[5] = (byte)(body.Length >> 8); f[6] = (byte)body.Length;
            body.CopyTo(f, 7);
            f[f.Length - 1] = 0xEF;
            return f;
        }

        public static byte[] Command(byte op, byte sn, params byte[] p) => Build(0xC0, op, new[] { sn }.Concat(p).ToArray());
        public static byte[] Read(byte sn, byte item) => Command(Custom, sn, Item.Request, 1, item);
        public static byte[] Ack(Frame f) => Build(0, f.Op, new byte[] { 0, f.Sn });

        public static byte[] Write(byte sn, byte item, byte[] v)
        {
            Item.CheckWrite(item, v);
            return Command(Custom, sn, new[] { item, (byte)v.Length }.Concat(v).ToArray());
        }

        /// <summary>Splits "id, length, value" records.</summary>
        public static IEnumerable<KeyValuePair<byte, byte[]>> Items(byte[] d)
        {
            for (int i = 0; i + 2 <= d.Length;)
            {
                int n = d[i + 1];
                if (i + 2 + n > d.Length) yield break;
                yield return new KeyValuePair<byte, byte[]>(d[i], d.Skip(i + 2).Take(n).ToArray());
                i += 2 + n;
            }
        }

        /// <summary>Splits JieLi attributes: "length (counting the type), type, value".</summary>
        public static IEnumerable<KeyValuePair<byte, byte[]>> Attributes(byte[] d)
        {
            for (int i = 0; i + 2 <= d.Length;)
            {
                int n = d[i];
                if (n < 1 || i + 1 + n > d.Length) yield break;
                yield return new KeyValuePair<byte, byte[]>(d[i + 1], d.Skip(i + 2).Take(n - 1).ToArray());
                i += 1 + n;
            }
        }
    }

    /// <summary>Puts frames back together from arbitrary chunks.</summary>
    sealed class FrameReader
    {
        readonly List<byte> buf = new List<byte>();

        public List<Frame> Feed(byte[] chunk)
        {
            buf.AddRange(chunk);
            var found = new List<Frame>();
            while (true)
            {
                int s = 0;
                while (s < buf.Count && !(buf[s] == 0xFE && (s + 1 >= buf.Count || buf[s + 1] == 0xDC) && (s + 2 >= buf.Count || buf[s + 2] == 0xBA))) s++;
                buf.RemoveRange(0, s);
                if (buf.Count < 8) break;
                int len = buf[5] << 8 | buf[6];
                if (len > 2048) { buf.RemoveAt(0); continue; }
                if (buf.Count < 8 + len) break;
                if (buf[7 + len] != 0xEF) { buf.RemoveAt(0); continue; }
                var body = buf.GetRange(7, len).ToArray();
                var f = new Frame { Flags = buf[3], Op = buf[4] };
                buf.RemoveRange(0, 8 + len);
                int head = f.IsCommand ? 1 : 2;
                if (len < head) continue;
                if (f.IsCommand) f.Sn = body[0]; else { f.Status = body[0]; f.Sn = body[1]; }
                f.Data = body.Skip(head).ToArray();
                found.Add(f);
            }
            return found;
        }
    }

    struct Band { public int Hz; public double Gain, Q; public byte Type; }

    sealed class EqCurve
    {
        public const byte CustomIndex = 255;
        public const int MaxDb = 8;
        public static readonly int[] Freqs = { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };
        public byte Index;
        public double Master;
        public List<Band> Bands = new List<Band>();

        static void Put(List<byte> o, double v) { short s = (short)Math.Round(v * 100, MidpointRounding.AwayFromZero); o.Add((byte)s); o.Add((byte)(s >> 8)); }

        public byte[] Encode()
        {
            var o = new List<byte> { Index };
            Put(o, Master);
            foreach (var b in Bands) { o.Add((byte)b.Hz); o.Add((byte)(b.Hz >> 8)); Put(o, b.Gain); Put(o, b.Q); o.Add(b.Type); }
            return o.ToArray();
        }

        public static EqCurve Decode(byte[] d)
        {
            if (d.Length < 3) return null;
            double S(int i) => (short)(d[i] | d[i + 1] << 8) / 100.0;
            var c = new EqCurve { Index = d[0], Master = S(1) };
            for (int i = 3; i + 7 <= d.Length; i += 7)
            {
                int hz = d[i] | d[i + 1] << 8;
                if (hz != 0) c.Bands.Add(new Band { Hz = hz, Gain = S(i + 2), Q = S(i + 4), Type = d[i + 6] });
            }
            return c;
        }

        /// <summary>The user's own curve. The master gain drops by the highest boost so it cannot clip.</summary>
        public static EqCurve Custom(int[] gains)
        {
            var g = gains.Select(x => Math.Max(-MaxDb, Math.Min(MaxDb, x))).ToArray();
            return new EqCurve
            {
                Index = CustomIndex, Master = -Math.Max(0, g.Max()),
                Bands = Freqs.Select((f, i) => new Band { Hz = f, Gain = g[i], Q = 0.7, Type = 2 }).ToList()
            };
        }

        /// <summary>Gains for the ten sliders, or null if this is not a ten-band curve.</summary>
        public int[] SliderGains() => Bands.Count == 10 && Bands.Select(b => b.Hz).SequenceEqual(Freqs)
            ? Bands.Select(b => (int)Math.Round(b.Gain)).ToArray() : null;
    }

    static class Presets
    {
        // id | name | master dB | Hz/gain/Q/type ... (QCY's published N20 tuning)
        static readonly string[] Raw =
        {
            "1|Default|-8.5|24/-6.6/1.5/4 43/2.0/0.72/2 150/-10.8/0.79/2 455/1.5/0.8/2 3000/5.0/1.0/2 5600/-3.0/1.5/2 8800/6.0/1.5/2 13500/4.0/1.1/3",
            "2|Pop|-8.5|24/-9.5/1.2/4 43/-1.5/0.6/2 150/-10.8/0.79/2 385/1.0/0.8/2 3000/4.0/1.0/2 5600/-5.0/1.5/2 8800/6.0/1.5/2 13500/5.0/1.5/3 1700/-1.6/1.1/2",
            "3|Bass|-8.5|24/-2.5/1.5/4 43/9.0/0.5/2 150/-11.5/0.77/2 455/1.5/0.8/2 3000/5.0/1.0/2 5600/-3.0/1.5/2 8800/6.0/1.5/2 13500/4.0/1.1/3",
            "4|Rock|-8.5|24/-3.6/1.5/4 43/5.0/0.5/2 150/-10.8/0.79/2 455/1.5/0.8/2 3000/2.0/1.0/2 5600/-3.0/1.5/2 8800/5.0/1.5/2 1450/4.0/1.0/3 1600/-2.0/1.3/2",
            "5|Soft|-7.0|24/-10.5/1.3/4 43/-3.0/0.6/2 150/-9.5/0.72/2 350/-6.0/0.6/2 3000/2.0/1.0/2 5600/-6.0/1.5/2 8700/5.5/2.0/2 1600/-1.5/1.5/2",
            "6|Classic|-8.5|24/-4.8/1.5/4 43/4.0/0.5/2 150/-10.8/0.79/2 335/-1.0/0.8/2 3000/4.5/1.3/2 5600/2.0/1.5/2 8800/8.0/1.5/2 10600/-6.0/1.0/2",
            "10|Spatial|-8.5|24/-6.6/1.5/4 43/2.0/0.72/2 150/-10.8/0.79/2 455/1.5/0.8/2 3000/5.0/1.0/2 5600/-3.0/1.5/2 8800/6.0/1.5/2 13500/4.0/1.1/3",
        };

        static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);

        public static readonly List<KeyValuePair<string, EqCurve>> All = Raw.Select(r =>
        {
            var p = r.Split('|');
            return new KeyValuePair<string, EqCurve>(p[1], new EqCurve
            {
                Index = byte.Parse(p[0]), Master = D(p[2]),
                Bands = p[3].Split(' ').Select(b => b.Split('/')).Select(b => new Band { Hz = int.Parse(b[0]), Gain = D(b[1]), Q = D(b[2]), Type = byte.Parse(b[3]) }).ToList()
            });
        }).ToList();
    }

    /// <summary>QCY's Bluetooth LE advert (company id 0x521C).</summary>
    sealed class Advert
    {
        public int Model; public byte[] Battery; public ulong Mac1, Mac2;

        public static Advert Parse(byte[] d)
        {
            if (d.Length < 20) return null;
            if (d.Length < 24) Array.Resize(ref d, 24);
            ulong M(params int[] ix) => ix.Aggregate(0UL, (a, i) => a << 8 | d[i]);
            return new Advert { Model = d[0] << 8 | d[1], Battery = new[] { d[5], d[6], d[7] }, Mac1 = M(12, 11, 13, 16, 15, 14), Mac2 = M(19, 18, 20, 23, 22, 21) };
        }
        public bool HasBattery => Battery.Take(2).Any(b => (b & 0x7F) >= 1 && (b & 0x7F) <= 100);
    }
}
