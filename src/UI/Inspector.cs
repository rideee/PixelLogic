using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using PixelLogic.Core;
using PixelLogic.Windows;
using Condition = PixelLogic.Core.Condition;
using Expression = PixelLogic.Core.Expression;

namespace PixelLogic.UI
{
    /// <summary>
    /// The panel on the right. It builds a form from the <see cref="Spec"/> of the selected block:
    /// basic fields first, everything else in expandable sections.
    /// </summary>
    public class Inspector : ScrollViewer
    {
        static readonly HashSet<string> openSections = new HashSet<string>();

        readonly Editor editor;
        readonly StackPanel root = new StackPanel { Margin = new Thickness(18, 14, 18, 30) };
        readonly List<Action> refreshers = new List<Action>();      // visibility and validity, run after every value change
        ImagePreview preview;

        public event Action<Block> TestRequested = delegate { };

        public Inspector(Editor editor)
        {
            this.editor = editor;
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            Content = root;
            Focusable = false;
            editor.Changed += Rebuild;
        }

        public void StopPreview()
        {
            if (preview != null) preview.Dispose();
            preview = null;
        }

        string shownKey;

        public void Rebuild()
        {
            StopPreview();
            string key = editor.Function.Id + (editor.Block == null ? "" : editor.Block.Id) + (editor.Slot == null ? -1 : editor.Block.Slots.IndexOf(editor.Slot));
            if (key != shownKey) ScrollToTop();
            shownKey = key;
            root.Children.Clear();
            refreshers.Clear();
            if (editor.Block == null) BuildFunction(editor.Function);
            else if (editor.Slot != null) BuildBranch(editor.Block, editor.Slot);
            else BuildBlock(editor.Block);
            Refresh();
        }

        void Refresh() { foreach (Action a in refreshers) a(); }

        void Change(Node n, string key, string value, bool rebuild = false)
        {
            if (n.Get(key) == value) return;
            editor.Edit(n.Id + key, () => n.Props[key] = value, rebuild);
            if (!rebuild) Refresh();
        }

        // ------------------------------------------------------------ pages

        void Header(string title, string help, Brush color)
        {
            TextBlock t = Ui.Text(title, 17, "Text", true);
            t.Foreground = color;
            root.Children.Add(t);
            root.Children.Add(Ui.Margin(Ui.Text(help, 12.5, "Muted"), 0, 4, 0, 12));
        }

        void BuildBlock(Block b)
        {
            Spec s = b.Spec;
            Header(L.T(s.Name), L.T(s.Help), Ui.CategoryBrush(s.Category));
            if (b.Type == "if")
            {
                ConditionEditor(root, b.Slots[0].Cond, c => b.Slots[0].Cond = c, true);
                BranchButtons(b);
            }
            bool alwaysCondition = b.Type == "while" || b.Type == "dowhile" || b.Type == "waituntil";
            if (alwaysCondition) ConditionEditor(root, b.Cond, c => b.Cond = c, true);
            Fields(root, b, "");
            if (s.HasCondition && !alwaysCondition)
            {
                var box = new StackPanel();
                ConditionEditor(box, b.Cond, c => b.Cond = c, true);
                root.Children.Add(box);
                Field repeat = s.Field("repeat");
                refreshers.Add(() => box.Visibility = Show(repeat.Visible(b) && b.Get("repeat") == "while"));
            }
            if (b.Type == "alert") root.Children.Add(Ui.Margin(Ui.Button(Ui.IconSound, L.T("Play now"), () =>
                App.Current.Alerts.Play(b.Get("sound"), b.Get("file"), b.Get("volume") == "" ? -1 : (int)Plain(b.Get("volume")), 1)), 0, 10, 0, 0));
            foreach (string section in s.Fields.Select(f => f.Section).Where(x => x != "").Distinct()) Section(root, b, section);
            Note(b.Note, v => b.Note = v, b.Id);
            Button test = Ui.Button(Ui.IconPlay, L.T("Run only this block"), () => TestRequested(b), L.T("Runs this block (and what is inside it) once"));
            root.Children.Add(Ui.Margin(test, 0, 16, 0, 0));
        }

