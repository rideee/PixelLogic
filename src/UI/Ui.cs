using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PixelLogic.Core;
using PixelLogic.Windows;

namespace PixelLogic.UI
{
    /// <summary>Small helpers for building the interface in code, plus the icon glyphs (Segoe MDL2 / Fluent Icons, part of Windows).</summary>
    public static class Ui
    {
        public const string IconNew = "", IconOpen = "", IconSave = "", IconUndo = "", IconRedo = "", IconPlay = "",
            IconPause = "", IconStop = "", IconSettings = "", IconAdd = "", IconDelete = "", IconCopy = "",
            IconPaste = "", IconCut = "", IconMore = "", IconEye = "", IconHide = "", IconTarget = "", IconCrop = "",
            IconRefresh = "", IconHome = "", IconFunction = "", IconImport = "", IconExport = "", IconRename = "",
            IconDown = "", IconHelp = "", IconRecord = "", IconUp = "", IconDownArrow = "", IconClose = "", IconLog = "",
            IconFolder = "", IconSound = "";

        public static ResourceDictionary Theme;

        public static Stream Resource(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }

        public static string ResourceText(string name)
        {
            using (var r = new StreamReader(Resource(name), Encoding.UTF8)) return r.ReadToEnd();
        }

        public static void LoadTheme()
        {
            Theme = (ResourceDictionary)XamlReader.Parse(ResourceText("Theme.xaml"));
            Application.Current.Resources.MergedDictionaries.Add(Theme);
        }

        public static Brush Brush(string key) { return (Brush)Theme[key]; }

        public static Brush Rgb(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        public static string CategoryIcon(string category)
        {
            switch (category)
            {
                case Specs.Control: return "";
                case Specs.Time: return "";
                case Specs.Mouse: return "";
                case Specs.Keyboard: return "";
                default: return "";
            }
        }

        public static string BlockIcon(Spec s)
        {
            switch (s.Type)
            {
                case "call": return IconFunction;
                case "break": return IconClose;
                case "continue": return "\uE72A";
                case "return": return "\uE72B";
                case "stop": return IconStop;
                case "while": case "dowhile": case "for": return "";
                case "sleep": case "waituntil": return "";
                case "setvar": return "";
                case "log": return IconLog;
                default: return CategoryIcon(s.Category);
            }
        }

        static readonly Dictionary<string, Brush> categoryBrushes = new Dictionary<string, Brush>
        {
            { Specs.Control, Rgb("#B39DFF") }, { Specs.Time, Rgb("#4CC4F5") }, { Specs.Mouse, Rgb("#3DD9A0") },
            { Specs.Keyboard, Rgb("#F7C04A") }, { Specs.Data, Rgb("#F58BBE") }
        };

        public static Brush CategoryBrush(string category) { return categoryBrushes[category]; }

        // ---- elements

        public static TextBlock Text(string text, double size = 13, string brush = "Text", bool bold = false)
        {
            return new TextBlock
            {
                Text = text, FontSize = size, Foreground = Brush(brush), TextWrapping = TextWrapping.Wrap,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center
            };
        }

        public static TextBlock Icon(string glyph, double size = 15, Brush brush = null)
        {
            var t = new TextBlock { Text = glyph, FontSize = size, FontFamily = (FontFamily)Theme["Icons"], VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            if (brush != null) t.Foreground = brush;
            return t;
        }

        public static object IconText(string glyph, string text)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            if (glyph != null)
            {
                TextBlock i = Icon(glyph, 14);
                i.Margin = new Thickness(0, 1, text == null ? 0 : 8, 0);
                p.Children.Add(i);
            }
            if (text != null) p.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            return p;
        }

        public static Button Button(string glyph, string text, Action click, string tip = null, string style = null)
        {
            var b = new Button { Content = IconText(glyph, text), ToolTip = tip };
            if (style != null) b.Style = (Style)Theme[style];
            System.Windows.Automation.AutomationProperties.SetName(b, text ?? tip ?? "");
            if (click != null) b.Click += delegate { click(); };
            return b;
        }

        public static MenuItem Menu(string glyph, string text, Action click, string gesture = "", bool enabled = true)
        {
            var m = new MenuItem { Header = text, InputGestureText = gesture, IsEnabled = enabled };
            if (glyph != null) m.Icon = Icon(glyph, 14);
            if (click != null) m.Click += delegate { click(); };
            return m;
        }

        public static void OpenMenu(UIElement owner, ContextMenu menu, bool below = true)
        {
            menu.PlacementTarget = owner;
            menu.Placement = below ? PlacementMode.Bottom : PlacementMode.MousePoint;
            menu.IsOpen = true;
        }

        public static T At<T>(T e, int column, int row = 0) where T : UIElement
        {
            Grid.SetColumn(e, column);
            Grid.SetRow(e, row);
            return e;
        }

        /// <summary>Column widths: "auto", "*" or a number of pixels.</summary>
        public static Grid Columns(params string[] widths)
        {
            var g = new Grid();
            foreach (string w in widths)
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = (GridLength)new GridLengthConverter().ConvertFromInvariantString(w) });
            return g;
        }

