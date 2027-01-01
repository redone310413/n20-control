using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace N20Control
{
    enum LinkState { Searching, NotPaired, Away, Connecting, NoControl, Ready }

    /// <summary>Everything known about the earbuds. Lives on the UI thread.</summary>
    sealed class Buds
    {
        readonly Dispatcher ui = Dispatcher.CurrentDispatcher;
        readonly Dictionary<byte, byte[]> wanted = new Dictionary<byte, byte[]>();
        readonly Dictionary<byte, byte[]> reported = new Dictionary<byte, byte[]>();
        readonly SemaphoreSlim sending = new SemaphoreSlim(1);
        CancellationTokenSource wake = new CancellationTokenSource();
        FrameReader reader;
        ILink link;
        BluetoothDevice device;
        TaskCompletionSource<bool> firstAnswer;
        DateTime lastNoise;
        byte sn;
        bool balanceIsAttribute;

        public readonly Dictionary<byte, byte[]> Values = new Dictionary<byte, byte[]>();
        public LinkState State { get; private set; } = LinkState.Searching;
        public string LinkName => link?.Name;
        public byte[] Battery { get; private set; }
        public int? WindowsBattery { get; private set; }
        public bool AudioConnected { get; private set; }
        public bool Demo { get; private set; }
        public string LastError { get; private set; }
        public event Action Changed;
        public event Action Seen;

        public byte[] Get(byte item) => Values.TryGetValue(item, out var v) ? v : null;
        public bool Ready => State == LinkState.Ready;

        void Set(LinkState s) { State = s; Changed?.Invoke(); }

        public async void Run()
        {
            while (true)
            {
                int wait;
                try { wait = await Step(); LastError = null; }
                catch (Exception e) { Drop(); LastError = e.Message; Set(AudioConnected ? LinkState.NoControl : LinkState.Searching); wait = 20; }
                try { await Task.Delay(wait * 1000, wake.Token); }
                catch (OperationCanceledException) { wake = new CancellationTokenSource(); }
            }
        }

        public void RetryNow() => wake.Cancel();

        async Task<int> Step()
        {
            await FindDevice();
            if (device == null) { Drop(); Set(LinkState.NotPaired); return 10; }
            AudioConnected = device.ConnectionStatus == BluetoothConnectionStatus.Connected;
            if (!AudioConnected) { Drop(); Battery = null; WindowsBattery = null; Set(LinkState.Away); return 5; }
            Seen?.Invoke();
            WindowsBattery = await ReadWindowsBattery(device.BluetoothAddress);
            if (link != null) { await Request(Item.Battery); await Request(Item.Noise); await Request(Item.Timer); return 30; }

            Set(LinkState.Connecting);
            try { if (await Try(await SppLink.Open(device))) return 30; }
            catch (Exception e) { LastError = e.Message; Drop(); }
            ulong le = await BleLink.Find(device.BluetoothAddress, 15, a => ui.BeginInvoke(new Action(() => { Battery = a.Battery; Changed?.Invoke(); })), wake.Token);
            if (le != 0 && await Try(await BleLink.Open(le))) return 30;
            Drop();
            Set(LinkState.NoControl);
            return 30;
        }

        async Task FindDevice()
        {
            if (device != null) return;
            var all = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true));
            var d = all.FirstOrDefault(x => x.Name.IndexOf("N20", StringComparison.OrdinalIgnoreCase) >= 0 && x.Name.IndexOf("QCY", StringComparison.OrdinalIgnoreCase) >= 0);
            if (d == null) return;
            device = await BluetoothDevice.FromIdAsync(d.Id);
            if (device != null) device.ConnectionStatusChanged += (_, __) => ui.BeginInvoke(new Action(RetryNow));
        }

        static async Task<int?> ReadWindowsBattery(ulong mac)
        {
            const string key = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
            try
            {
                var nodes = await DeviceInformation.FindAllAsync("System.Devices.DeviceInstanceId:~<\"BTHENUM\\{0000111E\"", new[] { key }, DeviceInformationKind.Device);
                foreach (var n in nodes)
                    if (n.Id.IndexOf(mac.ToString("X12"), StringComparison.OrdinalIgnoreCase) >= 0 && n.Properties.TryGetValue(key, out var v) && v != null)
                        return Convert.ToInt32(v);
            }
            catch { /* only a fallback */ }
            return null;
        }

        public Task StartDemo(ILink l) { Demo = true; AudioConnected = true; return Try(l); }

        /// <summary>A link counts only once the earbuds have actually answered on it.</summary>
        async Task<bool> Try(ILink l)
        {
            if (l == null) return false;
            reader = new FrameReader();
            firstAnswer = new TaskCompletionSource<bool>();
            link = l;
            l.Received += d => ui.BeginInvoke(new Action(() => { if (link == l) Receive(d); }));
            l.Closed += () => ui.BeginInvoke(new Action(() => { if (link == l) { Drop(); Set(LinkState.Connecting); RetryNow(); } }));
            (l as SppLink)?.Listen();
            await Request(Item.Battery);
            await Request(Item.Noise);
            if (await Task.WhenAny(firstAnswer.Task, Task.Delay(3000)) != firstAnswer.Task || link != l) { if (link == l) Drop(); return false; }
            foreach (var i in Item.Readable) { await Request(i); await Task.Delay(60); }
            await Task.Delay(400);
            if (link != l) return false;
            if (Get(Item.Balance) == null) await Send(Rcsp.Command(Rcsp.GetAttr, ++sn, 0, 0, 0x10, 0));
            Set(LinkState.Ready);
            return true;
        }

        void Drop() { var l = link; link = null; l?.Dispose(); Values.Clear(); wanted.Clear(); reported.Clear(); balanceIsAttribute = false; }

        async Task Send(byte[] f)
        {
            var l = link;
            if (l == null) return;
            await sending.WaitAsync();
            try { await l.Send(f); } finally { sending.Release(); }
        }

        Task Request(byte item) => Send(Rcsp.Read(++sn, item));

        internal Task Refetch(byte item) => Request(item);

        void Receive(byte[] chunk)
        {
            foreach (var f in reader.Feed(chunk))
            {
                firstAnswer?.TrySetResult(true);
                if (f.WantsAnswer) _ = Quiet(Send(Rcsp.Ack(f)));
                if (f.Op == Rcsp.Custom && f.Status == 0)
                    foreach (var kv in Rcsp.Items(f.Data)) Store(kv.Key, kv.Value);
                else if (f.Op == Rcsp.GetAttr && f.Status == 0)
                    foreach (var kv in Rcsp.Attributes(f.Data))
                        if (kv.Key == 12 && kv.Value.Length == 1) { balanceIsAttribute = true; Store(Item.Balance, kv.Value); }
            }
            Changed?.Invoke();
        }

        void Store(byte item, byte[] v)
        {
            if (v.Length == 0) return;
            reported[item] = v;
            if (wanted.ContainsKey(item)) return; // a change of ours is still on its way
            if (item == Item.Battery && v.Length >= 3) Battery = v;
            if (item == Item.Keys && Get(item) is byte[] old && v.Length == 2)
            {
                for (int i = 0; i + 1 < old.Length; i += 2) if (old[i] == v[0]) old[i + 1] = v[1];
                return;
            }
            Values[item] = v;
        }

        static async Task Quiet(Task t) { try { await t; } catch { } }

        /// <summary>
        /// Changes a setting, then reads it back so the screen shows what the earbuds really did.
        /// Quick repeated changes collapse into the last one.
        /// </summary>
        public async Task Write(byte item, byte[] v)
        {
            if (!Ready) return;
            Item.CheckWrite(item, v);
            bool running = wanted.ContainsKey(item);
            wanted[item] = v;
            if (item != Item.Keys) Values[item] = item == Item.BeepVolume && Get(item)?.Length == 2 ? new[] { v[0], Get(item)[1] } : v;
            Changed?.Invoke();
            if (running && item != Item.Keys) return;
            try
            {
                byte[] sent, last = null;
                int tries = 0;
                bool again;
                do
                {
                    var gap = item == Item.Noise ? lastNoise.AddMilliseconds(1500) - DateTime.UtcNow : TimeSpan.FromMilliseconds(item == Item.Eq || item == Item.Balance ? 300 : 0);
                    if (gap > TimeSpan.Zero) await Task.Delay(gap);
                    if (!wanted.TryGetValue(item, out sent)) return;
                    if (item == Item.Keys) sent = v;
                    if (item == Item.Balance && balanceIsAttribute) await Send(Rcsp.Command(Rcsp.SetAttr, ++sn, 2, 12, sent[0]));
                    else await Send(Rcsp.Write(++sn, item, sent));
                    if (item == Item.Noise) lastNoise = DateTime.UtcNow;
                    await Task.Delay(item == Item.Noise ? 1200 : 900);
                    if (link == null) return;
                    again = item != Item.Keys && wanted.TryGetValue(item, out var now) && now != sent;
                    if (!again && item == Item.Noise)
                    {
                        // The N20 needs about a second per noise change and silently drops one that comes too early: check, and send it again.
                        tries = sent == last ? tries + 1 : 1;
                        last = sent;
                        reported.Remove(item);
                        await Request(item);
                        await Task.Delay(300);
                        bool took = reported.TryGetValue(item, out var got) && got.SequenceEqual(sent);
                        again = wanted.TryGetValue(item, out now) && (now != sent || !took && tries < 4);
                    }
                } while (again);
                wanted.Remove(item);
                if (item == Item.Balance && balanceIsAttribute) await Send(Rcsp.Command(Rcsp.GetAttr, ++sn, 0, 0, 0x10, 0));
                else await Request(item);
            }
            catch (Exception e) { wanted.Remove(item); LastError = e.Message; Drop(); Set(LinkState.Connecting); RetryNow(); }
        }
    }
}
