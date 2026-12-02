using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using PixelLogic.Core;
using PixelLogic.Windows;

namespace PixelLogic.UI
{
    /// <summary>
    /// A small fake game for trying things out safely: a health bar that drains, a target that counts clicks and a
    /// "CAPTCHA" that appears from time to time. It always opens at the same pixel position, so the example just works.
    /// </summary>
    public class PracticeArena : Form
    {
        public const int OriginX = 120, OriginY = 160;
        public static readonly Rectangle Hp = new Rectangle(20, 52, 300, 20), Target = new Rectangle(20, 92, 400, 120), Captcha = new Rectangle(20, 232, 120, 48);
        public static readonly Color Edge = Color.FromArgb(59, 125, 240);
        const string WindowTitle = "PixelLogic practice";

        static PracticeArena open;

        readonly Timer timer = new Timer { Interval = 100 };
        readonly List<Point> hits = new List<Point>();
        double hp = 100;
        int clicks, heals, ticks;
        bool captcha;
        Point grab;

        public int Clicks { get { return clicks; } }
        public int Heals { get { return heals; } }
        public bool CaptchaVisible { get { return captcha; } }
        public IList<Point> Hits { get { return hits; } }
        public int CaptchaEvery = 200;       // ticks of 100 ms

        public static PracticeArena Open()
        {
            if (open == null || open.IsDisposed) open = new PracticeArena();
            open.Show();
            open.Location = new Point(OriginX, OriginY);
            open.Activate();
            return open;
        }

        PracticeArena()
        {
            Text = WindowTitle;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(OriginX, OriginY, 440, 330);
            TopMost = true;
            DoubleBuffered = true;
            KeyPreview = true;
            BackColor = Color.FromArgb(22, 26, 34);
            timer.Tick += delegate
            {
                hp = Math.Max(0, hp - 0.8);
                if (++ticks % CaptchaEvery == 0) captcha = true;
                Invalidate();
            };
            timer.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            timer.Dispose();
            base.OnFormClosed(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.D1) { hp = Math.Min(100, hp + 15); heals++; }
            else if (e.KeyCode == Keys.Escape) Close();
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            grab = e.Location;
            if (e.Y < 36 && e.X > Width - 40) Close();
            else if (Target.Contains(e.Location))
            {
                clicks++;
                hits.Add(e.Location);
                if (hits.Count > 300) hits.RemoveAt(0);
            }
            else if (captcha && Captcha.Contains(e.Location)) captcha = false;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && grab.Y < 36) Location = new Point(Left + e.X - grab.X, Top + e.Y - grab.Y);
        }

        static void DrawHp(Graphics g, int x, int y, double percent)
        {
            using (var back = new SolidBrush(Color.FromArgb(58, 22, 26))) g.FillRectangle(back, x, y, Hp.Width, Hp.Height);
            using (var fill = new SolidBrush(Color.FromArgb(224, 48, 48))) g.FillRectangle(fill, x, y, (int)(Hp.Width * percent / 100), Hp.Height);
        }

        static void DrawCaptcha(Graphics g, int x, int y)
        {
            // plain squares: no text, so the image is identical on every computer
            for (int j = 0; j < 4; j++)
                for (int i = 0; i < 10; i++)
                    g.FillRectangle((i * 7 + j * 5) % 3 == 0 ? Brushes.Black : Brushes.Gold, x + i * 12, y + j * 12, 12, 12);
        }

        public static string FullHpImage() { return Render(Hp.Size, g => DrawHp(g, 0, 0, 100)); }
        public static string CaptchaImage() { return Render(Captcha.Size, g => DrawCaptcha(g, 0, 0)); }

