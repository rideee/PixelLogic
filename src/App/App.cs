using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using PixelLogic.Core;
using PixelLogic.UI;
using PixelLogic.Windows;

[assembly: AssemblyTitle("PixelLogic")]
[assembly: AssemblyProduct("PixelLogic")]
[assembly: AssemblyDescription("Visual auto-clicker and automation")]
[assembly: AssemblyCompany("rideee")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace PixelLogic
{
    /// <summary>Connects the engine, the window, the tray icon, hotkeys and settings.</summary>
    public class App : Application
    {
        static readonly uint ShowMessage = Native.RegisterWindowMessage("PixelLogic.ShowWindow");

        public new static App Current { get { return (App)Application.Current; } }
        public static string Version { get { return Assembly.GetExecutingAssembly().GetName().Version.ToString(3); } }

        public AppSettings Settings { get; private set; }
        public Editor Editor { get; private set; }
        public Engine Engine { get; private set; }
        public IPlatform Platform { get; private set; }
        public WinAlerts Alerts { get; private set; }
        public HotkeyManager Hotkeys { get; private set; }
        public MainWindow Window { get; private set; }
        public bool Exiting { get; private set; }

        TrayIcon tray;
        HwndSource messages;
        EngineOptions running;
        int suspended;

        [STAThread]
        public static void Main(string[] args)
        {
            bool first;
            using (new Mutex(true, "PixelLogic.SingleInstance", out first))
            {
                if (!first)
                {
                    Native.AllowSetForegroundWindow(-1);
                    Native.PostMessage(Native.HWND_BROADCAST, ShowMessage, IntPtr.Zero, IntPtr.Zero);
                    return;
                }
                var app = new App();
                app.Init();
                app.Open(args);
                app.Run();
            }
        }

        /// <summary>Creates all parts but shows nothing yet.</summary>
        public void Init()
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            // A mostly static window needs no GPU: this leaves it to the game, saves memory and avoids
            // blank WPF windows seen with some graphics drivers.
            System.Windows.Media.RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            DispatcherUnhandledException += (s, e) =>
            {
                e.Handled = true;
                WriteCrash(e.Exception);
                Ui.Error(Window, L.T("Something went wrong:") + "\n\n" + e.Exception.Message);
            };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => WriteCrash(e.ExceptionObject);

            Settings = AppSettings.Load();
            L.Load(Ui.ResourceText(Settings.Language == "pl" ? "pl.txt" : "en.txt"));
            Ui.LoadTheme();
            Editor = new Editor(Settings);
            Alerts = new WinAlerts(Dispatcher, () => Settings, t => { if (tray != null) tray.Notify(t); }, t => Engine.Log(LogLevel.Warning, t));
            Platform = new WinPlatform(Alerts);
            Engine = new Engine(Platform);
            Hotkeys = new HotkeyManager();
            Window = new MainWindow(this);
            Engine.Logged += Window.AddLog;
            Engine.StateChanged += s => Dispatcher.BeginInvoke((Action)(() => OnState()));
            if (AppSettings.LoadError != null) Engine.Log(LogLevel.Warning, L.F("Settings could not be read, defaults are used: {0}", AppSettings.LoadError));
        }

        void Open(string[] args)
        {
            tray = new TrayIcon(this);
            messages = new HwndSource(new HwndSourceParameters("PixelLogic messages") { Width = 0, Height = 0, WindowStyle = 0 });
            messages.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if ((uint)msg == ShowMessage) ShowWindow();
                return IntPtr.Zero;
            });
            SessionEnding += delegate { Engine.Stop(); SaveSettings(); };
            StartupEntry.Refresh();

            bool hidden = Settings.StartMinimized || args.Contains("--minimized");
            if (!hidden) ShowWindow();
            string file = args.FirstOrDefault(a => !a.StartsWith("--"));
            if (file != null) Window.OpenFile(file);
            else if (Settings.LastProfile != "")
            {
                if (File.Exists(Settings.LastProfile)) Window.OpenFile(Settings.LastProfile);
                else Engine.Log(LogLevel.Warning, L.F("The last profile no longer exists: {0}", Settings.LastProfile));
            }
            RegisterHotkeys();
            OnState();
            if (hidden) TrimMemory();
        }

        static void WriteCrash(object error)
        {
            try
            {
                Directory.CreateDirectory(AppSettings.Folder);
                File.AppendAllText(Path.Combine(AppSettings.Folder, "errors.log"), DateTime.Now + "  " + Version + "\r\n" + error + "\r\n\r\n");
            }
            catch (IOException) { }       // reporting an error must not cause another one
        }

        // ------------------------------------------------------------ running

        /// <summary>Starts or resumes. Pass blocks to run only a part of the profile.</summary>
        public void Start(List<Block> only)
        {
            if (Engine.State == RunState.Paused) { Engine.Resume(); return; }
            if (Engine.IsActive) return;
            running = Settings.ToEngineOptions();
            if (Engine.Start(Editor.Profile, running, only) && Settings.MinimizeOnStart) Window.WindowState = WindowState.Minimized;
        }

        public void SetLogSteps(bool on)
        {
            Settings.LogSteps = on;
            if (running != null) running.LogSteps = on;
        }

        void OnState()
        {
            Window.ShowState(Engine.State);
            if (tray != null) tray.Update();
        }

        public static string StateName(RunState s)
        {
            return L.T(s == RunState.Running ? "Running" : s == RunState.Paused ? "Paused" : s == RunState.Stopped ? "Stopped" : "Idle");
        }

        public static string StateColor(RunState s)
        {
            return s == RunState.Running ? "#34D399" : s == RunState.Paused ? "#FBBF24" : s == RunState.Stopped ? "#F87171" : "#8A97AC";
        }

        // ------------------------------------------------------------ hotkeys

        void RegisterHotkeys()
        {
            Hotkeys.Clear();
            string[] problems =
            {
                Hotkeys.Register(1, Settings.HotkeyStart, () => Start(null)),
                Hotkeys.Register(2, Settings.HotkeyPause, Engine.Pause),
                Hotkeys.Register(3, Settings.HotkeyStop, Engine.Stop)
            };
            foreach (string p in problems.Where(p => p != null))
                Engine.Log(LogLevel.Warning, L.T("Hotkey not active:") + " " + p + " " + L.T("Change it in Settings."));
            Window.ShowHotkeys();
        }

        /// <summary>While keys are being recorded the hotkeys must not fire. Calls may be nested.</summary>
        public void SuspendHotkeys(bool on)
        {
            // Emergency Stop must always stay reachable during a run
            suspended = Math.Max(0, suspended + (on ? 1 : -1));
            if (on && suspended == 1 && !Engine.IsActive) Hotkeys.Clear();
            else if (!on && suspended == 0) RegisterHotkeys();
        }

        // ------------------------------------------------------------ window

        public void ShowWindow()
        {
            Window.Show();
            if (Window.WindowState == WindowState.Minimized) Window.WindowState = WindowState.Normal;
            Window.Activate();
        }

        /// <summary>Keeps PixelLogic out of its own screen captures during a live preview (Windows 10 2004 or newer).</summary>
        public void HideFromCapture(bool on)
        {
            Native.SetWindowDisplayAffinity(new WindowInteropHelper(Window).Handle, on ? Native.WDA_EXCLUDEFROMCAPTURE : Native.WDA_NONE);
        }

        public void TrimMemory()
        {
            GC.Collect();
            using (Process p = Process.GetCurrentProcess()) Native.SetProcessWorkingSetSize(p.Handle, new IntPtr(-1), new IntPtr(-1));
        }

        void SaveSettings()
        {
            try { Settings.Save(); }
            catch (Exception ex) { WriteCrash(ex); }
        }

        public void Quit()
        {
            Engine.Stop();
            if (!Window.ConfirmDiscard()) return;
            Exiting = true;
            Engine.Join(2000);
            SaveSettings();
            Hotkeys.Dispose();
            messages.Dispose();
            tray.Dispose();
            Shutdown();
        }
    }
}
