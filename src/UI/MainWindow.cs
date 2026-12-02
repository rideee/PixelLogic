using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using PixelLogic.Core;

namespace PixelLogic.UI
{
    public class LogRow
    {
        public string Time { get; set; }
        public string Text { get; set; }
        public Brush Brush { get; set; }
        public LogLevel Level;
    }

    /// <summary>Main window: toolbar on top, functions and block palette on the left, flow in the center, inspector on the right, log below.</summary>
    public class MainWindow : Window
    {
        const int MaxLog = 1000;

        readonly App app;
        readonly Editor editor;
        readonly FlowView flow;
        readonly Inspector inspector;
        readonly StackPanel functionList = new StackPanel();
        readonly StackPanel palette = new StackPanel { Margin = new Thickness(10, 0, 10, 14) };
        readonly TextBox search = new TextBox();
        readonly TextBlock stateText = Ui.Text("", 13, "Text", true), stepText = Ui.Text("", 12, "Muted"), titleText = Ui.Text("", 14, "Text", true), flowTitle = Ui.Text("", 15, "Text", true);
        readonly System.Windows.Shapes.Ellipse stateDot = new System.Windows.Shapes.Ellipse { Width = 10, Height = 10, Margin = new Thickness(0, 1, 8, 0) };
        Button start, pause, stop, undo, redo;
        readonly ListBox log = new ListBox();
        readonly TextBlock variables = Ui.Text("", 13);
        readonly ObservableCollection<LogRow> rows = new ObservableCollection<LogRow>();
        readonly ConcurrentQueue<LogEntry> incoming = new ConcurrentQueue<LogEntry>();
        readonly DispatcherTimer tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        readonly RowDefinition logRow = new RowDefinition();
        ToggleButton logTab, varTab, warningsOnly, showSteps;
        FrameworkElement logPanel;
        UIElement logBody, varBody;