        static string Render(Size size, Action<Graphics> draw)
        {
            using (var b = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppRgb))
            {
                using (Graphics g = Graphics.FromImage(b)) draw(g);
                return WinScreen.ToBase64Png(b);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            using (var edge = new SolidBrush(Edge))
            {
                g.FillRectangle(edge, 0, 0, Width, 4);
                g.FillRectangle(edge, 0, Height - 4, Width, 4);
                g.FillRectangle(edge, 0, 0, 4, Height);
                g.FillRectangle(edge, Width - 4, 0, 4, Height);
            }
            DrawHp(g, Hp.X, Hp.Y, hp);
            using (var card = new SolidBrush(Color.FromArgb(37, 45, 58)))
            {
                g.FillRectangle(card, Target);
                g.FillRectangle(card, Captcha);
            }
            if (captcha) DrawCaptcha(g, Captcha.X, Captcha.Y);
            foreach (Point p in hits) g.FillRectangle(Brushes.MediumSpringGreen, p.X - 1, p.Y - 1, 3, 3);
            using (var font = new Font("Segoe UI", 13, GraphicsUnit.Pixel))
            using (var bold = new Font("Segoe UI Semibold", 14, GraphicsUnit.Pixel))
            using (var muted = new SolidBrush(Color.FromArgb(160, 172, 192)))
            {
                g.DrawString(L.T("Practice window"), bold, Brushes.White, 18, 16);
                g.DrawString("×", bold, Brushes.White, Width - 30, 14);
                g.DrawString("HP " + (int)hp + "%", font, Brushes.White, Hp.Right + 10, Hp.Y + 1);
                g.DrawString(L.T("Target - click here"), font, muted, Target.X + 10, Target.Y + 8);
                g.DrawString(L.F("Clicks: {0}", clicks) + "     " + L.F("Heals (key 1): {0}", heals), font, Brushes.White, Captcha.Right + 18, Captcha.Y + 2);
                g.DrawString(captcha ? L.T("← \"CAPTCHA\": click it to continue") : L.T("← a fake CAPTCHA appears here"), font, muted, Captcha.Right + 18, Captcha.Y + 24);
                g.DrawString(L.T("Health drains by itself. Esc closes this window."), font, muted, 18, 296);
            }
        }
    }

    /// <summary>The built-in example. It is also exported to examples/practice-heal-and-click.json.</summary>
    public static class Examples
    {
        static Condition Image(Rectangle r, string image, int minSimilarity)
        {
            return new Condition("image").Set("x", PracticeArena.OriginX + r.X).Set("y", PracticeArena.OriginY + r.Y).Set("w", r.Width).Set("h", r.Height)
                .Set("image", image).Set("threshold", minSimilarity);
        }

        static Block Note(Block b, string note) { b.Note = L.T(note); return b; }

        public static Profile Practice()
        {
            Profile p = Profile.CreateEmpty();
            p.Name = L.T("Example - heal and click");

            // function: heal with a repeated key press when the health bar no longer looks full
            var heal = new Function { Name = L.T("Heal if needed"), Note = L.T("Presses the healing key when the health bar is below 70%."), Params = { "presses" } };
            Block low = Note(Block.Create("if"), "IF NOT: the region is less than 70% similar to the full bar");
            low.Slots[0].Cond = Image(PracticeArena.Hp, PracticeArena.FullHpImage(), 70);
            low.Slots[0].Cond.Negate = true;
            low.Slots[0].Blocks.Add(Note(Block.Create("key").Set("keys", "1").Set("repeat", "times").Set("count", "presses").Set("interval", 250).Set("jitter", 60),
                "Repeated key with random timing"));
            low.Slots[0].Blocks.Add(Block.Create("setvar").Set("name", "heals").Set("op", "add").Set("value", 1));
            low.Slots[0].Blocks.Add(Block.Create("log").Set("text", L.T("Healed - {heals} so far")));
            heal.Blocks.Add(low);
            p.Functions.Add(heal);

            // main flow
            Block missing = Note(Block.Create("if"), "Safety: do nothing when the practice window is not in place");
            missing.Slots[0].Cond = new Condition("pixel") { Negate = true }.Set("x", PracticeArena.OriginX + 1).Set("y", PracticeArena.OriginY + 1).Set("color", "#3B7DF0");
            missing.Slots[0].Blocks.Add(Block.Create("log").Set("text", L.T("Open the practice window first (menu ⋯ at the top).")));
            missing.Slots[0].Blocks.Add(Block.Create("stop"));
            p.Main.Blocks.Add(missing);

            int cx = PracticeArena.OriginX + PracticeArena.Target.X + PracticeArena.Target.Width / 2, cy = PracticeArena.OriginY + PracticeArena.Target.Y + PracticeArena.Target.Height / 2;
            p.Main.Blocks.Add(Note(Block.Create("click").Set("x", cx).Set("y", cy), "Gives the practice window the keyboard focus"));
            p.Main.Blocks.Add(Block.Create("setvar").Set("name", "heals").Set("value", 0));
            p.Main.Blocks.Add(Block.Create("timer").Set("timer", "session"));
            p.Main.Blocks.Add(Block.Create("sleep").Set("ms", 200));

            Block loop = Note(Block.Create("while"), "Ends when you switch to another window, or at the safety limit of 10 minutes");
            loop.Cond = new Condition("window").Set("title", "PixelLogic practice");
            loop.Set("timeoutSec", 600);
            p.Main.Blocks.Add(loop);

            Block captcha = Block.Create("if");
            captcha.Slots[0].Cond = Image(PracticeArena.Captcha, PracticeArena.CaptchaImage(), 90);
            captcha.Slots[0].Blocks.Add(Note(Block.Create("alert").Set("sound", "alarm").Set("message", L.T("CAPTCHA - solve it, then press Resume")).Set("pause", true), "Calls you and waits"));
            var otherwise = new Slot("else");
            otherwise.Blocks.Add(Block.Create("call").Set("function", heal.Name).Set("arg:presses", 3));
            Block every = Note(Block.Create("every").Set("seconds", 2), "Timer: at most once every 2 seconds");
            every.Slots[0].Blocks.Add(Note(Block.Create("click").Set("x", cx).Set("y", cy).Set("repeat", "times").Set("count", 5).Set("unit", "cps").Set("interval", 8)
                .Set("jitter", 25).Set("scatter", "rect").Set("dx", 60).Set("dy", 30), "5 clicks, 8 per second ± 25 ms, scattered around the target"));
            otherwise.Blocks.Add(every);
            captcha.Slots.Add(otherwise);
            loop.Slots[0].Blocks.Add(captcha);

            Block done = Block.Create("if");
            done.Slots[0].Cond = new Condition("elapsed").Set("timer", "session").Set("seconds", 120);
            done.Slots[0].Blocks.Add(Block.Create("alert").Set("message", L.T("Example finished after 2 minutes")));
            done.Slots[0].Blocks.Add(Block.Create("break"));
            loop.Slots[0].Blocks.Add(done);
            return p;
        }
    }
}
