using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Interop;
using Microsoft.Win32;
using PixelLogic.Core;

namespace PixelLogic.Windows
{
    public class WinPlatform : IPlatform
    {
        public WinPlatform(IAlerts alerts)
        {
            Input = new WinInput();
            Screen = new WinScreen();
            Alerts = alerts;
        }

        public IInput Input { get; private set; }
        public IScreen Screen { get; private set; }
        public IAlerts Alerts { get; private set; }

        public void SetPreciseTiming(bool on)
        {
            if (on) Native.timeBeginPeriod(1); else Native.timeEndPeriod(1);
        }
    }

    /// <summary>System-wide hotkeys (RegisterHotKey) delivered to an invisible window, so they work while PixelLogic is hidden.</summary>
    public class HotkeyManager : IDisposable
    {
        readonly HwndSource window;
        readonly Dictionary<int, Action> actions = new Dictionary<int, Action>();

        public HotkeyManager()
        {
            window = new HwndSource(new HwndSourceParameters("PixelLogic hotkeys") { Width = 0, Height = 0, WindowStyle = 0 });
            window.AddHook(Hook);
        }

        IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            Action a;
            if (msg == Native.WM_HOTKEY && actions.TryGetValue(w.ToInt32(), out a)) { handled = true; a(); }
            return IntPtr.Zero;
        }

        public void Clear()
        {
            foreach (int id in actions.Keys) Native.UnregisterHotKey(window.Handle, id);
            actions.Clear();
        }

        /// <summary>Returns null on success, otherwise a message for the user. An empty hotkey is allowed and means "none".</summary>
        public string Register(int id, string hotkey, Action action)
        {
            if (string.IsNullOrEmpty(hotkey)) return null;
            uint mods, vk;
            string error = Parse(hotkey, out mods, out vk);
            if (error != null) return error;
            if (!Native.RegisterHotKey(window.Handle, id, mods | 0x4000, vk))
                return L.F("{0} is already used by another program or by Windows.", hotkey);
            actions[id] = action;
            return null;
        }

        public static string Parse(string hotkey, out uint mods, out uint vk)
        {
            mods = vk = 0;
            foreach (string k in Engine.SplitKeys(hotkey))
            {
                int code = KeyNames.ToVk(k);
                if (code == 0) return L.F("Unknown key: {0}", k);
                if (code == 0xA4 || code == 0xA5) mods |= 1;
                else if (code == 0xA2 || code == 0xA3) mods |= 2;
                else if (code == 0xA0 || code == 0xA1) mods |= 4;
                else if (code == 0x5B || code == 0x5C) mods |= 8;
                else if (vk != 0) return L.T("A hotkey can have only one main key plus Ctrl, Alt, Shift or Win.");
                else vk = (uint)code;
            }
            return vk == 0 ? L.T("A hotkey needs a main key, not only Ctrl, Alt, Shift or Win.") : null;
        }

        public void Dispose()
        {
            Clear();
            window.Dispose();
        }
    }

    /// <summary>"Run at Windows startup" for the current user only: one value under HKCU\...\Run, removed when switched off.</summary>
    public static class StartupEntry
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ValueName = "PixelLogic";

        public static string ExePath { get { return Assembly.GetExecutingAssembly().Location; } }
        static string Command { get { return "\"" + ExePath + "\" --startup"; } }

        public static bool Enabled
        {
            get
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue(ValueName) != null;
            }
            set
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                    if (value) k.SetValue(ValueName, Command);
                    else k.DeleteValue(ValueName, false);
            }
        }

        /// <summary>Keeps the entry valid after the program file has been moved.</summary>
        public static void Refresh()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                if (k != null && k.GetValue(ValueName) != null && !Command.Equals(k.GetValue(ValueName))) k.SetValue(ValueName, Command);
        }
    }
}