        public MainWindow(App app)
        {
            this.app = app;
            editor = app.Editor;
            Width = app.Settings.WindowWidth;
            Height = app.Settings.WindowHeight;
            MinWidth = 960;
            MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            AllowDrop = true;
            Ui.StyleWindow(this);

            flow = new FlowView(editor);
            inspector = new Inspector(editor);
            flow.TestRequested += b => app.Start(new List<Block> { b });
            inspector.TestRequested += b => app.Start(new List<Block> { b });

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { MinHeight = 220 });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(logRow);
            root.Children.Add(Toolbar());

            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(262), MinWidth = 200, MaxWidth = 420 });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            body.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 300 });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(366), MinWidth = 320, MaxWidth = 620 });
            body.Children.Add(LeftPanel());
            body.Children.Add(Ui.At(Splitter(true), 1));
            body.Children.Add(Ui.At(CenterPanel(), 2));
            body.Children.Add(Ui.At(Splitter(true), 3));
            body.Children.Add(Ui.At(inspector, 4));
            root.Children.Add(Ui.At(body, 0, 1));
            root.Children.Add(Ui.At(Splitter(false), 0, 2));
            logPanel = LogPanel();
            root.Children.Add(Ui.At(logPanel, 0, 3));
            Content = root;
            ShowLog(app.Settings.ShowLog);

            editor.Changed += Refresh;
            editor.ValuesChanged += RefreshTitle;
            PreviewKeyDown += OnKey;
            DragOver += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects = DragDropEffects.Copy; e.Handled = true; } };
            Drop += (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && ConfirmDiscard()) OpenFile(files[0]);
            };
            SizeChanged += delegate
            {
                if (WindowState != WindowState.Normal) return;
                app.Settings.WindowWidth = ActualWidth;
                app.Settings.WindowHeight = ActualHeight;
            };
            IsVisibleChanged += delegate { UpdateTick(); };
            tick.Tick += delegate { OnTick(); };
            BuildPalette();
            editor.Select(editor.Function, editor.Block, editor.Slot);
            ShowState(app.Engine.State);
        }

        static GridSplitter Splitter(bool vertical)
        {
            return vertical
                ? new GridSplitter { Width = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Stretch, Background = Ui.Brush("Line"), BorderBrush = Ui.Brush("Panel"), BorderThickness = new Thickness(1.5, 0, 1.5, 0), Focusable = false }
                : new GridSplitter { Height = 4, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center, Background = Ui.Brush("Line"), BorderBrush = Ui.Brush("Panel"), BorderThickness = new Thickness(0, 1.5, 0, 1.5), Focusable = false, ResizeBehavior = GridResizeBehavior.PreviousAndNext };
        }

        // ------------------------------------------------------------ toolbar

        UIElement Toolbar()
        {
            Grid g = Ui.Columns("auto", "*", "auto");
            g.Margin = new Thickness(12, 9, 12, 9);

            var file = new StackPanel { Orientation = Orientation.Horizontal };
            file.Children.Add(Ui.Button(Ui.IconNew, null, NewProfile, L.T("New profile (Ctrl+N)"), "Ghost"));
            Button open = null;
            open = Ui.Button(Ui.IconOpen, null, () => Open(), L.T("Open profile (Ctrl+O)"), "Ghost");
            file.Children.Add(open);
            file.Children.Add(Ui.Button(Ui.IconSave, null, () => Save(false), L.T("Save profile (Ctrl+S)"), "Ghost"));
            file.Children.Add(undo = Ui.Button(Ui.IconUndo, null, editor.Undo, L.T("Undo (Ctrl+Z)"), "Ghost"));
            file.Children.Add(redo = Ui.Button(Ui.IconRedo, null, editor.Redo, L.T("Redo (Ctrl+Y)"), "Ghost"));
            Button more = null;
            more = Ui.Button(Ui.IconMore, null, () =>
            {
                var m = new ContextMenu();
                m.Items.Add(Ui.Menu(Ui.IconSave, L.T("Save profile as…"), () => Save(true), "Ctrl+Shift+S"));
                m.Items.Add(new Separator());
                m.Items.Add(Ui.Menu(Ui.IconHelp, L.T("Load the example and practice window"), LoadExample));
                m.Items.Add(Ui.Menu(Ui.IconTarget, L.T("Practice window"), () => PracticeArena.Open()));
                Ui.OpenMenu(more, m);
            }, L.T("More actions"), "Ghost");
            file.Children.Add(more);
            titleText.Margin = new Thickness(12, 0, 0, 0);
            titleText.MaxWidth = 260;
            titleText.TextWrapping = TextWrapping.NoWrap;
            titleText.TextTrimming = TextTrimming.CharacterEllipsis;
            file.Children.Add(titleText);
            g.Children.Add(file);

            var status = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 16, 0) };
            var pill = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            pill.Children.Add(stateDot);
            pill.Children.Add(stateText);
            status.Children.Add(pill);
            stepText.HorizontalAlignment = HorizontalAlignment.Center;
            stepText.TextWrapping = TextWrapping.NoWrap;
            stepText.Visibility = Visibility.Collapsed;
            stepText.TextTrimming = TextTrimming.CharacterEllipsis;
            status.Children.Add(stepText);
            g.Children.Add(Ui.At(status, 1));

            var run = new StackPanel { Orientation = Orientation.Horizontal };
            run.Children.Add(start = Ui.Button(Ui.IconPlay, L.T("Start"), () => app.Start(null), null, "Primary"));
            run.Children.Add(Ui.Margin(pause = Ui.Button(Ui.IconPause, L.T("Pause"), app.Engine.Pause), 8, 0, 0, 0));
            run.Children.Add(Ui.Margin(stop = Ui.Button(Ui.IconStop, L.T("Stop"), app.Engine.Stop), 8, 0, 8, 0));
            run.Children.Add(Ui.Button(Ui.IconSettings, null, OpenSettings, L.T("Settings"), "Ghost"));
            g.Children.Add(Ui.At(run, 2));
            return new Border { Child = g, BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(0, 0, 0, 1) };
        }

        public void ShowHotkeys()
        {
            AppSettings s = app.Settings;
            start.ToolTip = L.T("Start / Resume") + Suffix(s.HotkeyStart);
            pause.ToolTip = L.T("Pause") + Suffix(s.HotkeyPause);
            stop.ToolTip = L.T("Emergency Stop") + Suffix(s.HotkeyStop);
        }

        static string Suffix(string hotkey) { return hotkey == "" ? "" : " (" + hotkey + ")"; }

        public void ShowState(RunState s)
        {
            stateText.Text = App.StateName(s);
            stateDot.Fill = Ui.Rgb(App.StateColor(s));
            start.IsEnabled = s != RunState.Running;
            start.Content = Ui.IconText(Ui.IconPlay, s == RunState.Paused ? L.T("Resume") : L.T("Start"));
            pause.IsEnabled = s == RunState.Running;
            stop.IsEnabled = s == RunState.Running || s == RunState.Paused;
            if (s == RunState.Running) inspector.StopPreview();
            UpdateTick();
            OnTick();
        }

        /// <summary>The refresh timer runs only while there is something to show.</summary>
        void UpdateTick() { tick.IsEnabled = IsVisible && app.Engine.IsActive; }

        void OnTick()
        {
            DrainLog();
            if (!IsVisible) return;
            flow.Highlight(app.Engine.CurrentBlock);
            stepText.Text = app.Engine.CurrentText;
            stepText.Visibility = stepText.Text == "" ? Visibility.Collapsed : Visibility.Visible;
            if (varTab.IsChecked == true) ShowVariables();
        }

        // ------------------------------------------------------------ left panel

        UIElement LeftPanel()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());

            Grid head = Ui.Columns("*", "auto", "auto");
            head.Margin = new Thickness(16, 12, 8, 4);
            head.Children.Add(Ui.Text(L.T("Workflow"), 12.5, "Muted", true));
            head.Children.Add(Ui.At(Ui.Button(Ui.IconImport, null, ImportFunctions, L.T("Import functions from a file"), "Ghost"), 1));
            head.Children.Add(Ui.At(Ui.Button(Ui.IconAdd, null, NewFunction, L.T("New function"), "Ghost"), 2));
            g.Children.Add(head);
            functionList.Margin = new Thickness(10, 0, 10, 10);
            g.Children.Add(Ui.At(new ScrollViewer { Content = functionList, MaxHeight = 230, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }, 0, 1));

            var find = new StackPanel { Margin = new Thickness(10, 8, 10, 8) };
            find.Children.Add(Ui.Margin(Ui.Text(L.T("Blocks"), 12.5, "Muted", true), 6, 4, 0, 7));
            search.Tag = L.T("Search blocks…");
            search.TextChanged += delegate { BuildPalette(); };
            find.Children.Add(search);
            g.Children.Add(Ui.At(new Border { Child = find, BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(0, 1, 0, 0) }, 0, 2));
            g.Children.Add(Ui.At(new ScrollViewer { Content = palette, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }, 0, 3));
            return g;
        }

        void BuildFunctions()
        {
            functionList.Children.Clear();
            foreach (Function f in editor.Profile.Functions)
            {
                Function item = f;
                bool main = f == editor.Profile.Main, selected = f == editor.Function;
                Grid g = Ui.Columns("auto", "*", "auto");
                g.Children.Add(Ui.Margin(Ui.Icon(main ? Ui.IconHome : Ui.IconFunction, 14, Ui.Brush(selected ? "Text" : "Muted")), 2, 0, 10, 0));
                TextBlock name = Ui.Text(main ? L.T("Main") : f.Name + (f.Params.Count == 0 ? "" : " (" + string.Join(", ", f.Params) + ")"), 13.5);
                name.TextWrapping = TextWrapping.NoWrap;
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                g.Children.Add(Ui.At(name, 1));
                var b = new Button
                {
                    Style = (Style)Ui.Theme["Ghost"], Content = g, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(8, 7, 6, 7), Margin = new Thickness(0, 1, 0, 1),
                    Background = selected ? Ui.Rgb("#24406F") : Brushes.Transparent, ToolTip = f.Note == "" ? null : f.Note
                };
                System.Windows.Automation.AutomationProperties.SetName(b, name.Text);
                b.Click += delegate { editor.Select(item, null, null); };
                b.MouseRightButtonUp += delegate { Ui.OpenMenu(b, FunctionMenu(item), false); };
                functionList.Children.Add(b);
            }
        }

        ContextMenu FunctionMenu(Function f)
        {
            bool main = f == editor.Profile.Main;
            var m = new ContextMenu();
            m.Items.Add(Ui.Menu(Ui.IconPlay, L.T("Run only this"), () => app.Start(f.Blocks)));
            if (!main) m.Items.Add(Ui.Menu(Ui.IconRename, L.T("Rename and edit details"), () => editor.Select(f, null, null)));
            m.Items.Add(Ui.Menu(Ui.IconCopy, main ? L.T("Duplicate as a function") : L.T("Duplicate"), () => editor.DuplicateFunction(f)));
            m.Items.Add(Ui.Menu(Ui.IconExport, L.T("Export to a file…"), () => ExportFunction(f)));
            if (main) return m;
            m.Items.Add(new Separator());
            m.Items.Add(Ui.Menu(Ui.IconDelete, L.T("Delete"), () => DeleteFunction(f)));
            return m;
        }

        void NewFunction() { editor.AddFunction(new Function { Name = editor.Profile.UniqueFunctionName(L.T("New function")) }); }

        void DeleteFunction(Function f)
        {
            int calls = editor.Profile.AllBlocks().Count(b => b.Type == "call" && editor.Profile.Find(b.Get("function")) == f);
            if (calls > 0 && Ui.Ask(this, "PixelLogic", L.F("\"{0}\" is called in {1} place(s). These calls will stop working. Delete it anyway?", f.Name, calls), L.T("Delete"), L.T("Cancel")) != 0) return;
            editor.DeleteFunction(f);
        }

        void BuildPalette()
        {
            palette.Children.Clear();
            string q = search.Text.Trim();
            foreach (var group in Specs.Blocks.GroupBy(s => s.Category))
            {
                List<Spec> found = group.Where(s => q == "" || L.T(s.Name).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0 ||
                    L.T(s.Help).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
                if (found.Count == 0) continue;
                palette.Children.Add(Ui.Margin(Ui.Text(L.T(group.Key), 11.5, "Muted"), 6, 9, 0, 3));
                foreach (Spec s in found) palette.Children.Add(PaletteItem(s));
            }
        }

        UIElement PaletteItem(Spec s)
        {
            Grid g = Ui.Columns("auto", "*");
            g.Children.Add(Ui.Margin(Ui.Icon(Ui.BlockIcon(s), 14, Ui.CategoryBrush(s.Category)), 2, 0, 10, 0));
            g.Children.Add(Ui.At(Ui.Text(L.T(s.Name)), 1));
            var b = new Button { Style = (Style)Ui.Theme["Ghost"], Content = g, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(6, 5, 6, 5), ToolTip = L.T(s.Help) };
            System.Windows.Automation.AutomationProperties.SetName(b, L.T(s.Name));
            b.Click += delegate { editor.Add(s.Type); flow.Focus(); };
            var down = new Point();
            b.PreviewMouseLeftButtonDown += (x, e) => down = e.GetPosition(b);
            b.PreviewMouseMove += (x, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed) return;
                Vector d = e.GetPosition(b) - down;
                if (Math.Abs(d.X) > 6 || Math.Abs(d.Y) > 6) flow.StartPaletteDrag(b, s.Type);
            };
            return b;
        }

        // ------------------------------------------------------------ center

        UIElement CenterPanel()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            Grid head = Ui.Columns("*", "auto");
            head.Margin = new Thickness(22, 11, 14, 8);
            head.Children.Add(flowTitle);
            Button run = Ui.Button(Ui.IconPlay, L.T("Run only this"), () => app.Start(editor.Function.Blocks), L.T("Runs the blocks shown here once"), "Ghost");
            run.Foreground = Ui.Brush("Muted");
            head.Children.Add(Ui.At(run, 1));
            g.Children.Add(new Border { Child = head, Background = Ui.Brush("Bg") });
            g.Children.Add(Ui.At(flow, 0, 1));
            return g;
        }

        void Refresh()
        {
            BuildFunctions();
            RefreshTitle();
            undo.IsEnabled = editor.CanUndo;
            redo.IsEnabled = editor.CanRedo;
        }

        void RefreshTitle()
        {
            titleText.Text = editor.Title + (editor.Dirty ? " •" : "");
            titleText.ToolTip = editor.FilePath;
            Title = editor.Title + (editor.Dirty ? " •" : "") + " - PixelLogic";
            bool main = editor.Function == editor.Profile.Main;
            flowTitle.Text = main ? L.T("Main") + (editor.Profile.RepeatMain ? "  ·  " + L.T("repeats until stopped") : "") : editor.Function.Name;
            undo.IsEnabled = editor.CanUndo;
            redo.IsEnabled = editor.CanRedo;
        }

        // ------------------------------------------------------------ log

        FrameworkElement LogPanel()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            Grid head = Ui.Columns("auto", "auto", "*", "auto", "auto", "auto", "auto", "auto");
            head.Margin = new Thickness(10, 5, 10, 5);
            logTab = Tab(L.T("Activity log"), true);
            varTab = Tab(L.T("Variables"), false);
            showSteps = Tab(L.T("Show every step"), app.Settings.LogSteps);
            warningsOnly = Tab(L.T("Only warnings and errors"), false);
            logTab.Click += delegate { ShowTab(true); };
            varTab.Click += delegate { ShowTab(false); };
            showSteps.Click += delegate { app.SetLogSteps(showSteps.IsChecked == true); };
            warningsOnly.Click += delegate { FilterLog(); };
            head.Children.Add(logTab);
            head.Children.Add(Ui.At(varTab, 1));
            head.Children.Add(Ui.At(showSteps, 3));
            head.Children.Add(Ui.At(warningsOnly, 4));
            head.Children.Add(Ui.At(Ui.Button(Ui.IconCopy, null, CopyLog, L.T("Copy the log"), "Ghost"), 5));
            head.Children.Add(Ui.At(Ui.Button(Ui.IconDelete, null, () => rows.Clear(), L.T("Clear the log"), "Ghost"), 6));
            head.Children.Add(Ui.At(Ui.Button(Ui.IconDown, null, () => ShowLog(logBody.Visibility != Visibility.Visible && varBody.Visibility != Visibility.Visible), L.T("Show / hide"), "Ghost"), 7));
            g.Children.Add(head);

            log.ItemsSource = rows;
            log.ItemTemplate = (DataTemplate)Ui.Theme["LogRow"];
            log.Background = Brushes.Transparent;
            log.BorderThickness = new Thickness(0);
            log.SelectionMode = SelectionMode.Extended;
            VirtualizingPanel.SetVirtualizationMode(log, VirtualizationMode.Recycling);
            logBody = log;
            g.Children.Add(Ui.At(log, 0, 1));
            varBody = new ScrollViewer { Content = Ui.Margin(variables, 14, 4, 14, 10), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            g.Children.Add(Ui.At((ScrollViewer)varBody, 0, 1));
            return g;
        }

        static ToggleButton Tab(string text, bool on)
        {
            return new ToggleButton { Content = text, IsChecked = on, Style = (Style)Ui.Theme["Ghost"], Padding = new Thickness(9, 4, 9, 4), Margin = new Thickness(0, 0, 4, 0), FontSize = 12.5 };
        }

        void ShowTab(bool showLog)
        {
            logTab.IsChecked = showLog;
            varTab.IsChecked = !showLog;
            ShowLog(true);
            ShowVariables();
        }

        void ShowLog(bool open)
        {
            bool vars = varTab.IsChecked == true;
            logBody.Visibility = open && !vars ? Visibility.Visible : Visibility.Collapsed;
            varBody.Visibility = open && vars ? Visibility.Visible : Visibility.Collapsed;
            logRow.Height = open ? new GridLength(150) : GridLength.Auto;
            logRow.MinHeight = open ? 80 : 0;
            app.Settings.ShowLog = open;
        }

        void ShowVariables()
        {
            Dictionary<string, double> v = app.Engine.SnapshotVariables();
            variables.Text = v.Count == 0 ? L.T("No variables have been set yet.")
                : string.Join("\n", v.OrderBy(x => x.Key).Select(x => x.Key + " = " + x.Value.ToString("0.###", CultureInfo.InvariantCulture)));
        }

        public void AddLog(LogEntry e)
        {
            incoming.Enqueue(e);
            LogEntry dropped;
            while (incoming.Count > MaxLog) incoming.TryDequeue(out dropped);       // the window may be hidden for hours
            if (!app.Engine.IsActive) Dispatcher.BeginInvoke((Action)DrainLog);
        }

        void DrainLog()
        {
            LogEntry e;
            bool any = false;
            while (incoming.TryDequeue(out e))
            {
                any = true;
                rows.Add(new LogRow
                {
                    Time = e.Time.ToString("HH:mm:ss.fff"), Text = e.Text, Level = e.Level,
                    Brush = Ui.Brush(e.Level == LogLevel.Error ? "Bad" : e.Level == LogLevel.Warning ? "Warn" : e.Level == LogLevel.Step ? "Muted" : "Text")
                });
            }
            if (!any) return;
            while (rows.Count > MaxLog) rows.RemoveAt(0);
            if (log.IsVisible && log.SelectedItems.Count == 0 && log.Items.Count > 0) log.ScrollIntoView(log.Items[log.Items.Count - 1]);
        }

        void FilterLog()
        {
            bool only = warningsOnly.IsChecked == true;
            log.Items.Filter = only ? (Predicate<object>)(r => ((LogRow)r).Level >= LogLevel.Warning) : null;
        }

        void CopyLog()
        {
            var sb = new StringBuilder();
            foreach (LogRow r in log.Items) sb.AppendLine(r.Time + "  " + r.Text);
            try { Clipboard.SetText(sb.ToString()); }
            catch (System.Runtime.InteropServices.COMException) { Ui.Error(this, L.T("Another program is using the clipboard. Try again.")); }
        }

        // ------------------------------------------------------------ files

        /// <summary>Asks about unsaved changes. False = the user cancelled.</summary>
        public bool ConfirmDiscard()
        {
            if (!editor.Dirty) return true;
            if (!IsVisible) app.ShowWindow();
            int answer = Ui.Ask(this, "PixelLogic", L.F("Save the changes in \"{0}\"?", editor.Title), L.T("Save"), L.T("Don't save"), L.T("Cancel"));
            return answer == 1 || answer == 0 && Save(false);
        }

        void NewProfile()
        {
            if (!ConfirmDiscard()) return;
            editor.Load(Profile.CreateEmpty(), null);
            app.Settings.LastProfile = "";
        }

        static string ProfileFilter { get { return L.T("PixelLogic profile") + " (*.json)|*.json"; } }

        void Open()
        {
            if (!ConfirmDiscard()) return;
            var d = new OpenFileDialog { Filter = ProfileFilter };
            if (d.ShowDialog(this) == true) OpenFile(d.FileName);
        }

        public bool OpenFile(string path)
        {
            try
            {
                editor.Load(Profile.FromJson(File.ReadAllText(path)), path);
                app.Settings.LastProfile = path;
                return true;
            }
            catch (Exception ex)
            {
                Ui.Error(this, L.F("Cannot open {0}.", Path.GetFileName(path)) + "\n\n" + ex.Message);
                return false;
            }
        }

        bool Save(bool saveAs)
        {
            string path = editor.FilePath;
            if (path == null || saveAs)
            {
                var d = new SaveFileDialog { Filter = ProfileFilter, FileName = editor.Title, DefaultExt = ".json" };
                if (d.ShowDialog(this) != true) return false;
                path = d.FileName;
            }
            return Try(() =>
            {
                editor.Save(path);
                app.Settings.LastProfile = path;
            });
        }

        bool Try(Action a)
        {
            try { a(); return true; }
            catch (Exception ex) { Ui.Error(this, ex.Message); return false; }
        }

        static string FunctionFilter { get { return L.T("PixelLogic functions") + " (*.json)|*.json"; } }

        void ExportFunction(Function f)
        {
            string name = string.Concat(f.Name.Split(Path.GetInvalidFileNameChars()));
            var d = new SaveFileDialog { Filter = FunctionFilter, FileName = name, DefaultExt = ".json" };
            if (d.ShowDialog(this) == true) Try(() => Profile.WriteFile(d.FileName, editor.Profile.ExportFunction(f)));
        }

        void ImportFunctions()
        {
            var d = new OpenFileDialog { Filter = FunctionFilter };
            if (d.ShowDialog(this) != true) return;
            Try(() =>
            {
                string text = File.ReadAllText(d.FileName);
                int count = editor.Profile.Clone().ImportFunctions(text).Count;      // a damaged file fails here, before anything changes
                if (count == 0) throw new FormatException(L.T("This file does not contain PixelLogic functions."));
                editor.Edit(null, () => editor.Profile.ImportFunctions(text));
                editor.Select(editor.Profile.Functions.Last(), null, null);
            });
        }

        void LoadExample()
        {
            if (!ConfirmDiscard()) return;
            editor.Load(Examples.Practice(), null);
            PracticeArena.Open();
        }

        void OpenSettings()
        {
            if (app.Engine.IsActive) { Ui.Error(this, L.T("Stop the run first.")); return; }
            inspector.StopPreview();
            app.SuspendHotkeys(true);
            new SettingsWindow(app) { Owner = this }.ShowDialog();
            app.SuspendHotkeys(false);
            ShowHotkeys();
        }

        // ------------------------------------------------------------ window

        void OnKey(object sender, KeyEventArgs e)
        {
            ModifierKeys m = Keyboard.Modifiers;
            bool typing = Keyboard.FocusedElement is TextBox;
            Action a = null;
            if (m == ModifierKeys.Control && e.Key == Key.N) a = NewProfile;
            else if (m == ModifierKeys.Control && e.Key == Key.O) a = Open;
            else if (m == ModifierKeys.Control && e.Key == Key.S) a = () => Save(false);
            else if (m == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.S) a = () => Save(true);
            else if (m == ModifierKeys.Control && e.Key == Key.Z && !typing) a = editor.Undo;
            else if (m == ModifierKeys.Control && e.Key == Key.Y && !typing) a = editor.Redo;
            // a key recorder must receive the keys itself
            var recorder = Keyboard.FocusedElement as ToggleButton;
            if (a == null || recorder != null && recorder.IsChecked == true) return;
            e.Handled = true;
            a();
        }

        protected override void OnStateChanged(EventArgs e)
        {
            base.OnStateChanged(e);
            if (WindowState == WindowState.Minimized)
            {
                inspector.StopPreview();
                if (app.Settings.MinimizeToTray) Hide();
                app.TrimMemory();
            }
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e);
            if (app.Exiting) return;
            e.Cancel = true;
            inspector.StopPreview();
            if (app.Settings.CloseToTray) { Hide(); app.TrimMemory(); }
            else Dispatcher.BeginInvoke((Action)app.Quit);
        }
    }
}
