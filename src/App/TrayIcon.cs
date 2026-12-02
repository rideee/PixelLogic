using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using System.Windows.Threading;
using PixelLogic.Core;
using PixelLogic.UI;
using PixelLogic.Windows;

namespace PixelLogic
{
    /// <summary>Notification-area icon with a colored state dot, a tooltip with the active step, and the run controls.</summary>
    public class TrayIcon : IDisposable
    {
        readonly App app;
        readonly NotifyIcon icon;
        readonly Dictionary<RunState, Icon> icons = new Dictionary<RunState, Icon>();
        readonly ToolStripMenuItem start, pause, stop;
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };

        public TrayIcon(App app)
        {
            this.app = app;
            var menu = new ContextMenuStrip { ShowImageMargin = false };
            start = Add(menu, L.T("Start / Resume"), () => app.Start(null));
            pause = Add(menu, L.T("Pause"), app.Engine.Pause);
            stop = Add(menu, L.T("Emergency Stop"), app.Engine.Stop);
            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem open = Add(menu, L.T("Open window"), app.ShowWindow);
            open.Font = new Font(open.Font, FontStyle.Bold);
            Add(menu, L.T("Exit"), app.Quit);
            menu.Opening += delegate { Update(); };
            icon = new NotifyIcon { ContextMenuStrip = menu };
            icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) app.ShowWindow(); };
            icon.BalloonTipClicked += delegate { app.ShowWindow(); };
            timer.Tick += delegate { UpdateText(); };
            Update();
            icon.Visible = true;
        }

        static ToolStripMenuItem Add(ContextMenuStrip menu, string text, Action a)
        {
            var i = new ToolStripMenuItem(text);
            i.Click += delegate { a(); };
            menu.Items.Add(i);
            return i;
        }

        public void Update()
        {
            RunState s = app.Engine.State;
            if (!icons.ContainsKey(s)) icons[s] = Draw(ColorTranslator.FromHtml(App.StateColor(s)));
            icon.Icon = icons[s];
            start.Enabled = s != RunState.Running;
            pause.Enabled = s == RunState.Running;
            stop.Enabled = app.Engine.IsActive;
            start.ShortcutKeyDisplayString = app.Settings.HotkeyStart;
            pause.ShortcutKeyDisplayString = app.Settings.HotkeyPause;
            stop.ShortcutKeyDisplayString = app.Settings.HotkeyStop;
            timer.IsEnabled = s == RunState.Running;
            UpdateText();
        }

        void UpdateText()
        {
            string text = "PixelLogic - " + App.StateName(app.Engine.State);
            string step = app.Engine.CurrentText;
            if (app.Engine.IsActive && step != "") text += "\n" + step;
            if (text.Length > 63) text = text.Substring(0, 62) + "…";       // limit of NotifyIcon
            if (icon.Text != text) icon.Text = text;
        }

        public void Notify(string text) { icon.ShowBalloonTip(5000, "PixelLogic", text, ToolTipIcon.Warning); }

        static Icon Draw(Color dot)
        {
            int size = SystemInformation.SmallIconSize.Width;
            using (Stream s = Ui.Resource("app.ico"))
            using (var source = new Icon(s, size, size))
            using (var b = new Bitmap(size, size))
            {
                using (Graphics g = Graphics.FromImage(b))
                using (var brush = new SolidBrush(dot))
                using (var edge = new SolidBrush(Color.FromArgb(16, 20, 27)))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.DrawIcon(source, new Rectangle(0, 0, size, size));
                    float d = size * 0.5f;
                    g.FillEllipse(edge, size - d - 0.5f, size - d - 0.5f, d + 0.5f, d + 0.5f);
                    g.FillEllipse(brush, size - d + 0.5f, size - d + 0.5f, d - 1.5f, d - 1.5f);
                }
                return Icon.FromHandle(b.GetHicon());      // at most four icons, kept for the life of the program
            }
        }

        public void Dispose()
        {
            timer.Stop();
            icon.Visible = false;
            icon.Dispose();
        }
    }
}
