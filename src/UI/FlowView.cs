using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PixelLogic.Core;

namespace PixelLogic.UI
{
    /// <summary>The block flow in the center: nested cards with drag and drop, inline add buttons and a highlight for the running block.</summary>
    public class FlowView : ScrollViewer
    {
        const string DragBlock = "PixelLogic.Block", DragType = "PixelLogic.BlockType";

        readonly Editor editor;
        readonly StackPanel root = new StackPanel { Margin = new Thickness(22, 14, 22, 60), MaxWidth = 900 };
        readonly Dictionary<string, Border> cards = new Dictionary<string, Border>();
        readonly Dictionary<string, TextBlock> texts = new Dictionary<string, TextBlock>();
        Border activeGap;
        string running = "";
        Point dragStart;
        Block dragCandidate;
        Function shown;

        static readonly Brush Transparent = Brushes.Transparent;

        public event Action<Block> TestRequested = delegate { };

        public FlowView(Editor editor)
        {
            this.editor = editor;
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            Background = Ui.Brush("Bg");
            Focusable = true;
            FocusVisualStyle = null;
            Content = root;
            root.HorizontalAlignment = HorizontalAlignment.Stretch;
            MouseLeftButtonDown += delegate
            {
                Focus();
                if (editor.Block != null) editor.Select(editor.Function, null, null);
            };
            PreviewKeyDown += OnKey;
            DragLeave += delegate { ShowGap(null); };
            editor.Changed += Rebuild;
            editor.ValuesChanged += RefreshTexts;
        }

        // ------------------------------------------------------------ building

        public void Rebuild()
        {
            bool sameFunction = shown != null && shown.Id == editor.Function.Id;
            root.Children.Clear();
            cards.Clear();
            texts.Clear();
            activeGap = null;
            shown = editor.Function;
            if (!sameFunction) ScrollToTop();
            if (editor.Function.Blocks.Count == 0) root.Children.Add(Welcome());
            BuildList(root, editor.Function.Blocks, true);
            string r = running;
            running = "";
            Highlight(r);
            Border selected;
            if (editor.Block != null && cards.TryGetValue(editor.Block.Id, out selected))
                Dispatcher.BeginInvoke((Action)(() => { if (selected.IsVisible) selected.BringIntoView(); }), System.Windows.Threading.DispatcherPriority.Background);
        }

        UIElement Welcome()
        {
            bool main = editor.Function == editor.Profile.Main;
            var p = new StackPanel { Margin = new Thickness(0, 46, 0, 22), HorizontalAlignment = HorizontalAlignment.Center };
            TextBlock title = Ui.Text(main ? L.T("Build your first workflow") : L.T("This function is empty"), 20, "Text", true);
            TextBlock text = Ui.Text(L.T("Click a block on the left, or drag it here. Blocks run from top to bottom."), 13.5, "Muted");
            title.HorizontalAlignment = text.HorizontalAlignment = HorizontalAlignment.Center;
            text.Margin = new Thickness(0, 8, 0, 0);
            p.Children.Add(title);
            p.Children.Add(text);
            return p;
        }

        void BuildList(Panel panel, List<Block> list, bool top)
        {
            for (int i = 0; i < list.Count; i++)
            {
                panel.Children.Add(Gap(list, i));
                panel.Children.Add(BlockView(list, i));
            }
            panel.Children.Add(Gap(list, list.Count));
            Button add = Ui.Button(Ui.IconAdd, top || list.Count == 0 ? L.T("Add block") : null, null, L.T("Add a block here"), "Ghost");
            add.Foreground = Ui.Brush("Muted");
            add.HorizontalAlignment = top ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            if (top) add.Margin = new Thickness(0, 8, 0, 0);
            add.Click += delegate { Ui.OpenMenu(add, AddMenu(list, list.Count)); };
            AcceptDrop(add, list, e => list.Count);
            panel.Children.Add(add);
        }

        Border Gap(List<Block> list, int index)
        {
            var g = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = Transparent, Margin = new Thickness(0, 1, 0, 1), Tag = new KeyValuePair<List<Block>, int>(list, index) };
            AcceptDrop(g, list, e => index);
            return g;
        }