        void BuildBranch(Block b, Slot s)
        {
            Header(L.T(s.Kind == "else" ? "Else" : "Else If"),
                L.T(s.Kind == "else" ? "Runs when none of the conditions above is true." : "Checked only when the conditions above are false."), Ui.CategoryBrush(Specs.Control));
            if (s.Cond != null) ConditionEditor(root, s.Cond, c => s.Cond = c, true);
            BranchButtons(b);
            root.Children.Add(Ui.Margin(Ui.Button(Ui.IconDelete, L.T("Delete this branch"), editor.Delete), 0, 10, 0, 0));
        }

        void BranchButtons(Block b)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
            row.Children.Add(Ui.Margin(Ui.Button(Ui.IconAdd, L.T("Else If"), () => editor.AddBranch(b, "elseif")), 0, 0, 8, 0));
            if (b.Slots.Last().Kind != "else") row.Children.Add(Ui.Button(Ui.IconAdd, L.T("Else"), () => editor.AddBranch(b, "else")));
            root.Children.Add(row);
        }

        void BuildFunction(Function f)
        {
            bool main = f == editor.Profile.Main;
            Header(main ? L.T("Main") : f.Name, main ? L.T("The flow that runs when you press Start.") : L.T("A reusable group of blocks. Run it with the Call function block."), Ui.Brush("Text"));
            if (main)
            {
                var repeat = new CheckBox { Content = Ui.Text(L.T("Repeat until stopped")), IsChecked = editor.Profile.RepeatMain };
                repeat.Click += delegate { editor.Edit(null, () => editor.Profile.RepeatMain = repeat.IsChecked == true); };
                root.Children.Add(repeat);
                root.Children.Add(Ui.Margin(Ui.Text(L.T("Select a block to edit it. Click empty space to come back here."), 12.5, "Muted"), 0, 14, 0, 0));
            }
            else
            {
                var name = new TextBox { Text = f.Name };
                name.LostKeyboardFocus += delegate
                {
                    string n = name.Text.Trim();
                    if (n == f.Name) return;
                    if (n == "" || editor.Profile.UniqueFunctionName(n) != n && !n.Equals(f.Name, StringComparison.OrdinalIgnoreCase)) { name.Text = f.Name; return; }
                    editor.Edit(null, () => editor.Profile.RenameFunction(f, n));
                };
                name.KeyDown += (s, e) => { if (e.Key == Key.Enter) Keyboard.ClearFocus(); };
                Row(root, L.T("Name"), name, null);

                var pars = new TextBox { Text = string.Join(", ", f.Params), Tag = L.T("e.g. presses, delay") };
                TextBlock error = Ui.Text("", 12, "Bad");
                pars.TextChanged += delegate
                {
                    List<string> names = pars.Text.Split(',').Select(p => p.Trim()).Where(p => p != "").ToList();
                    string bad = names.FirstOrDefault(p => !Expression.IsName(p));
                    error.Text = bad == null ? "" : L.F("\"{0}\" is not a valid name. Use letters, digits and _.", bad);
                    if (bad == null && !names.SequenceEqual(f.Params))
                        editor.Edit(f.Id + "params", () => f.Params = names.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), false);
                };
                Row(root, L.T("Parameters (optional)"), pars, L.T("Comma-separated names. Use them in number fields like variables; every call sets their values."));
                root.Children.Add(error);
            }
            Note(f.Note, v => f.Note = v, f.Id);
        }

        void Note(string value, Action<string> set, string id)
        {
            var note = new TextBox { Text = value, Tag = L.T("What is it for?"), TextWrapping = TextWrapping.Wrap, AcceptsReturn = false };
            note.TextChanged += delegate { editor.Edit(id + "note", () => set(note.Text), false); };
            Row(root, L.T("Note"), note, null);
        }

        // ------------------------------------------------------------ fields

        static Visibility Show(bool v) { return v ? Visibility.Visible : Visibility.Collapsed; }

        static double Plain(string text)
        {
            double d;
            return double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d) ? d : 0;
        }

        static StackPanel Row(Panel parent, string label, UIElement content, string help)
        {
            var p = new StackPanel { Margin = new Thickness(0, 9, 0, 0) };
            if (label != null) p.Children.Add(Ui.Margin(Ui.Text(label, 12, "Muted"), 1, 0, 0, 4));
            p.Children.Add(content);
            if (!string.IsNullOrEmpty(help)) p.Children.Add(Ui.Margin(Ui.Text(help, 11.5, "Muted"), 1, 4, 0, 0));
            parent.Children.Add(p);
            return p;
        }

        void Section(Panel parent, Node n, string section)
        {
            List<Field> fields = n.Spec.Fields.Where(f => f.Section == section).ToList();
            var body = new StackPanel { Margin = new Thickness(4, 0, 0, 6) };
            Fields(body, n, section);
            var e = new Expander { Header = L.T(section), Content = body, Margin = new Thickness(0, 10, 0, 0), IsExpanded = openSections.Contains(section) };
            e.Expanded += delegate { openSections.Add(section); };
            e.Collapsed += delegate { openSections.Remove(section); };
            parent.Children.Add(e);
            refreshers.Add(() => e.Visibility = Show(fields.Any(f => f.Visible(n))));
        }

        void Fields(Panel parent, Node n, string section)
        {
            List<Field> fields = n.Spec.Fields.Where(f => f.Section == section && f.Kind != FieldKind.Image).ToList();
            for (int i = 0; i < fields.Count; i++)
            {
                Field f = fields[i];
                if (!f.Pair || i + 1 >= fields.Count)
                {
                    StackPanel row = Row(parent, f.Kind == FieldKind.Bool ? null : Label(f), ValueEditor(n, f), L.T(f.Hint));
                    refreshers.Add(() => row.Visibility = Show(f.Visible(n)));
                    continue;
                }
                Field g = fields[++i];
                bool pick = f.Pick == "point";
                Grid grid = pick ? Ui.Columns("*", "10", "*", "8", "auto") : Ui.Columns("*", "10", "*");
                var left = new StackPanel();
                var right = new StackPanel();
                Row(left, Label(f), ValueEditor(n, f), "");
                Row(right, Label(g), ValueEditor(n, g), "");
                grid.Children.Add(left);
                grid.Children.Add(Ui.At(right, 2));
                if (pick)
                {
                    Button b = Ui.Button(Ui.IconTarget, null, () => PickPoint(n, f.Key, g.Key), L.T("Pick the point on the screen"));
                    b.VerticalAlignment = VerticalAlignment.Bottom;
                    b.Padding = new Thickness(9, 7, 9, 7);
                    grid.Children.Add(Ui.At(b, 4));
                }
                parent.Children.Add(grid);
                TextBlock help = null;
                string hint = f.Hint != "" ? f.Hint : g.Hint;
                if (hint != "") parent.Children.Add(help = Ui.Margin(Ui.Text(L.T(hint), 11.5, "Muted"), 1, 4, 0, 0));
                refreshers.Add(() =>
                {
                    grid.Visibility = Show(f.Visible(n));
                    if (help != null) help.Visibility = grid.Visibility;
                });
            }
        }

        static string Label(Field f)
        {
            bool unitInLabel = f.Unit != "";
            return L.T(f.Label) + (unitInLabel ? " (" + L.T(f.Unit) + ")" : "");
        }

        UIElement ValueEditor(Node n, Field f)
        {
            switch (f.Kind)
            {
                case FieldKind.Choice: return ChoiceBox(n, f);
                case FieldKind.Bool:
                    var check = new CheckBox { Content = Ui.Text(L.T(f.Label)), IsChecked = n.GetBool(f.Key) };
                    check.Click += delegate { Change(n, f.Key, check.IsChecked == true ? "true" : "false"); };
                    return check;
                case FieldKind.Keys:
                    TextBox keys = TextEditor(n, f, v => Engine.SplitKeys(v).Count == 0 ? L.T("No key is set.")
                        : Engine.SplitKeys(v).Where(k => KeyNames.ToVk(k) == 0).Select(k => L.F("Unknown key: {0}", k)).FirstOrDefault());
                    return WithButton(keys, Ui.KeyRecorder(v => keys.Text = v));
                case FieldKind.Variable: return Suggest(TextEditor(n, f, v => v == "" && f.Optional || Expression.IsName(v) ? null : L.F("\"{0}\" is not a valid name. Use letters, digits and _.", v)), editor.VariableNames);
                case FieldKind.Timer: return Suggest(TextEditor(n, f, v => v == "" ? L.T("Enter a name.") : null), editor.TimerNames);
                case FieldKind.Function: return FunctionBox(n, f);
                case FieldKind.Arguments: return Arguments(n);
                case FieldKind.SoundFile:
                    TextBox file = TextEditor(n, f, v => File.Exists(v) ? null : L.T("File not found."));
                    return WithButton(file, Ui.Button(Ui.IconFolder, null, () =>
                    {
                        string path = BrowseSound();
                        if (path != null) file.Text = path;
                    }, L.T("Choose a file")));
                case FieldKind.Number: return TextEditor(n, f, v => v == "" && f.Optional ? null : v == "" ? L.T("Enter a value.") : Expression.Validate(v));
                default: return TextEditor(n, f, v => f.Key == "color" && !ValidColor(v) ? L.T("Use the format #RRGGBB.") : null);
            }
        }

        static bool ValidColor(string v)
        {
            int rgb;
            return Engine.TryParseColor(v, out rgb);
        }

        public static string BrowseSound()
        {
            var d = new OpenFileDialog { Filter = L.T("Sounds") + "|*.wav;*.mp3" };
            return d.ShowDialog() == true ? d.FileName : null;
        }

        TextBox TextEditor(Node n, Field f, Func<string, string> validate)
        {
            var t = new TextBox { Text = n.Get(f.Key) };
            if (f.Kind == FieldKind.MultiText)
            {
                t.AcceptsReturn = true;
                t.TextWrapping = TextWrapping.Wrap;
                t.MinHeight = 90;
                t.VerticalContentAlignment = VerticalAlignment.Top;
            }
            if (f.Optional) t.Tag = f.Key == "maxIterations" ? App.Current.Settings.MaxIterations.ToString()
                : f.Key == "timeoutSec" ? App.Current.Settings.LoopTimeout.ToString()
                : f.Key == "volume" ? App.Current.Settings.AlertVolume.ToString() : L.T("optional");
            t.TextChanged += delegate
            {
                // decimal commas are accepted in plain numbers
                string v = t.Text;
                if (f.Kind == FieldKind.Number && System.Text.RegularExpressions.Regex.IsMatch(v, @"^\s*-?\d+,\d+\s*$")) v = v.Replace(',', '.');
                Change(n, f.Key, v);
            };
            refreshers.Add(() =>
            {
                string error = validate(n.Get(f.Key));
                t.BorderBrush = error == null ? Ui.Brush("Line") : Ui.Brush("Bad");
                t.ToolTip = error;
            });
            return t;
        }

        static UIElement WithButton(UIElement main, UIElement button)
        {
            Grid g = Ui.Columns("*", "8", "auto");
            g.Children.Add(main);
            g.Children.Add(Ui.At(button, 2));
            return g;
        }

        static UIElement Suggest(TextBox t, Func<List<string>> names)
        {
            Button b = null;
            b = Ui.Button(Ui.IconDown, null, () =>
            {
                var m = new ContextMenu();
                foreach (string name in names())
                {
                    string v = name;
                    // TextBlock keeps underscores that a menu header would treat as access keys
                    var item = new MenuItem { Header = new TextBlock { Text = v } };
                    item.Click += delegate { t.Text = v; };
                    m.Items.Add(item);
                }
                if (m.Items.Count == 0) m.Items.Add(Ui.Menu(null, L.T("No names used yet"), null, "", false));
                Ui.OpenMenu(b, m);
            }, L.T("Names already in use"));
            b.Padding = new Thickness(9, 7, 9, 7);
            return WithButton(t, b);
        }

        ComboBox ChoiceBox(Node n, Field f)
        {
            var c = new ComboBox();
            for (int i = 0; i < f.Choices.Length; i += 2)
            {
                c.Items.Add(L.T(f.Choices[i + 1]));
                if (f.Choices[i] == n.Get(f.Key)) c.SelectedIndex = i / 2;
            }
            c.SelectionChanged += delegate { if (c.SelectedIndex >= 0) Change(n, f.Key, f.Choices[c.SelectedIndex * 2]); };
            return c;
        }

        UIElement FunctionBox(Node n, Field f)
        {
            var c = new ComboBox();
            List<string> names = editor.Profile.Functions.Skip(1).Select(x => x.Name).ToList();
            if (names.Count == 0) return Ui.Text(L.T("There are no functions yet. Create one in the panel on the left."), 12.5, "Warn");
            foreach (string name in names) c.Items.Add(name);
            c.SelectedIndex = names.FindIndex(x => x.Equals(n.Get(f.Key), StringComparison.OrdinalIgnoreCase));
            c.SelectionChanged += delegate { Change(n, f.Key, (string)c.SelectedItem, true); };
            Button open = Ui.Button(Ui.IconFunction, null, () =>
            {
                Function target = editor.Profile.Find(n.Get(f.Key));
                if (target != null) editor.Select(target, null, null);
            }, L.T("Open this function"));
            open.Padding = new Thickness(9, 7, 9, 7);
            return WithButton(c, open);
        }

        UIElement Arguments(Node n)
        {
            var p = new StackPanel();
            Function f = editor.Profile.Find(n.Get("function"));
            if (f == null || f.Params.Count == 0) { p.Children.Add(Ui.Text(L.T("This function has no parameters."), 12.5, "Muted")); return p; }
            foreach (string name in f.Params)
            {
                Grid g = Ui.Columns("100", "*");
                g.Margin = new Thickness(0, 0, 0, 6);
                g.Children.Add(Ui.Text(name));
                g.Children.Add(Ui.At(TextEditor(n, new Field { Key = "arg:" + name, Kind = FieldKind.Number }, v => v == "" ? L.T("Enter a value.") : Expression.Validate(v)), 1));
                p.Children.Add(g);
            }
            return p;
        }

        void PickPoint(Node n, string kx, string ky)
        {
            RegionPicker.Pick(true, r => editor.Edit(null, () =>
            {
                n.Props[kx] = r.Region.X.ToString();
                n.Props[ky] = r.Region.Y.ToString();
                if (n.Type == "pixel") n.Props["color"] = r.Color;
            }));
        }

        // ------------------------------------------------------------ conditions

        void ConditionEditor(Panel parent, Condition c, Action<Condition> replace, bool top)
        {
            var box = new StackPanel();
            parent.Children.Add(new Border
            {
                Background = Ui.Brush("Card"), BorderBrush = Ui.Brush("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10, 12, 12), Margin = new Thickness(0, top ? 4 : 8, 0, 0), Child = box
            });

            // type and IF / IF NOT switch
            var type = new ComboBox();
            foreach (Spec s in Specs.Conditions) type.Items.Add(L.T(s.Name));
            type.SelectedIndex = Specs.Conditions.IndexOf(c.Spec);
            type.SelectionChanged += delegate
            {
                var n = new Condition(Specs.Conditions[type.SelectedIndex].Type) { Negate = c.Negate, Children = c.Children };
                if (n.Type != "all" && n.Type != "any") n.Children = new List<Condition>();
                else if (n.Children.Count == 0 && c.Type != "always") n.Children.Add(Detached(c));
                if (n.Type == "all" || n.Type == "any") n.Negate = c.Type == "all" || c.Type == "any" ? c.Negate : false;
                editor.Edit(null, () => replace(n));
            };
            UniformGrid negate = Segments(new[] { L.T("If true"), L.T("If NOT") }, c.Negate ? 1 : 0, i => editor.Edit(null, () => c.Negate = i == 1));
            negate.ToolTip = L.T("\"If NOT\" reverses the condition: it passes when the test fails.");
            box.Children.Add(negate);
            box.Children.Add(Ui.Margin(type, 0, 8, 0, 0));
            box.Children.Add(Ui.Margin(Ui.Text(L.T(c.Spec.Help), 11.5, "Muted"), 1, 6, 0, 0));

            if (c.Type == "image") ImageTools(box, c);
            else Fields(box, c, "");
            foreach (string section in c.Spec.Fields.Select(f => f.Section).Where(s => s != "").Distinct()) Section(box, c, section);

            if (c.Type == "all" || c.Type == "any")
            {
                foreach (Condition child in c.Children.ToList())
                {
                    Condition item = child;
                    ConditionEditor(box, item, n => c.Children[c.Children.IndexOf(item)] = n, false);
                    var inner = (StackPanel)((Border)box.Children[box.Children.Count - 1]).Child;
                    Button remove = Ui.Button(Ui.IconDelete, L.T("Remove condition"), () => editor.Edit(null, () => c.Children.Remove(item)), null, "Ghost");
                    remove.Foreground = Ui.Brush("Muted");
                    remove.HorizontalAlignment = HorizontalAlignment.Left;
                    inner.Children.Add(Ui.Margin(remove, 0, 8, 0, 0));
                }
                box.Children.Add(Ui.Margin(Ui.Button(Ui.IconAdd, L.T("Add condition"), () => editor.Edit(null, () => c.Children.Add(new Condition("image")))), 0, 10, 0, 0));
            }
        }

        static Condition Detached(Condition c) { return c.Clone(true); }

        static UniformGrid Segments(string[] labels, int selected, Action<int> choose)
        {
            var g = new UniformGrid { Rows = 1 };
            for (int i = 0; i < labels.Length; i++)
            {
                int index = i;
                var b = new ToggleButton { Content = labels[i], IsChecked = i == selected, Padding = new Thickness(6, 5, 6, 5), Margin = new Thickness(i == 0 ? 0 : 3, 0, i == 0 ? 3 : 0, 0) };
                b.Click += delegate { if (index == selected) b.IsChecked = true; else choose(index); };
                g.Children.Add(b);
            }
            return g;
        }

        void ImageTools(Panel box, Condition c)
        {
            bool ready = c.Get("image") != "";
            var image = new Image { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, MaxHeight = 130, SnapsToDevicePixels = true };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
            if (ready)
            {
                try { using (System.Drawing.Bitmap b = WinScreen.ToBitmap(c.Get("image"))) image.Source = Ui.ToSource(b); }
                catch (Exception) { ready = false; }       // damaged image data in the profile: offer selecting it again
            }
            if (ready)
                Row(box, L.T("Reference image"), new Border { Background = Ui.Brush("Input"), CornerRadius = new CornerRadius(6), Padding = new Thickness(8), Child = image }, null);

            Button select = Ui.Button(Ui.IconCrop, ready ? L.T("Select again") : L.T("Select screen region"), () => RegionPicker.Pick(false, r => SetImage(c, r)),
                L.T("Draw a rectangle on the screen. Its content becomes the reference image."), ready ? null : "Primary");
            var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            row.Children.Add(Ui.Margin(select, 0, 0, 8, 6));
            if (ready) row.Children.Add(Ui.Margin(Ui.Button(Ui.IconRefresh, L.T("Recapture"), () => Recapture(c), L.T("Takes a new reference image from the same region")), 0, 0, 0, 6));
            box.Children.Add(row);
            if (!ready) return;

            var view = new ImagePreview(c);
            view.Started += delegate
            {
                if (preview != null && preview != view) preview.Dispose();
                preview = view;
            };
            box.Children.Add(Ui.Margin(view, 0, 4, 0, 0));
            Fields(box, c, "");
        }

        void SetImage(Condition c, PickResult r)
        {
            editor.Edit(null, () =>
            {
                c.Props["x"] = r.Region.X.ToString();
                c.Props["y"] = r.Region.Y.ToString();
                c.Props["w"] = r.Region.W.ToString();
                c.Props["h"] = r.Region.H.ToString();
                c.Props["image"] = r.Image;
            });
        }

        void Recapture(Condition c)
        {
            var r = new RectI((int)Plain(c.Get("x")), (int)Plain(c.Get("y")), (int)Plain(c.Get("w")), (int)Plain(c.Get("h")));
            if (r.W <= 0 || r.H <= 0 || r.W > 10000 || r.H > 10000) { Ui.Error(App.Current.Window, L.T("Width and height must be numbers greater than 0.")); return; }
            RegionPicker.WithHiddenWindow(() =>
            {
                using (System.Drawing.Bitmap b = WinScreen.CaptureBitmap(r)) SetImage(c, new PickResult { Region = r, Image = WinScreen.ToBase64Png(b) });
            });
        }
    }
}
