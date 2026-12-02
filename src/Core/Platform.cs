namespace PixelLogic.Core
{
    /// <summary>Raw 32-bit BGRA pixels. Data may be longer than Width * Height because buffers are reused.</summary>
    public class PixelBuffer
    {
        public int Width, Height;
        public int[] Data = new int[0];

        public void Resize(int w, int h)
        {
            Width = w;
            Height = h;
            if (Data.Length < w * h) Data = new int[w * h];
        }
    }

    public struct RectI
    {
        public int X, Y, W, H;
        public RectI(int x, int y, int w, int h) { X = x; Y = y; W = w; H = h; }
    }

    // Everything the engine needs from the operating system. To port PixelLogic, implement these
    // interfaces for another platform; nothing in the Core folder touches Windows directly.

    public interface IInput
    {
        void GetCursor(out int x, out int y);
        void MoveTo(int x, int y);
        void Button(string button, bool down);          // left, right, middle
        void Scroll(int notches, bool horizontal);
        void Key(string key, bool down);
        void TypeChar(char c);
        bool IsKnownKey(string key);
    }

    public interface IScreen
    {
        /// <summary>Copies only the given rectangle.</summary>
        void Capture(RectI r, PixelBuffer target);
        RectI VirtualBounds { get; }
        /// <summary>Bounds of the monitor that contains (or is nearest to) a point.</summary>
        RectI MonitorAt(int x, int y);
        PixelBuffer DecodeImage(string base64Png);
        string ActiveWindowTitle();
    }

    public interface IAlerts
    {
        /// <param name="sound">chime, alarm, ping, file, none or default (= the sound chosen in Settings)</param>
        void Play(string sound, string file, int volume, int times);
        void StopSound();
        void Notify(string text);
    }

    public interface IPlatform
    {
        IInput Input { get; }
        IScreen Screen { get; }
        IAlerts Alerts { get; }
        /// <summary>Raises or restores system timer precision while a workflow runs.</summary>
        void SetPreciseTiming(bool on);
    }
}