        UIElement BlockView(List<Block> list, int index)
        {
            Block b = list[index];
            Brush color = Ui.CategoryBrush(b.Spec.Category);
            var outer = new StackPanel { Opacity = b.Enabled ? 1 : 0.42 };
            outer.Children.Add(Card(b, null, Describe.Block(b), color, list, index));
            for (int i = 0; i < b.Slots.Count; i++)
            {
                Slot s = b.Slots[i];
                if (i > 0) outer.Children.Add(Card(b, s, Describe.Slot(s), color, list, index));
                var inner = new StackPanel();
                BuildList(inner, s.Blocks, false);
                outer.Children.Add(new Border
                {
                    BorderBrush = color, BorderThickness = new Thickness(2, 0, 0, 0), Margin = new Thickness(17, 0, 0, 0), Padding = new Thickness(15, 1, 0, 2), Child = inner
                });
            }
            return outer;
        }

        Border Card(Block b, Slot slot, string text, Brush color, List<Block> list, int index)
        {
            string key = slot == null ? b.Id : b.Id + "/" + b.Slots.IndexOf(slot);
            Grid g = Ui.Columns("auto", "*", "auto");

            TextBlock icon = Ui.Icon(slot == null ? Ui.BlockIcon(b.Spec) : Ui.CategoryIcon(Specs.Control), 15, color);
            icon.Margin = new Thickness(2, 0, 12, 0);
            g.Children.Add(icon);

            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            TextBlock label = Ui.Text(text, 13.5);
            labels.Children.Add(label);
            texts[key] = label;
            if (slot == null && b.Note != "") labels.Children.Add(Ui.Margin(Ui.Text(b.Note, 12, "Muted"), 0, 2, 0, 0));
            g.Children.Add(Ui.At(labels, 1));

            var tools = new StackPanel { Orientation = Orientation.Horizontal, Opacity = 0 };
            if (slot == null)
                tools.Children.Add(Ui.Button(b.Enabled ? Ui.IconEye : Ui.IconHide, null, () => editor.ToggleEnabled(b), b.Enabled ? L.T("Disable this block") : L.T("Enable this block"), "Ghost"));
            Button more = null;
            more = Ui.Button(Ui.IconMore, null, () => { Select(b, slot); Ui.OpenMenu(cards[key], BlockMenu(b, slot), false); }, L.T("More actions"), "Ghost");
            tools.Children.Add(more);
            g.Children.Add(Ui.At(tools, 2));

            bool selected = editor.Block == b && editor.Slot == slot;
            var card = new Border
            {
                Background = Ui.Brush(selected ? "CardHover" : "Card"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 4, 6, 4), MinHeight = 40,
                BorderThickness = new Thickness(1.5), BorderBrush = Ui.Brush(selected ? "Accent" : "Line"), Child = g, Cursor = Cursors.Hand
            };
            cards[key] = card;
            card.MouseEnter += delegate { tools.Opacity = 1; };
            card.MouseLeave += delegate { tools.Opacity = 0; };
            card.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                Focus();
                dragStart = e.GetPosition(this);
                dragCandidate = slot == null ? b : null;
                if (!(editor.Block == b && editor.Slot == slot)) Select(b, slot);
            };
            card.MouseRightButtonUp += (s, e) =>
            {
                e.Handled = true;
                Select(b, slot);
                Ui.OpenMenu(cards[key], BlockMenu(b, slot), false);
            };
            if (slot == null) AcceptDrop(card, list, e => e.GetPosition(card).Y < card.ActualHeight / 2 ? index : index + 1);
            else AcceptDrop(card, slot.Blocks, e => 0);
            return card;
        }

        void Select(Block b, Slot slot) { editor.Select(editor.Function, b, slot); }

        void RefreshTexts()
        {
            foreach (Block b in editor.Function.AllBlocks())
            {
                TextBlock t;
                if (texts.TryGetValue(b.Id, out t)) t.Text = Describe.Block(b);
                for (int i = 1; i < b.Slots.Count; i++)
                    if (texts.TryGetValue(b.Id + "/" + i, out t)) t.Text = Describe.Slot(b.Slots[i]);
            }
        }

        /// <summary>Marks the block the engine is working on; an empty id clears the mark.</summary>
        public void Highlight(string id)
        {
            if (id == running) return;
            Border c;
            if (cards.TryGetValue(running, out c)) c.BorderBrush = Ui.Brush(editor.Block != null && editor.Block.Id == running && editor.Slot == null ? "Accent" : "Line");
            running = id;
            if (cards.TryGetValue(id, out c)) c.BorderBrush = Ui.Brush("Good");
        }

        // ------------------------------------------------------------ menus and keys

        ContextMenu AddMenu(List<Block> list, int index)
        {
            var m = new ContextMenu();
            foreach (var group in Specs.Blocks.GroupBy(s => s.Category))
            {
                MenuItem category = Ui.Menu(null, L.T(group.Key), null);
                category.Icon = Ui.Icon(Ui.CategoryIcon(group.Key), 14, Ui.CategoryBrush(group.Key));
                foreach (Spec s in group)
                {
                    string type = s.Type;
                    category.Items.Add(Ui.Menu(null, L.T(s.Name), () => editor.Insert(editor.NewBlock(type), list, index)));
                }
                m.Items.Add(category);
            }
            return m;
        }

        ContextMenu BlockMenu(Block b, Slot slot)
        {
            var m = new ContextMenu();
            if (slot == null)
            {
                m.Items.Add(Ui.Menu(Ui.IconPlay, L.T("Run only this block"), () => TestRequested(b)));
                m.Items.Add(new Separator());
                m.Items.Add(Ui.Menu(Ui.IconCut, L.T("Cut"), () => { editor.Copy(); editor.Delete(); }, "Ctrl+X"));
                m.Items.Add(Ui.Menu(Ui.IconCopy, L.T("Copy"), editor.Copy, "Ctrl+C"));
            }
            m.Items.Add(Ui.Menu(Ui.IconPaste, slot == null ? L.T("Paste after") : L.T("Paste inside"), editor.Paste, "Ctrl+V", editor.CanPaste));
            if (slot == null)
            {
                m.Items.Add(Ui.Menu(null, L.T("Duplicate"), editor.Duplicate, "Ctrl+D"));
                m.Items.Add(Ui.Menu(b.Enabled ? Ui.IconHide : Ui.IconEye, b.Enabled ? L.T("Disable") : L.T("Enable"), () => editor.ToggleEnabled(b), "Ctrl+E"));
                m.Items.Add(Ui.Menu(Ui.IconUp, L.T("Move up"), () => editor.Move(-1), "Alt+↑"));
                m.Items.Add(Ui.Menu(Ui.IconDownArrow, L.T("Move down"), () => editor.Move(1), "Alt+↓"));
            }
            if (b.Type == "if")
            {
                m.Items.Add(new Separator());
                m.Items.Add(Ui.Menu(Ui.IconAdd, L.T("Add Else If"), () => editor.AddBranch(b, "elseif")));
                m.Items.Add(Ui.Menu(Ui.IconAdd, L.T("Add Else"), () => editor.AddBranch(b, "else"), "", b.Slots.Last().Kind != "else"));
            }
            m.Items.Add(new Separator());
            m.Items.Add(Ui.Menu(Ui.IconDelete, slot == null ? L.T("Delete") : L.T("Delete this branch"), editor.Delete, "Del"));
            return m;
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            Key k = e.Key == Key.System ? e.SystemKey : e.Key;
            bool ctrl = Keyboard.Modifiers == ModifierKeys.Control, alt = Keyboard.Modifiers == ModifierKeys.Alt, none = Keyboard.Modifiers == ModifierKeys.None;
            Action a = null;
            if (ctrl && k == Key.C) a = editor.Copy;
            else if (ctrl && k == Key.X && editor.Block != null && editor.Slot == null) a = () => { editor.Copy(); editor.Delete(); };
            else if (ctrl && k == Key.V) a = editor.Paste;
            else if (ctrl && k == Key.D) a = editor.Duplicate;
            else if (ctrl && k == Key.E && editor.Block != null) a = () => editor.ToggleEnabled(editor.Block);
            else if (none && k == Key.Delete) a = editor.Delete;
            else if (alt && k == Key.Up) a = () => editor.Move(-1);
            else if (alt && k == Key.Down) a = () => editor.Move(1);
            else if (none && (k == Key.Up || k == Key.Down)) a = () => SelectNext(k == Key.Down ? 1 : -1);
            else if (none && k == Key.Escape) a = () => editor.Select(editor.Function, null, null);
            if (a == null) return;
            e.Handled = true;
            a();
            Focus();
        }

        void SelectNext(int direction)
        {
            List<Block> all = editor.Function.AllBlocks().ToList();
            if (all.Count == 0) return;
            int i = editor.Block == null ? (direction > 0 ? 0 : all.Count - 1) : all.IndexOf(editor.Block) + direction;
            Select(all[Math.Max(0, Math.Min(all.Count - 1, i))], null);
        }

        // ------------------------------------------------------------ drag and drop

        protected override void OnPreviewMouseMove(MouseEventArgs e)
        {
            base.OnPreviewMouseMove(e);
            if (e.LeftButton != MouseButtonState.Pressed) { dragCandidate = null; return; }
            if (dragCandidate == null) return;
            Vector d = e.GetPosition(this) - dragStart;
            if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
            Block b = dragCandidate;
            dragCandidate = null;
            Drag(this, new DataObject(DragBlock, b.Id));
        }

        /// <summary>Lets a palette entry be dragged into the flow.</summary>
        public void StartPaletteDrag(DependencyObject source, string type) { Drag(source, new DataObject(DragType, type)); }

        void Drag(DependencyObject source, DataObject data)
        {
            DragDrop.DoDragDrop(source, data, DragDropEffects.Move | DragDropEffects.Copy);
            ShowGap(null);
        }

        Block DraggedBlock(DragEventArgs e)
        {
            var id = e.Data.GetData(DragBlock) as string;
            return id == null ? null : editor.Function.AllBlocks().FirstOrDefault(b => b.Id == id);
        }

        void AcceptDrop(FrameworkElement target, List<Block> list, Func<DragEventArgs, int> index)
        {
            target.AllowDrop = true;
            target.DragOver += (s, e) =>
            {
                e.Handled = true;
                Block b = DraggedBlock(e);
                bool ok = b != null ? editor.CanDrop(b, list) : e.Data.GetDataPresent(DragType);
                e.Effects = !ok ? DragDropEffects.None : b != null ? DragDropEffects.Move : DragDropEffects.Copy;
                ShowGap(ok ? FindGap(root, list, index(e)) : null);
                double y = e.GetPosition(this).Y;
                if (y < 40) ScrollToVerticalOffset(VerticalOffset - 10);
                else if (y > ActualHeight - 40) ScrollToVerticalOffset(VerticalOffset + 10);
            };
            target.Drop += (s, e) =>
            {
                e.Handled = true;
                int i = index(e);
                Block b = DraggedBlock(e);
                ShowGap(null);
                if (b != null) editor.MoveTo(b, list, i);
                else if (e.Data.GetDataPresent(DragType)) editor.Insert(editor.NewBlock((string)e.Data.GetData(DragType)), list, i);
            };
        }

        static Border FindGap(DependencyObject parent, List<Block> list, int index)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                DependencyObject c = VisualTreeHelper.GetChild(parent, i);
                var b = c as Border;
                if (b != null && b.Tag is KeyValuePair<List<Block>, int>)
                {
                    var t = (KeyValuePair<List<Block>, int>)b.Tag;
                    if (t.Key == list && t.Value == index) return b;
                }
                Border r = FindGap(c, list, index);
                if (r != null) return r;
            }
            return null;
        }

        void ShowGap(Border gap)
        {
            if (gap == activeGap) return;
            if (activeGap != null) activeGap.Background = Transparent;
            activeGap = gap;
            if (gap != null) gap.Background = Ui.Brush("Accent");
        }
    }
}