        public static T Margin<T>(T e, double l, double t, double r, double b) where T : FrameworkElement
        {
            e.Margin = new Thickness(l, t, r, b);
            return e;
        }

        public static BitmapSource ToSource(System.Drawing.Bitmap b)
        {
            return ToSource(WinScreen.FromBitmap(b));
        }

        public static BitmapSource ToSource(PixelBuffer p)
        {
            BitmapSource s = BitmapSource.Create(p.Width, p.Height, 96, 96, PixelFormats.Bgr32, null, p.Data, p.Width * 4);
            s.Freeze();
            return s;
        }

        // ---- windows

        public static void StyleWindow(Window w)
        {
            w.Background = Brush("Panel");
            w.Foreground = Brush("Text");
            w.FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            w.FontSize = 13;
            w.UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(w, TextFormattingMode.Display);
            using (Stream s = Resource("app.ico")) w.Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            w.SourceInitialized += delegate { Native.UseDarkTitleBar(new WindowInteropHelper(w).Handle); };
        }

        /// <summary>Dark message dialog. Returns the index of the pressed button; Esc or closing returns the last one.</summary>
        public static int Ask(Window owner, string title, string text, params string[] buttons)
        {
            int result = buttons.Length - 1;
            var w = new Window
            {
                Title = title, Width = 460, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                WindowStartupLocation = owner != null && owner.IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
            };
            if (owner != null && owner.IsVisible) w.Owner = owner;
            StyleWindow(w);
            var root = new StackPanel { Margin = new Thickness(22) };
            root.Children.Add(Text(text, 13.5));
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
            for (int i = 0; i < buttons.Length; i++)
            {
                int index = i;
                Button b = Button(null, buttons[i], () => { result = index; w.Close(); }, null, i == 0 ? "Primary" : null);
                b.Margin = new Thickness(8, 0, 0, 0);
                b.MinWidth = 84;
                b.IsDefault = i == 0;
                b.IsCancel = i == buttons.Length - 1;
                row.Children.Add(b);
            }
            root.Children.Add(row);
            w.Content = root;
            w.ShowDialog();
            return result;
        }

        public static void Error(Window owner, string text) { Ask(owner, "PixelLogic", text, "OK"); }

        // ---- keys

        /// <summary>
        /// Turns a button into a key recorder: it collects keys while they are held and reports the combination
        /// (modifiers first) when the first one is released. Global hotkeys are suspended meanwhile.
        /// </summary>
        public static ToggleButton KeyRecorder(Action<string> done)
        {
            var b = new ToggleButton { Content = IconText(IconRecord, L.T("Record")), ToolTip = L.T("Click, then press the key or combination") };
            var keys = new List<int>();
            b.Checked += delegate
            {
                keys.Clear();
                b.Content = IconText(null, L.T("Press keys…"));
                App.Current.SuspendHotkeys(true);
                b.Focus();
            };
            b.Unchecked += delegate
            {
                b.Content = IconText(IconRecord, L.T("Record"));
                App.Current.SuspendHotkeys(false);
            };
            b.LostKeyboardFocus += delegate { b.IsChecked = false; };
            b.Unloaded += delegate { b.IsChecked = false; };
            b.PreviewKeyDown += (s, e) =>
            {
                if (b.IsChecked != true) return;
                e.Handled = true;
                int vk = KeyInterop.VirtualKeyFromKey(e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key);
                if (KeyNames.FromVk(vk) != null && !keys.Contains(vk)) keys.Add(vk);
            };
            b.PreviewKeyUp += (s, e) =>
            {
                if (b.IsChecked != true) return;
                e.Handled = true;
                // Windows reports Print Screen only when it is released
                if (keys.Count == 0 && e.Key == Key.Snapshot) keys.Add(0x2C);
                if (keys.Count == 0) return;
                // AltGr arrives as Ctrl + AltGr
                if (keys.Contains(0xA5)) keys.Remove(0xA2);
                keys.Sort((x, y) => KeyNames.IsModifier(y).CompareTo(KeyNames.IsModifier(x)));
                string text = string.Join("+", keys.ConvertAll(KeyNames.FromVk));
                b.IsChecked = false;
                done(text);
            };
            return b;
        }
    }
}
