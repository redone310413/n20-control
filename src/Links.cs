using System;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Bluetooth.Rfcomm;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;

namespace N20Control
{
    interface ILink : IDisposable
    {
        string Name { get; }
        event Action<byte[]> Received;
        event Action Closed;
        Task Send(byte[] data);
    }

    /// <summary>Control over the serial port of the normal (audio) Bluetooth connection.</summary>
    sealed class SppLink : ILink
    {
        readonly StreamSocket socket = new StreamSocket();
        bool disposed;
        public string Name => "Serial";
        public event Action<byte[]> Received;
        public event Action Closed;

        public static async Task<SppLink> Open(BluetoothDevice dev)
        {
            var r = await dev.GetRfcommServicesForIdAsync(RfcommServiceId.SerialPort, BluetoothCacheMode.Cached).AsTask(Timeout(6));
            if (r.Services.Count == 0) r = await dev.GetRfcommServicesForIdAsync(RfcommServiceId.SerialPort, BluetoothCacheMode.Uncached).AsTask(Timeout(8));
            if (r.Services.Count == 0) return null;
            var link = new SppLink();
            try
            {
                using (var s = r.Services[0])
                    await link.socket.ConnectAsync(s.ConnectionHostName, s.ConnectionServiceName, s.ProtectionLevel).AsTask(Timeout(8));
                return link;
            }
            catch { link.Dispose(); throw; }
        }

        internal static CancellationToken Timeout(int s) => new CancellationTokenSource(TimeSpan.FromSeconds(s)).Token;

        public async void Listen()
        {
            try
            {
                var buf = new Windows.Storage.Streams.Buffer(1024);
                while (true)
                {
                    var got = await socket.InputStream.ReadAsync(buf, 1024, InputStreamOptions.Partial);
                    if (got.Length == 0) break;
                    Received?.Invoke(got.ToArray());
                }
            }
            catch { /* closed by either side */ }
            if (!disposed) Closed?.Invoke();
        }

        public async Task Send(byte[] data) => await socket.OutputStream.WriteAsync(data.AsBuffer()).AsTask(Timeout(4));
        public void Dispose() { if (disposed) return; disposed = true; socket.Dispose(); }
    }

    /// <summary>Control over Bluetooth LE, the way the phone app does it.</summary>
    sealed class BleLink : ILink
    {
        static Guid Id(int n) => new Guid($"{n:x8}-0000-1000-8000-00805f9b34fb");
        BluetoothLEDevice dev; GattDeviceService service; GattCharacteristic write, notify;
        bool disposed;
        public string Name => "Bluetooth LE";
        public event Action<byte[]> Received;
        public event Action Closed;

        /// <summary>Listens for the earbuds' own advert. Returns the LE address, or 0.</summary>
        public static async Task<ulong> Find(ulong classic, int seconds, Action<Advert> seen, CancellationToken stop)
        {
            var done = new TaskCompletionSource<ulong>();
            var w = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
            w.Received += (_, e) =>
            {
                foreach (var m in e.Advertisement.ManufacturerData.Where(x => x.CompanyId == 0x521C || x.CompanyId == 0x522C))
                {
                    var a = Advert.Parse(m.Data.ToArray());
                    if (a == null || (a.Mac1 != classic && a.Mac2 != classic)) continue;
                    seen(a);
                    if (a.HasBattery) done.TrySetResult(e.BluetoothAddress);
                }
            };
            w.Start();
            try { await Task.WhenAny(done.Task, Task.Delay(seconds * 1000, stop)); }
            finally { w.Stop(); }
            return done.Task.IsCompleted ? done.Task.Result : 0;
        }

