using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PixelLogic.Core;

namespace PixelLogic
{
    /// <summary>The open profile, what is selected in it, and undo / redo.</summary>
    public class Editor
    {
        const int MaxUndo = 60;

        readonly AppSettings settings;
        readonly List<Profile> undo = new List<Profile>(), redo = new List<Profile>();
        string lastEditKey;
        DateTime lastEdit;
        static string clipboard;

        public Profile Profile { get; private set; }
        public string FilePath { get; private set; }
        public bool Dirty { get; private set; }
        public Function Function { get; private set; }
        public Block Block { get; private set; }
        public Slot Slot { get; private set; }        // set when an Else If / Else branch is selected

        /// <summary>Structure or selection changed: rebuild everything. </summary>
        public event Action Changed = delegate { };
        /// <summary>Only values changed (typing in the inspector): refresh texts, keep the form.</summary>
        public event Action ValuesChanged = delegate { };

        public Editor(AppSettings settings)
        {
            this.settings = settings;
            Load(Profile.CreateEmpty(), null);
        }

        public string Title { get { return FilePath != null ? Path.GetFileNameWithoutExtension(FilePath) : Profile.Name != "" ? Profile.Name : L.T("Untitled"); } }
        public bool CanUndo { get { return undo.Count > 0; } }
        public bool CanRedo { get { return redo.Count > 0; } }
        public bool CanPaste { get { return clipboard != null; } }

        public void Load(Profile p, string path)
        {
            Profile = p;
            FilePath = path;
            Dirty = false;
            undo.Clear();
            redo.Clear();
            lastEditKey = null;
            Select(p.Main, null, null);
        }

        public void Save(string path)
        {
            Profile.Name = Path.GetFileNameWithoutExtension(path);
            Profile.WriteFile(path, Profile.ToJson());
            FilePath = path;
            Dirty = false;
            Changed();
        }

        public void Select(Function f, Block b, Slot s)
        {
            Function = f;
            Block = b;
            Slot = b != null && s != null && b.Slots.IndexOf(s) > 0 ? s : null;
            lastEditKey = null;
            Changed();
        }

        // ---- changes

        /// <summary>Runs a change that can be undone. Quick successive edits with the same key become one undo step.</summary>
        public void Edit(string key, Action change, bool structure = true)
        {
            bool merge = key != null && key == lastEditKey && (DateTime.Now - lastEdit).TotalSeconds < 2;
            if (!merge)
            {
                undo.Add(Profile.Clone());
                if (undo.Count > MaxUndo) undo.RemoveAt(0);
            }
            redo.Clear();
            lastEditKey = key;
            lastEdit = DateTime.Now;
            change();
            Dirty = true;
            if (structure) Changed(); else ValuesChanged();
        }

        public void Undo() { Restore(undo, redo); }
        public void Redo() { Restore(redo, undo); }

        void Restore(List<Profile> from, List<Profile> to)
        {
            if (from.Count == 0) return;
            to.Add(Profile.Clone());
            Profile = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);
            Dirty = true;
            // objects were replaced by copies with the same ids
            string f = Function.Id, b = Block == null ? null : Block.Id;
            int slot = Slot == null ? -1 : Block.Slots.IndexOf(Slot);
            Function fn = Profile.Functions.FirstOrDefault(x => x.Id == f) ?? Profile.Main;
            Block block = fn.AllBlocks().FirstOrDefault(x => x.Id == b);
            Select(fn, block, block != null && slot > 0 && slot < block.Slots.Count ? block.Slots[slot] : null);
        }

        // ---- blocks

        /// <summary>Finds the list that contains a block.</summary>
        public List<Block> ListOf(Block b) { return ListOf(Function.Blocks, b); }

        static List<Block> ListOf(List<Block> list, Block b)
        {
            if (list.Contains(b)) return list;
            foreach (Block x in list)
                foreach (Slot s in x.Slots)
                {
                    List<Block> r = ListOf(s.Blocks, b);
                    if (r != null) return r;
                }
            return null;
        }

        /// <summary>Where a new block goes: into a selected branch or an empty selected container, otherwise after the selection.</summary>
        void InsertPoint(out List<Block> list, out int index)
        {
            if (Slot != null) list = Slot.Blocks;
            else if (Block != null && Block.Slots.Count > 0 && Block.Slots[0].Blocks.Count == 0) list = Block.Slots[0].Blocks;
            else if (Block != null) { list = ListOf(Block); index = list.IndexOf(Block) + 1; return; }
            else list = Function.Blocks;
            index = list.Count;
        }

        public void Add(string type)
        {
            List<Block> list;
            int index;
            InsertPoint(out list, out index);
            Insert(settings.NewBlock(type), list, index);
        }

        public Block NewBlock(string type) { return settings.NewBlock(type); }

        public void Insert(Block b, List<Block> list, int index)
        {
            Edit(null, () =>
            {
                list.Insert(Math.Min(index, list.Count), b);
                Block = b;
                Slot = null;
            });
        }

