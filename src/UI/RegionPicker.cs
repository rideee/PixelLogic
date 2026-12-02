using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Windows.Threading;
using PixelLogic.Core;
using PixelLogic.Windows;

namespace PixelLogic.UI
{
    public class PickResult
    {
        public RectI Region;
        public string Image;       // PNG, base64 (region mode)
        public string Color;       // #RRGGBB (point mode)
    }

    /// <summary>
    /// Full-screen overlay with a frozen screenshot for choosing a region or a point. It is a WinForms window because
    /// WinForms works in physical pixels, so one window can span monitors with different scaling.
    /// </summary>
    public class RegionPicker : Form
    {
        readonly Bitmap shot, dimmed;
        readonly bool point;
        readonly Point origin;
        Point start, cursor;
        bool dragging;
        Rectangle selection;
        PickResult result;

        /// <summary>Hides PixelLogic, waits for the configured delay, shows the overlay and reports the choice unless it was cancelled.</summary>
        public static void Pick(bool point, Action<PickResult> done)
        {
            PickResult r = null;
            WithHiddenWindow(() =>
            {
                RectI v = App.Current.Platform.Screen.VirtualBounds;
                using (Bitmap shot = WinScreen.CaptureBitmap(v))
                using (var f = new RegionPicker(shot, v, point))
                {
                    f.ShowDialog();
                    r = f.result;
                }
            }, () => { if (r != null) done(r); });
        }

        public static void WithHiddenWindow(Action action, Action after = null)
        {
            App app = App.Current;
            if (app.Engine.IsActive) { Ui.Error(app.Window, L.T("Stop the run first.")); return; }
            app.SuspendHotkeys(true);
            app.Window.Hide();
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(app.Settings.PickDelay) };
            t.Tick += delegate
            {
                t.Stop();
                string error = null;
                try { action(); }
                catch (Exception ex) { error = ex.Message; }
                app.SuspendHotkeys(false);
                app.ShowWindow();
                if (error != null) Ui.Error(app.Window, error);
                else if (after != null) after();
            };
            t.Start();
        }

