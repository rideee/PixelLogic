using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using PixelLogic.Core;
using PixelLogic.Windows;

namespace PixelLogic.UI
{
    /// <summary>Settings take effect when Save is pressed. Hotkeys are tested at once, so conflicts show while choosing.</summary>
    public class SettingsWindow : Window
    {
        readonly App app;
        readonly AppSettings s;
        readonly StackPanel root = new StackPanel { Margin = new Thickness(24, 8, 24, 20) };
        readonly List<Action> apply = new List<Action>();
        readonly List<Func<string>> checks = new List<Func<string>>();
        readonly TextBox[] hotkeys = new TextBox[3];
        readonly TextBlock[] hotkeyErrors = new TextBlock[3];
        Panel group;

        public SettingsWindow(App app)
        {
            this.app = app;
            s = app.Settings;
            Title = L.T("Settings");
            Width = 600;
            Height = Math.Min(820, SystemParameters.WorkArea.Height - 40);
            ResizeMode = ResizeMode.CanResize;
            MinWidth = 480;
            MinHeight = 400;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Ui.StyleWindow(this);

            Group(L.T("Windows"));
            CheckBox startup = Check(L.T("Run at Windows startup"), StartupEntry.Enabled, v => { if (v != StartupEntry.Enabled) StartupEntry.Enabled = v; }, L.T("For your Windows account only. Switching it off removes the entry."));
            Check(L.T("Start minimized to tray"), s.StartMinimized, v => s.StartMinimized = v, null);
            Check(L.T("Minimize to the system tray"), s.MinimizeToTray, v => s.MinimizeToTray = v, null);
            Check(L.T("The close button hides PixelLogic in the tray"), s.CloseToTray, v => s.CloseToTray = v, null);
            Check(L.T("Minimize the window when a run starts"), s.MinimizeOnStart, v => s.MinimizeOnStart = v, null);
            string language = s.Language;
            Choice(L.T("Language"), new[] { "en", "English", "pl", "Polski" }, s.Language, v => s.Language = v);

            Group(L.T("Global hotkeys"));
            group.Children.Add(Ui.Text(L.T("They work even when PixelLogic is hidden. Clear a field to switch that hotkey off."), 12, "Muted"));
            Hotkey(0, L.T("Start / Resume"), s.HotkeyStart);
            Hotkey(1, L.T("Pause"), s.HotkeyPause);
            Hotkey(2, L.T("Emergency Stop"), s.HotkeyStop);
            apply.Add(() => { s.HotkeyStart = hotkeys[0].Text; s.HotkeyPause = hotkeys[1].Text; s.HotkeyStop = hotkeys[2].Text; });
            CheckHotkeys();

            Group(L.T("Timing and accuracy"));
            Number(L.T("Screen scan interval (ms)"), s.ScanInterval, 20, 60000, v => s.ScanInterval = v, L.T("How often the same screen region may be checked. 100-250 ms keeps the processor almost idle."));
            Number(L.T("Default timing variance (± ms)"), s.TimeJitter, 0, 60000, v => s.TimeJitter = v, L.T("Filled into new blocks."));
            Number(L.T("Default position variance (± px)"), s.PositionJitter, 0, 1000, v => s.PositionJitter = v, L.T("Filled into new mouse blocks."));
            Number(L.T("Delay before selecting a screen region (ms)"), s.PickDelay, 100, 30000, v => s.PickDelay = v, L.T("Set e.g. 3000 to have time to switch to a game."));

            Group(L.T("Loop safety limits"));
            group.Children.Add(Ui.Text(L.T("Used by While, Do-While and \"repeat while\" unless a block has its own limits. 0 = unlimited."), 12, "Muted"));
            Number(L.T("Max repeats"), s.MaxIterations, 0, int.MaxValue, v => s.MaxIterations = v, null);
            Number(L.T("Max time (s)"), s.LoopTimeout, 0, int.MaxValue, v => s.LoopTimeout = v, null);

            Group(L.T("Alert sound"));
            string sound = s.AlertSound;
            var file = new TextBox { Text = s.AlertFile, Tag = L.T("Sound file (.wav / .mp3)") };
            Grid fileRow = Ui.Columns("*", "8", "auto");
            fileRow.Children.Add(file);
            fileRow.Children.Add(Ui.At(Ui.Button(Ui.IconFolder, null, () => { string f = Inspector.BrowseSound(); if (f != null) file.Text = f; }, L.T("Choose a file")), 2));
            ComboBox sounds = Choice(L.T("Sound"), new[] { "chime", L.T("Chime"), "alarm", L.T("Alarm"), "ping", L.T("Ping"), "file", L.T("Sound file…") }, sound, v => s.AlertSound = v);
            Action showFile = () => fileRow.Visibility = sounds.SelectedIndex == 3 ? Visibility.Visible : Visibility.Collapsed;
            sounds.SelectionChanged += delegate { showFile(); };
            showFile();
            group.Children.Add(Ui.Margin(fileRow, 0, 8, 0, 0));
            apply.Add(() => s.AlertFile = file.Text);
            TextBox volume = Number(L.T("Volume (%)"), s.AlertVolume, 0, 100, v => s.AlertVolume = v, null);
            Button play = Ui.Button(Ui.IconSound, L.T("Play now"), () =>
            {
                int v;
                if (int.TryParse(volume.Text, out v)) app.Alerts.Play(new[] { "chime", "alarm", "ping", "file" }[sounds.SelectedIndex], file.Text, Math.Max(0, Math.Min(100, v)), 1);
            });
            play.HorizontalAlignment = HorizontalAlignment.Left;
            group.Children.Add(Ui.Margin(play, 0, 10, 0, 0));

            root.Children.Add(Ui.Margin(Ui.Text("PixelLogic " + App.Version + "  ·  github.com/rideee/PixelLogic", 12, "Muted"), 2, 18, 0, 0));

            var page = new Grid();
            page.RowDefinitions.Add(new RowDefinition());
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.Children.Add(new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(24, 12, 24, 12) };
            Button save = Ui.Button(null, L.T("Save"), () => Save(language), null, "Primary");
            save.MinWidth = 90;
            Button cancel = Ui.Button(null, L.T("Cancel"), Close);
            cancel.IsCancel = true;
            buttons.Children.Add(save);
            buttons.Children.Add(Ui.Margin(cancel, 8, 0, 0, 0));
            page.Children.Add(Ui.At(new Border { Child = buttons, BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(0, 1, 0, 0) }, 0, 1));
            Content = page;
        }

