using System;
using System.Globalization;
using System.IO;
using PixelLogic.Core;

namespace PixelLogic
{
    /// <summary>User settings, stored in %APPDATA%\PixelLogic\settings.json. "Run at startup" lives in the registry instead.</summary>
    public class AppSettings
    {
        public string Language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pl" ? "pl" : "en";
        public bool MinimizeToTray = true;
        public bool CloseToTray;
        public bool StartMinimized;
        public bool MinimizeOnStart;
        public string HotkeyStart = "F6", HotkeyPause = "F7", HotkeyStop = "F8";
        public int ScanInterval = 150;
        public int TimeJitter;
        public int PositionJitter;
        public int MaxIterations = 10000;
        public int LoopTimeout = 3600;
        public string AlertSound = "chime", AlertFile = "";
        public int AlertVolume = 70;
        public int PickDelay = 300;
        public bool ShowLog = true, LogSteps;
        public string LastProfile = "";
        public double WindowWidth = 1280, WindowHeight = 800;

        public static string Folder
        {
            get
            {
                return Environment.GetEnvironmentVariable("PIXELLOGIC_DATA") ??
                       Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PixelLogic");
            }
        }

        static string FilePath { get { return Path.Combine(Folder, "settings.json"); } }

        /// <summary>Set when the file existed but could not be read; defaults are used then.</summary>
        public static string LoadError;

        static int Clamp(int v, int min, int max) { return Math.Max(min, Math.Min(max, v)); }

        public static AppSettings Load()
        {
            var s = new AppSettings();
            if (!File.Exists(FilePath)) return s;
            try
            {
                JsonObject o = Json.ParseObject(File.ReadAllText(FilePath));
                s.Language = o.Str("language", s.Language);
                s.MinimizeToTray = o.Bool("minimizeToTray", s.MinimizeToTray);
                s.CloseToTray = o.Bool("closeToTray", s.CloseToTray);
                s.StartMinimized = o.Bool("startMinimized", s.StartMinimized);
                s.MinimizeOnStart = o.Bool("minimizeOnStart", s.MinimizeOnStart);
                s.HotkeyStart = o.Str("hotkeyStart", s.HotkeyStart);
                s.HotkeyPause = o.Str("hotkeyPause", s.HotkeyPause);
                s.HotkeyStop = o.Str("hotkeyStop", s.HotkeyStop);
                s.ScanInterval = Clamp(o.Int("scanInterval", s.ScanInterval), 20, 60000);
                s.TimeJitter = Clamp(o.Int("timeJitter", s.TimeJitter), 0, 60000);
                s.PositionJitter = Clamp(o.Int("positionJitter", s.PositionJitter), 0, 1000);
                s.MaxIterations = Clamp(o.Int("maxIterations", s.MaxIterations), 0, int.MaxValue);
                s.LoopTimeout = Clamp(o.Int("loopTimeout", s.LoopTimeout), 0, int.MaxValue);
                s.AlertSound = o.Str("alertSound", s.AlertSound);
                s.AlertFile = o.Str("alertFile", s.AlertFile);
                s.AlertVolume = Clamp(o.Int("alertVolume", s.AlertVolume), 0, 100);
                s.PickDelay = Clamp(o.Int("pickDelay", s.PickDelay), 100, 30000);
                s.ShowLog = o.Bool("showLog", s.ShowLog);
                s.LogSteps = o.Bool("logSteps", s.LogSteps);
                s.LastProfile = o.Str("lastProfile", s.LastProfile);
                s.WindowWidth = Clamp((int)o.Num("windowWidth", s.WindowWidth), 900, 10000);
                s.WindowHeight = Clamp((int)o.Num("windowHeight", s.WindowHeight), 560, 10000);
            }
            catch (Exception ex) { LoadError = ex.Message; }
            return s;
        }

        public void Save()
        {
            var o = new JsonObject();
            o["language"] = Language;
            o["minimizeToTray"] = MinimizeToTray;
            o["closeToTray"] = CloseToTray;
            o["startMinimized"] = StartMinimized;
            o["minimizeOnStart"] = MinimizeOnStart;
            o["hotkeyStart"] = HotkeyStart;
            o["hotkeyPause"] = HotkeyPause;
            o["hotkeyStop"] = HotkeyStop;
            o["scanInterval"] = ScanInterval;
            o["timeJitter"] = TimeJitter;
            o["positionJitter"] = PositionJitter;
            o["maxIterations"] = MaxIterations;
            o["loopTimeout"] = LoopTimeout;
            o["alertSound"] = AlertSound;
            o["alertFile"] = AlertFile;
            o["alertVolume"] = AlertVolume;
            o["pickDelay"] = PickDelay;
            o["showLog"] = ShowLog;
            o["logSteps"] = LogSteps;
            o["lastProfile"] = LastProfile;
            o["windowWidth"] = Math.Round(WindowWidth);
            o["windowHeight"] = Math.Round(WindowHeight);
            Directory.CreateDirectory(Folder);
            Profile.WriteFile(FilePath, Json.Write(o));
        }

        public EngineOptions ToEngineOptions()
        {
            return new EngineOptions { ScanInterval = ScanInterval, MaxIterations = MaxIterations, TimeoutSec = LoopTimeout, LogSteps = LogSteps };
        }

        /// <summary>New blocks start with the default variances from Settings.</summary>
        public Block NewBlock(string type)
        {
            Block b = Block.Create(type);
            if (TimeJitter > 0 && b.Spec.Field("jitter") != null && type != "every") b.Set("jitter", TimeJitter);
            if (PositionJitter > 0 && b.Spec.Field("scatter") != null && type != "drag")
                b.Set("scatter", "rect").Set("dx", PositionJitter).Set("dy", PositionJitter);
            return b;
        }
    }
}
