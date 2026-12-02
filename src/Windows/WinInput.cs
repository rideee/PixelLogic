using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using PixelLogic.Core;

namespace PixelLogic.Windows
{
    /// <summary>Mouse and keyboard output through SendInput - the same path real devices take.</summary>
    public class WinInput : IInput
    {
        static readonly int Size = Marshal.SizeOf(typeof(Native.INPUT));

        static void Send(params Native.INPUT[] inputs)
        {
            if (Native.SendInput((uint)inputs.Length, inputs, Size) != inputs.Length)
                throw new InvalidOperationException(L.T("Windows blocked the simulated input (a secure prompt or another program running as administrator)."));
        }

        static Native.INPUT Mouse(uint flags, int data = 0, int dx = 0, int dy = 0)
        {
            var i = new Native.INPUT { Type = 0 };
            i.U.Mouse = new Native.MOUSEINPUT { Flags = flags, Data = data, Dx = dx, Dy = dy };
            return i;
        }

        static Native.INPUT Keyboard(ushort vk, ushort scan, uint flags)
        {
            var i = new Native.INPUT { Type = 1 };
            i.U.Keyboard = new Native.KEYBDINPUT { Vk = vk, Scan = scan, Flags = flags };
            return i;
        }

        public void GetCursor(out int x, out int y)
        {
            Native.POINT p;
            Native.GetCursorPos(out p);
            x = p.X;
            y = p.Y;
        }

        public void MoveTo(int x, int y)
        {
            int vx = Native.GetSystemMetrics(76), vy = Native.GetSystemMetrics(77);
            int vw = Native.GetSystemMetrics(78), vh = Native.GetSystemMetrics(79);
            // absolute coordinates are 0..65535 over the virtual desktop; aim at the middle of the pixel
            int nx = (int)(((x - vx) * 65536L + 32768) / vw), ny = (int)(((y - vy) * 65536L + 32768) / vh);
            Send(Mouse(0x0001 | 0x8000 | 0x4000, 0, nx, ny));
            Native.POINT p;
            if (Native.GetCursorPos(out p) && (p.X != x || p.Y != y)) Native.SetCursorPos(x, y);
        }

        public void Button(string button, bool down)
        {
            uint flag;
            // with swapped buttons Windows exchanges left and right, so exchange them back to keep "left" the main button
            bool swapped = Native.GetSystemMetrics(23) != 0;
            if (button == "middle") flag = down ? 0x20u : 0x40u;
            else if ((button == "right") != swapped) flag = down ? 0x08u : 0x10u;
            else flag = down ? 0x02u : 0x04u;
            Send(Mouse(flag));
        }

        public void Scroll(int notches, bool horizontal)
        {
            if (notches != 0) Send(Mouse(horizontal ? 0x1000u : 0x0800u, notches * 120));
        }

        public void Key(string key, bool down)
        {
            int vk = KeyNames.ToVk(key);
            if (vk == 0) throw new InvalidOperationException(L.F("Unknown key: {0}", key));
            uint flags = down ? 0u : 2u;
            if (KeyNames.IsExtended(vk)) flags |= 1;
            // both the virtual key and the scan code are filled in: games usually look at the latter
            Send(Keyboard((ushort)vk, (ushort)Native.MapVirtualKey((uint)vk, 0), flags));
        }

        public void TypeChar(char c)
        {
            if (c == '\n' || c == '\r' || c == '\t')
            {
                string key = c == '\t' ? "Tab" : "Enter";
                Key(key, true);
                Key(key, false);
                return;
            }
            Send(Keyboard(0, c, 4), Keyboard(0, c, 4 | 2));
        }

        public bool IsKnownKey(string key) { return KeyNames.ToVk(key) != 0; }
    }