        public static async Task<BleLink> Open(ulong address)
        {
            var l = new BleLink();
            try
            {
                l.dev = await BluetoothLEDevice.FromBluetoothAddressAsync(address).AsTask(SppLink.Timeout(8));
                if (l.dev == null) return null;
                var s = await l.dev.GetGattServicesForUuidAsync(Id(0xA002), BluetoothCacheMode.Uncached).AsTask(SppLink.Timeout(12));
                if (s.Services.Count == 0) { l.Dispose(); return null; }
                l.service = s.Services[0];
                var c = await l.service.GetCharacteristicsAsync(BluetoothCacheMode.Uncached).AsTask(SppLink.Timeout(8));
                l.write = c.Characteristics.FirstOrDefault(x => x.Uuid == Id(1));
                l.notify = c.Characteristics.FirstOrDefault(x => x.Uuid == Id(2));
                if (l.write == null || l.notify == null) { l.Dispose(); return null; }
                l.notify.ValueChanged += (_, e) => l.Received?.Invoke(e.CharacteristicValue.ToArray());
                l.dev.ConnectionStatusChanged += (d, _) => { if (d.ConnectionStatus == BluetoothConnectionStatus.Disconnected && !l.disposed) l.Closed?.Invoke(); };
                var st = await l.notify.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify).AsTask(SppLink.Timeout(8));
                if (st != GattCommunicationStatus.Success) { l.Dispose(); return null; }
                return l;
            }
            catch { l.Dispose(); throw; }
        }

        public async Task Send(byte[] data)
        {
            var r = await write.WriteValueAsync(data.AsBuffer(), GattWriteOption.WriteWithoutResponse).AsTask(SppLink.Timeout(4));
            if (r != GattCommunicationStatus.Success) throw new System.IO.IOException("Bluetooth write failed");
        }

        public void Dispose() { if (disposed) return; disposed = true; service?.Dispose(); dev?.Dispose(); }
    }

    /// <summary>A pretend N20 that speaks the real protocol, for --demo and --selftest.</summary>
    sealed class DemoLink : ILink
    {
        readonly FrameReader reader = new FrameReader();
        public readonly System.Collections.Generic.Dictionary<byte, byte[]> Values = new System.Collections.Generic.Dictionary<byte, byte[]>
        {
            [Item.Battery] = new byte[] { 90, 85, 0x80 | 70 }, [Item.Noise] = new byte[] { 1, 5, 0 }, [Item.Eq] = Presets.All[0].Value.Encode(),
            [Item.Keys] = new byte[] { 1, 0, 2, 0, 3, 1, 4, 1, 5, 2, 6, 3, 9, 4, 10, 11 }, [Item.GameConfig] = new byte[] { 0, 0 },
            [Item.Sleep] = new byte[] { 2 }, [Item.Multipoint] = new byte[] { 1 }, [Item.Balance] = new byte[] { 50 }, [Item.BeepVolume] = new byte[] { 5, 8 },
            [Item.AutoOff] = new byte[] { 0x1E, 0 }, [Item.Timer] = new byte[] { 0xFF, 0xFF, 0, 0 }, [Item.Firmware] = new byte[] { 2, 0, 2 },
        };
        DateTime changed;
        public string Name => "Demo";
        public event Action<byte[]> Received;
        public event Action Closed { add { } remove { } }

        public async Task Send(byte[] data)
        {
            foreach (var f in reader.Feed(data))
            {
                if (f.Op != Rcsp.Custom) continue;
                byte[] answer = new byte[0];
                foreach (var kv in Rcsp.Items(f.Data))
                {
                    if (kv.Key == Item.Request) { if (Values.TryGetValue(kv.Value[0], out var v)) answer = new[] { kv.Value[0], (byte)v.Length }.Concat(v).ToArray(); else return; }
                    else if (kv.Key == Item.Keys) { var t = Values[Item.Keys]; for (int i = 0; i < t.Length; i += 2) if (t[i] == kv.Value[0]) t[i + 1] = kv.Value[1]; }
                    else if (kv.Key == Item.BeepVolume) Values[Item.BeepVolume][0] = kv.Value[0];
                    else if (kv.Key == Item.Noise)
                    {
                        // Like the real N20: a change too soon after the last one is acknowledged but ignored.
                        if ((DateTime.UtcNow - changed).TotalMilliseconds < 2000) continue;
                        changed = DateTime.UtcNow;
                        Values[Item.Noise] = kv.Value;
                    }
                    else Values[kv.Key] = kv.Value;
                }
                await Task.Delay(10);
                var frame = Rcsp.Build(0, f.Op, new byte[] { 0, f.Sn }.Concat(answer).ToArray());
                int cut = frame.Length / 2; // real notifications arrive in pieces too
                Received?.Invoke(frame.Take(cut).ToArray());
                Received?.Invoke(frame.Skip(cut).ToArray());
            }
        }
        public void Dispose() { }
    }
}