        RegionPicker(Bitmap shot, RectI v, bool point)
        {
            this.shot = shot;
            this.point = point;
            origin = new Point(v.X, v.Y);
            dimmed = new Bitmap(shot.Width, shot.Height, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(dimmed))
            using (var shade = new SolidBrush(Color.FromArgb(point ? 40 : 110, 0, 0, 0)))
            {
                g.DrawImageUnscaled(shot, 0, 0);
                g.FillRectangle(shade, 0, 0, shot.Width, shot.Height);
            }
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(v.X, v.Y, v.W, v.H);
            TopMost = true;
            ShowInTaskbar = false;
            KeyPreview = true;
            DoubleBuffered = true;
            Cursor = Cursors.Cross;
            cursor = ToLocal(System.Windows.Forms.Cursor.Position);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            // set the size once more: Windows limits a window created larger than one monitor
            Native.SetWindowPos(Handle, Native.HWND_TOPMOST, origin.X, origin.Y, shot.Width, shot.Height, Native.SWP_SHOWWINDOW);
            Native.SetForegroundWindow(Handle);
            Activate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) dimmed.Dispose();
            base.Dispose(disposing);
        }

        Point ToLocal(Point p) { return new Point(p.X - origin.X, p.Y - origin.Y); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { Close(); return; }
            if (e.Button != MouseButtons.Left) return;
            if (point)
            {
                Color c = shot.GetPixel(Clamp(e.X, shot.Width), Clamp(e.Y, shot.Height));
                result = new PickResult { Region = new RectI(e.X + origin.X, e.Y + origin.Y, 1, 1), Color = string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B) };
                Close();
                return;
            }
            start = e.Location;
            dragging = true;
        }

        static int Clamp(int v, int size) { return Math.Max(0, Math.Min(size - 1, v)); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            InvalidateOverlay();
            cursor = e.Location;
            if (dragging)
                selection = Rectangle.Intersect(new Rectangle(0, 0, shot.Width, shot.Height),
                    Rectangle.FromLTRB(Math.Min(start.X, cursor.X), Math.Min(start.Y, cursor.Y), Math.Max(start.X, cursor.X) + 1, Math.Max(start.Y, cursor.Y) + 1));
            InvalidateOverlay();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!dragging || e.Button != MouseButtons.Left) return;
            dragging = false;
            if (selection.Width < 3 || selection.Height < 3) { selection = Rectangle.Empty; Invalidate(); return; }
            using (Bitmap crop = shot.Clone(selection, PixelFormat.Format32bppRgb))
                result = new PickResult
                {
                    Region = new RectI(selection.X + origin.X, selection.Y + origin.Y, selection.Width, selection.Height),
                    Image = WinScreen.ToBase64Png(crop)
                };
            Close();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            int step = e.Shift ? 10 : 1;
            Point p = System.Windows.Forms.Cursor.Position;
            if (e.KeyCode == Keys.Escape) Close();
            else if (e.KeyCode == Keys.Left) System.Windows.Forms.Cursor.Position = new Point(p.X - step, p.Y);
            else if (e.KeyCode == Keys.Right) System.Windows.Forms.Cursor.Position = new Point(p.X + step, p.Y);
            else if (e.KeyCode == Keys.Up) System.Windows.Forms.Cursor.Position = new Point(p.X, p.Y - step);
            else if (e.KeyCode == Keys.Down) System.Windows.Forms.Cursor.Position = new Point(p.X, p.Y + step);
        }

        protected override bool IsInputKey(Keys k) { return true; }

        // ---- drawing: only the changed area is repainted, the overlay can be very large

        const int LensPixels = 17, LensZoom = 9, LensSize = LensPixels * LensZoom;

        Rectangle LensRect()
        {
            Rectangle screen = Screen.FromPoint(new Point(cursor.X + origin.X, cursor.Y + origin.Y)).Bounds;
            screen.Offset(-origin.X, -origin.Y);
            int w = LensSize + 2, h = LensSize + 64;
            int x = cursor.X + 24 + w > screen.Right ? cursor.X - 24 - w : cursor.X + 24;
            int y = cursor.Y + 24 + h > screen.Bottom ? cursor.Y - 24 - h : cursor.Y + 24;
            return new Rectangle(x, y, w, h);
        }

        void InvalidateOverlay()
        {
            Rectangle lens = LensRect();
            lens.Inflate(4, 4);
            Invalidate(lens);
            Invalidate(new Rectangle(cursor.X, 0, 1, Height));
            Invalidate(new Rectangle(0, cursor.Y, Width, 1));
            if (selection.IsEmpty) return;
            Rectangle s = selection;
            s.Inflate(4, 4);
            Invalidate(s);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.CompositingMode = CompositingMode.SourceCopy;
            g.DrawImage(dimmed, e.ClipRectangle, e.ClipRectangle, GraphicsUnit.Pixel);
            if (!selection.IsEmpty) g.DrawImage(shot, selection, selection, GraphicsUnit.Pixel);
            g.CompositingMode = CompositingMode.SourceOver;
            using (var line = new Pen(Color.FromArgb(120, 140, 180, 255)))
            {
                g.DrawLine(line, cursor.X, 0, cursor.X, Height);
                g.DrawLine(line, 0, cursor.Y, Width, cursor.Y);
            }
            if (!selection.IsEmpty)
                using (var border = new Pen(Color.FromArgb(85, 146, 255), 2))
                    g.DrawRectangle(border, selection.X - 1, selection.Y - 1, selection.Width + 2, selection.Height + 2);
            PaintLens(g);
        }

        void PaintLens(Graphics g)
        {
            Rectangle r = LensRect();
            using (var back = new SolidBrush(Color.FromArgb(22, 26, 34))) g.FillRectangle(back, r);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            var source = new Rectangle(cursor.X - LensPixels / 2, cursor.Y - LensPixels / 2, LensPixels, LensPixels);
            g.DrawImage(shot, new Rectangle(r.X + 1, r.Y + 1, LensSize, LensSize), source, GraphicsUnit.Pixel);
            g.PixelOffsetMode = PixelOffsetMode.Default;
            int c = LensPixels / 2 * LensZoom;
            g.DrawRectangle(Pens.White, r.X + c, r.Y + c, LensZoom + 1, LensZoom + 1);
            using (var frame = new Pen(Color.FromArgb(85, 146, 255))) g.DrawRectangle(frame, r.X, r.Y, r.Width - 1, r.Height - 1);
            string size = selection.IsEmpty ? "" : "   " + selection.Width + " × " + selection.Height;
            using (var font = new Font("Segoe UI", 13, GraphicsUnit.Pixel))
            using (var muted = new SolidBrush(Color.FromArgb(160, 172, 192)))
            {
                g.DrawString("X " + (cursor.X + origin.X) + "  Y " + (cursor.Y + origin.Y), font, Brushes.White, r.X + 5, r.Y + LensSize + 5);
                g.DrawString(point ? L.T("Click a point") + size : size == "" ? L.T("Drag a rectangle") : size.Trim(), font, Brushes.White, r.X + 5, r.Y + LensSize + 23);
                g.DrawString(L.T("Esc = cancel"), font, muted, r.X + 5, r.Y + LensSize + 41);
            }
        }
    }

    /// <summary>Click-through frame drawn just outside a screen region, so it never changes the pixels being compared.</summary>
    public class RegionOutline : IDisposable
    {
        class Frame : Form
        {
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams p = base.CreateParams;
                    p.ExStyle |= 0x20 | 0x80 | 0x08000000 | 0x8;      // transparent to clicks, tool window, no activation, topmost
                    return p;
                }
            }
        }

        const int T = 3;
        readonly Frame form;
        RectI shown;

        public RegionOutline()
        {
            form = new Frame { AutoScaleMode = AutoScaleMode.None, FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, ShowInTaskbar = false };
        }

        public void Show(RectI r, bool match)
        {
            form.BackColor = match ? Color.FromArgb(52, 211, 153) : Color.FromArgb(251, 191, 36);
            if (form.Visible && r.Equals(shown)) return;
            shown = r;
            var outer = new Rectangle(0, 0, r.W + 2 * T, r.H + 2 * T);
            var region = new Region(outer);
            region.Exclude(new Rectangle(T, T, r.W, r.H));
            Region old = form.Region;
            form.Region = region;
            if (old != null) old.Dispose();
            if (!form.Visible) form.Show();
            Native.SetWindowPos(form.Handle, Native.HWND_TOPMOST, r.X - T, r.Y - T, outer.Width, outer.Height, Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
        }

        public void Hide() { form.Hide(); }
        public void Dispose() { form.Dispose(); }
    }
}
