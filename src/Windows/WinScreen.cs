using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using PixelLogic.Core;

namespace PixelLogic.Windows
{
    /// <summary>
    /// Copies small screen rectangles with BitBlt into a reused DIB section. Only the requested rectangle is read.
    /// All coordinates are physical pixels (the process is per-monitor DPI aware).
    /// </summary>
    public class WinScreen : IScreen, IDisposable
    {
        readonly object sync = new object();
        IntPtr memDc, bitmap, oldBitmap, bits;
        int width, height;

        public RectI VirtualBounds
        {
            get
            {
                return new RectI(Native.GetSystemMetrics(76), Native.GetSystemMetrics(77), Native.GetSystemMetrics(78), Native.GetSystemMetrics(79));
            }
        }

        public RectI MonitorAt(int x, int y)
        {
            var info = new Native.MONITORINFO { Size = Marshal.SizeOf(typeof(Native.MONITORINFO)) };
            if (!Native.GetMonitorInfo(Native.MonitorFromPoint(new Native.POINT { X = x, Y = y }, 2), ref info)) return VirtualBounds;
            Native.RECT m = info.Monitor;
            return new RectI(m.Left, m.Top, m.Right - m.Left, m.Bottom - m.Top);
        }

        public void Capture(RectI r, PixelBuffer target)
        {
            lock (sync)
            {
                IntPtr screen = Native.GetDC(IntPtr.Zero);
                try
                {
                    if (r.W != width || r.H != height) Allocate(screen, r.W, r.H);
                    if (!Native.BitBlt(memDc, 0, 0, r.W, r.H, screen, r.X, r.Y, Native.SRCCOPY))
                        throw new InvalidOperationException(L.T("Windows did not allow reading the screen (locked session or secure prompt)."));
                    Native.GdiFlush();
                    target.Resize(r.W, r.H);
                    Marshal.Copy(bits, target.Data, 0, r.W * r.H);
                }
                finally { Native.ReleaseDC(IntPtr.Zero, screen); }
            }
        }

        void Allocate(IntPtr screen, int w, int h)
        {
            Free();
            var info = new Native.BITMAPINFO { Size = 40, Width = w, Height = -h, Planes = 1, BitCount = 32 };
            memDc = Native.CreateCompatibleDC(screen);
            bitmap = Native.CreateDIBSection(memDc, ref info, 0, out bits, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero) { Free(); throw new InvalidOperationException(L.T("The region is too large.")); }
            oldBitmap = Native.SelectObject(memDc, bitmap);
            width = w;
            height = h;
        }

        void Free()
        {
            if (bitmap != IntPtr.Zero)
            {
                Native.SelectObject(memDc, oldBitmap);
                Native.DeleteObject(bitmap);
            }
            if (memDc != IntPtr.Zero) Native.DeleteDC(memDc);
            memDc = bitmap = IntPtr.Zero;
            width = height = 0;
        }

        public void Dispose() { lock (sync) Free(); }

        public string ActiveWindowTitle()
        {
            var sb = new StringBuilder(512);
            Native.GetWindowText(Native.GetForegroundWindow(), sb, sb.Capacity);
            return sb.ToString();
        }

        public PixelBuffer DecodeImage(string base64Png)
        {
            try
            {
                using (Bitmap b = ToBitmap(base64Png)) return FromBitmap(b);
            }
            catch (Exception) { return null; }     // damaged text or image data: the caller reports it
        }

        public static Bitmap ToBitmap(string base64Png)
        {
            using (var ms = new MemoryStream(Convert.FromBase64String(base64Png)))
            using (var b = new Bitmap(ms)) return b.Clone(new Rectangle(0, 0, b.Width, b.Height), PixelFormat.Format32bppRgb);
        }

        public static PixelBuffer FromBitmap(Bitmap b)
        {
            var p = new PixelBuffer();
            p.Resize(b.Width, b.Height);
            BitmapData d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            for (int y = 0; y < b.Height; y++) Marshal.Copy(d.Scan0 + y * d.Stride, p.Data, y * b.Width, b.Width);
            b.UnlockBits(d);
            return p;
        }

        public static string ToBase64Png(Bitmap b)
        {
            using (var ms = new MemoryStream())
            {
                b.Save(ms, ImageFormat.Png);
                return Convert.ToBase64String(ms.ToArray());
            }
        }

        public static Bitmap CaptureBitmap(RectI r)
        {
            var b = new Bitmap(r.W, r.H, PixelFormat.Format32bppRgb);
            using (Graphics g = Graphics.FromImage(b)) g.CopyFromScreen(r.X, r.Y, 0, 0, b.Size);
            return b;
        }
    }
}
