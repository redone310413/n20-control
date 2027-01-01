using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace N20Control
{
    /// <summary>What every window shares: the earbuds, the saved preferences and the find sound.</summary>
    sealed class Core
    {
        public readonly Buds Buds = new Buds();
        public readonly FindSound Sound = new FindSound();
        public readonly Store Memory;
        public readonly Updater Updater = new Updater();
        public event Action Changed;
        public bool Left = true, Right = true;
        public string SoundError { get; private set; }
        DateTime lastPlace;

        public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "N20Control");

        public Core(string folder)
        {
            Memory = new Store(Path.Combine(folder, "memory.txt"));
            Buds.Changed += Notify;
            Updater.Changed += Notify;
            Buds.Seen += OnSeen;
        }

        public void Notify()
        {
            if (Sound.Playing && !Buds.AudioConnected) Sound.Stop();
            Changed?.Invoke();
        }

        public void StartSound()
        {
            SoundError = Sound.Play(FindSound.FindOutput(), Left, Right) ? null : "Windows couldn't open the earbuds' sound output. Check that they are connected.";
            Notify();
        }

        public void ToggleSound() { if (Sound.Playing) { Sound.Stop(); Notify(); } else StartSound(); }

        async void OnSeen()
        {
            Memory.Seen = DateTime.Now;
            Memory.Save();
            if (Memory.RememberPlace && DateTime.Now - lastPlace > TimeSpan.FromMinutes(10)) { lastPlace = DateTime.Now; await SavePlace(); }
        }

        public async Task<bool> SavePlace() { try { return await Memory.UpdatePlace(); } catch { return false; } finally { Notify(); } }
    }
}