        public void Delete()
        {
            if (Block == null) return;
            Edit(null, () =>
            {
                if (Slot != null) { Block.Slots.Remove(Slot); Slot = null; return; }
                List<Block> list = ListOf(Block);
                int i = list.IndexOf(Block);
                list.RemoveAt(i);
                Block = list.Count == 0 ? null : list[Math.Min(i, list.Count - 1)];
            });
        }

        public void Copy()
        {
            if (Block != null) clipboard = Json.Write(Block.ToJson());
        }

        public void Paste()
        {
            if (clipboard == null) return;
            List<Block> list;
            int index;
            InsertPoint(out list, out index);
            Insert(Block.FromJson(Json.ParseObject(clipboard)), list, index);
        }

        public void Duplicate()
        {
            if (Block == null) return;
            List<Block> list = ListOf(Block);
            Insert(Block.Clone(true), list, list.IndexOf(Block) + 1);
        }

        public void ToggleEnabled(Block b) { Edit(null, () => b.Enabled = !b.Enabled); }

        /// <summary>Moves the selected block up or down, stepping into and out of nested lists at the edges.</summary>
        public void Move(int direction)
        {
            if (Block == null || Slot != null) return;
            List<Block> list = ListOf(Block);
            int i = list.IndexOf(Block), j = i + direction;
            if (j >= 0 && j < list.Count)
            {
                Block neighbor = list[j];
                Edit(null, () =>
                {
                    list.RemoveAt(i);
                    if (neighbor.Slots.Count == 0) { list.Insert(j, Block); return; }
                    List<Block> inner = (direction > 0 ? neighbor.Slots.First() : neighbor.Slots.Last()).Blocks;
                    inner.Insert(direction > 0 ? 0 : inner.Count, Block);
                });
                return;
            }
            Block parent = Function.AllBlocks().FirstOrDefault(p => p.Slots.Any(s => s.Blocks == list));
            if (parent == null) return;
            int slot = parent.Slots.FindIndex(s => s.Blocks == list) + direction;
            Edit(null, () =>
            {
                list.RemoveAt(i);
                if (slot >= 0 && slot < parent.Slots.Count)
                {
                    List<Block> other = parent.Slots[slot].Blocks;
                    other.Insert(direction > 0 ? 0 : other.Count, Block);
                    return;
                }
                List<Block> outer = ListOf(parent);
                outer.Insert(outer.IndexOf(parent) + (direction > 0 ? 1 : 0), Block);
            });
        }

        public bool CanDrop(Block b, List<Block> target)
        {
            return !b.Slots.Any(s => s.Blocks == target || s.Blocks.Any(c => !CanDrop(c, target)));
        }

        public void MoveTo(Block b, List<Block> target, int index)
        {
            List<Block> source = ListOf(b);
            if (source == null || !CanDrop(b, target)) return;
            int from = source.IndexOf(b);
            if (source == target && (index == from || index == from + 1)) return;
            Edit(null, () =>
            {
                source.RemoveAt(from);
                if (source == target && from < index) index--;
                target.Insert(index, b);
                Block = b;
                Slot = null;
            });
        }

        public void AddBranch(Block b, string kind)
        {
            Edit(null, () =>
            {
                var s = new Slot(kind);
                bool hasElse = b.Slots.Last().Kind == "else";
                b.Slots.Insert(hasElse ? b.Slots.Count - 1 : b.Slots.Count, s);
                Block = b;
                Slot = s;
            });
        }

        // ---- functions

        public void AddFunction(Function f)
        {
            Edit(null, () =>
            {
                Profile.Functions.Add(f);
                Function = f;
                Block = null;
                Slot = null;
            });
        }

        public void DeleteFunction(Function f)
        {
            Edit(null, () =>
            {
                Profile.Functions.Remove(f);
                if (Function == f) { Function = Profile.Main; Block = null; Slot = null; }
            });
        }

        public void DuplicateFunction(Function f)
        {
            Function copy = f.Clone(true);
            copy.Name = Profile.UniqueFunctionName(f.Name);
            AddFunction(copy);
        }

        // ---- names for suggestions

        public List<string> VariableNames()
        {
            var names = Function.Params.Concat(Profile.AllBlocks().SelectMany(b =>
                b.Type == "setvar" ? new[] { b.Get("name") } : b.Type == "for" ? new[] { b.Get("index") } : b.Type == "call" ? new[] { b.Get("result") } : new string[0]));
            if (Profile.AllBlocks().SelectMany(b => b.AllConditions()).Any(c => c.Type == "image")) names = names.Concat(new[] { "match_x", "match_y" });
            return Distinct(names);
        }

        public List<string> TimerNames()
        {
            return Distinct(Profile.AllBlocks().Where(b => b.Type == "timer").Select(b => b.Get("timer"))
                .Concat(Profile.AllBlocks().SelectMany(b => b.AllConditions()).Where(c => c.Type == "elapsed").Select(c => c.Get("timer"))));
        }

        static List<string> Distinct(IEnumerable<string> names)
        {
            return names.Where(n => n != "").Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n).ToList();
        }
    }
}
