using System;
using System.IO;
using System.Media;
using System.Windows.Media;
using System.Windows.Threading;
using PixelLogic.Core;

namespace PixelLogic.Windows
{
    /// <summary>Built-in sounds are synthesized as WAV data, so no sound files are shipped; .wav / .mp3 files go through MediaPlayer.</summary>
    public class WinAlerts : IAlerts
    {
        readonly Dispatcher ui;
        readonly Func<AppSettings> settings;
        readonly Action<string> notify;
        readonly Action<string> problem;
        SoundPlayer player;
        MediaPlayer media;
        int mediaLeft;

        public WinAlerts(Dispatcher ui, Func<AppSettings> settings, Action<string> notify, Action<string> problem)
        {
            this.ui = ui;
            this.settings = settings;
            this.notify = notify;
            this.problem = problem;
        }

        public void Notify(string text) { ui.BeginInvoke((Action)(() => notify(text))); }

        public void Play(string sound, string file, int volume, int times)
        {
            ui.BeginInvoke((Action)(() =>
            {
                AppSettings s = settings();
                if (sound == "default") { sound = s.AlertSound; file = s.AlertFile; }
                if (volume < 0) volume = s.AlertVolume;
                volume = Math.Min(100, volume);
                Stop();
                if (sound == "none") return;
                if (sound == "file" && File.Exists(file)) { PlayFile(file, volume, times); return; }
                if (sound == "file")
                {
                    problem(L.F("Sound file not found: {0}. The chime is played instead.", file));
                    sound = "chime";
                }
                PlayBuiltIn(sound, volume, times);
            }));
        }

        public void StopSound() { ui.BeginInvoke((Action)Stop); }

        void Stop()
        {
            if (player != null) { player.Stop(); player.Dispose(); player = null; }
            if (media != null) { media.Close(); media = null; }
        }

        void PlayBuiltIn(string sound, int volume, int times)
        {
            player = new SoundPlayer(new MemoryStream(Synthesize(sound, volume / 100.0, times)));
            player.Play();
        }

        void PlayFile(string file, int volume, int times)
        {
            var m = media = new MediaPlayer { Volume = volume / 100.0 };
            mediaLeft = times - 1;
            m.MediaEnded += delegate
            {
                if (m != media) return;
                if (mediaLeft-- > 0) { m.Position = TimeSpan.Zero; m.Play(); }
                else Stop();
            };
            m.MediaFailed += (s, e) =>
            {
                problem(L.F("Cannot play {0}: {1}. The chime is played instead.", Path.GetFileName(file), e.ErrorException.Message));
                if (m != media) return;
                Stop();
                PlayBuiltIn("chime", volume, times);
            };
            m.Open(new Uri(Path.GetFullPath(file)));
            m.Play();
        }

        /// <summary>16-bit mono WAV. Each note: frequency in Hz (0 = silence), length in ms.</summary>
        public static byte[] Synthesize(string sound, double volume, int times)
        {
            int[,] notes = sound == "alarm" ? new[,] { { 880, 180 }, { 660, 180 }, { 880, 180 }, { 660, 180 }, { 0, 120 } }
                : sound == "ping" ? new[,] { { 1319, 260 }, { 0, 120 } }
                : new[,] { { 784, 200 }, { 988, 200 }, { 1319, 420 }, { 0, 200 } };
            const int Rate = 22050;
            var data = new MemoryStream();
            var w = new BinaryWriter(data);
            for (int t = 0; t < times; t++)
                for (int n = 0; n < notes.GetLength(0); n++)
                {
                    int count = Rate * notes[n, 1] / 1000;
                    for (int i = 0; i < count; i++)
                    {
                        double x = (double)i / count, phase = 2 * Math.PI * notes[n, 0] * i / Rate;
                        double envelope = Math.Min(1, i / 100.0) * (sound == "alarm" ? Math.Min(1, (1 - x) * 12) : Math.Pow(1 - x, 1.5));
                        double v = notes[n, 0] == 0 ? 0 : (Math.Sin(phase) + 0.25 * Math.Sin(2 * phase)) / 1.25 * envelope;
                        w.Write((short)(v * volume * 28000));
                    }
                }
            int length = (int)data.Length;
            var file = new MemoryStream();
            w = new BinaryWriter(file);
            w.Write(0x46464952); w.Write(36 + length); w.Write(0x45564157);            // RIFF, WAVE
            w.Write(0x20746D66); w.Write(16); w.Write((short)1); w.Write((short)1);     // fmt
            w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(0x61746164); w.Write(length);                                       // data
            w.Write(data.ToArray());
            return file.ToArray();
        }
    }
}