        void Save(string oldLanguage)
        {
            string problem = checks.Select(c => c()).FirstOrDefault(p => p != null);
            if (problem != null) { Ui.Error(this, problem); return; }
            try
            {
                foreach (Action a in apply) a();
                s.Save();
            }
            catch (Exception ex) { Ui.Error(this, ex.Message); return; }
            if (s.Language != oldLanguage) Ui.Ask(this, "PixelLogic", L.T("The language changes after PixelLogic is restarted."), "OK");
            Close();
        }

        void Group(string title)
        {
            root.Children.Add(Ui.Margin(Ui.Text(title, 15, "Text", true), 2, 18, 0, 8));
            var p = new StackPanel();
            group = p;
            root.Children.Add(new Border { Child = p, Background = Ui.Brush("Card"), BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 12, 16, 14) });
        }

        CheckBox Check(string label, bool value, Action<bool> set, string help)
        {
            var text = new StackPanel();
            text.Children.Add(Ui.Text(label));
            if (help != null) text.Children.Add(Ui.Text(help, 12, "Muted"));
            var c = new CheckBox { Content = text, IsChecked = value, Margin = new Thickness(0, 4, 0, 5) };
            group.Children.Add(c);
            apply.Add(() => set(c.IsChecked == true));
            return c;
        }

        Grid LabelRow(string label, FrameworkElement control, string help)
        {
            Grid g = Ui.Columns("*", "190");
            g.Margin = new Thickness(0, 8, 0, 0);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            text.Children.Add(Ui.Text(label));
            if (help != null) text.Children.Add(Ui.Text(help, 12, "Muted"));
            g.Children.Add(text);
            control.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(Ui.At(control, 1));
            group.Children.Add(g);
            return g;
        }

        TextBox Number(string label, int value, int min, int max, Action<int> set, string help)
        {
            var t = new TextBox { Text = value.ToString() };
            LabelRow(label, t, help);
            Func<string> check = () =>
            {
                int v;
                return int.TryParse(t.Text, out v) && v >= min && v <= max ? null : L.F("{0}: enter a whole number from {1} to {2}.", label, min, max);
            };
            t.TextChanged += delegate
            {
                t.ToolTip = check();
                t.BorderBrush = Ui.Brush(t.ToolTip == null ? "Line" : "Bad");
            };
            checks.Add(check);
            apply.Add(() => set(int.Parse(t.Text)));
            return t;
        }

        ComboBox Choice(string label, string[] pairs, string value, Action<string> set)
        {
            var c = new ComboBox();
            for (int i = 0; i < pairs.Length; i += 2) c.Items.Add(pairs[i + 1]);
            c.SelectedIndex = Math.Max(0, Array.IndexOf(pairs, value) / 2);
            LabelRow(label, c, null);
            apply.Add(() => set(pairs[c.SelectedIndex * 2]));
            return c;
        }

        // ---- hotkeys

        void Hotkey(int i, string label, string value)
        {
            hotkeys[i] = new TextBox { Text = value, IsReadOnly = true, Tag = L.T("none") };
            hotkeyErrors[i] = Ui.Text("", 12, "Bad");
            Grid g = Ui.Columns("*", "110", "8", "auto", "6", "auto");
            g.Margin = new Thickness(0, 8, 0, 0);
            g.Children.Add(Ui.Text(label));
            g.Children.Add(Ui.At(hotkeys[i], 1));
            g.Children.Add(Ui.At(Ui.KeyRecorder(v => { hotkeys[i].Text = v; CheckHotkeys(); }), 3));
            g.Children.Add(Ui.At(Ui.Button(Ui.IconClose, null, () => { hotkeys[i].Text = ""; CheckHotkeys(); }, L.T("Clear")), 5));
            group.Children.Add(g);
            group.Children.Add(hotkeyErrors[i]);
            checks.Add(() => hotkeyErrors[i].Text == "" ? null : label + ": " + hotkeyErrors[i].Text);
        }

        void CheckHotkeys()
        {
            for (int i = 0; i < 3; i++)
            {
                string key = hotkeys[i].Text;
                string error = key != "" && Enumerable.Range(0, 3).Any(j => j != i && hotkeys[j].Text.Equals(key, StringComparison.OrdinalIgnoreCase))
                    ? L.T("Each hotkey must be different.") : app.Hotkeys.Register(50 + i, key, delegate { });
                hotkeyErrors[i].Text = error ?? "";
                hotkeyErrors[i].Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
                hotkeys[i].BorderBrush = Ui.Brush(error == null ? "Line" : "Bad");
            }
            app.Hotkeys.Clear();      // it was only a test; the real ones return when this window closes
        }
    }
}