    /// <summary>Names shown in the UI and stored in profiles, mapped to Windows virtual-key codes.</summary>
    public static class KeyNames
    {
        static readonly Dictionary<string, int> map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<int, string> names = new Dictionary<int, string>();
        static readonly HashSet<int> extended = new HashSet<int> { 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2C, 0x2D, 0x2E, 0x5B, 0x5C, 0x5D, 0x6F, 0x90, 0xA3, 0xA5 };

        static void Add(int vk, params string[] list)
        {
            foreach (string n in list) map[n] = vk;
            if (!names.ContainsKey(vk)) names[vk] = list[0];
        }

        static KeyNames()
        {
            for (char c = 'A'; c <= 'Z'; c++) Add(c, c.ToString());
            for (char c = '0'; c <= '9'; c++) Add(c, c.ToString());
            for (int i = 1; i <= 24; i++) Add(0x6F + i, "F" + i);
            for (int i = 0; i <= 9; i++) Add(0x60 + i, "Num" + i, "Numpad" + i);
            Add(0xA2, "Ctrl", "Control", "LCtrl"); Add(0xA3, "RCtrl");
            Add(0xA0, "Shift", "LShift"); Add(0xA1, "RShift");
            Add(0xA4, "Alt", "LAlt"); Add(0xA5, "AltGr", "RAlt");
            Add(0x5B, "Win", "LWin"); Add(0x5C, "RWin");
            Add(0x0D, "Enter", "Return"); Add(0x1B, "Esc", "Escape"); Add(0x20, "Space"); Add(0x09, "Tab"); Add(0x08, "Backspace");
            Add(0x2E, "Delete", "Del"); Add(0x2D, "Insert", "Ins"); Add(0x24, "Home"); Add(0x23, "End");
            Add(0x21, "PageUp", "PgUp"); Add(0x22, "PageDown", "PgDn");
            Add(0x26, "Up"); Add(0x28, "Down"); Add(0x25, "Left"); Add(0x27, "Right");
            Add(0x14, "CapsLock"); Add(0x90, "NumLock"); Add(0x91, "ScrollLock"); Add(0x2C, "PrintScreen"); Add(0x13, "Pause"); Add(0x5D, "Menu");
            Add(0x6A, "NumMultiply"); Add(0x6B, "NumPlus"); Add(0x6D, "NumMinus"); Add(0x6E, "NumDecimal"); Add(0x6F, "NumDivide");
            Add(0xBB, "Plus", "="); Add(0xBD, "Minus", "-"); Add(0xBC, "Comma", ","); Add(0xBE, "Period", ".");
            Add(0xBA, "Semicolon", ";"); Add(0xBF, "Slash", "/"); Add(0xC0, "Backquote", "`"); Add(0xDB, "BracketLeft", "[");
            Add(0xDC, "Backslash", "\\"); Add(0xDD, "BracketRight", "]"); Add(0xDE, "Quote", "'"); Add(0xE2, "OEM102");
            Add(0xAD, "VolumeMute"); Add(0xAE, "VolumeDown"); Add(0xAF, "VolumeUp");
            Add(0xB0, "MediaNext"); Add(0xB1, "MediaPrev"); Add(0xB2, "MediaStop"); Add(0xB3, "MediaPlay");
        }

        public static int ToVk(string name)
        {
            int vk;
            return name != null && map.TryGetValue(name.Trim(), out vk) ? vk : 0;
        }

        public static string FromVk(int vk)
        {
            if (vk == 0x11) vk = 0xA2;
            if (vk == 0x10) vk = 0xA0;
            if (vk == 0x12) vk = 0xA4;
            string n;
            return names.TryGetValue(vk, out n) ? n : null;
        }

        public static bool IsExtended(int vk) { return extended.Contains(vk) || vk >= 0xAD && vk <= 0xB3; }
        public static bool IsModifier(int vk) { return vk >= 0xA0 && vk <= 0xA5 || vk == 0x5B || vk == 0x5C || vk >= 0x10 && vk <= 0x12; }
    }
}
