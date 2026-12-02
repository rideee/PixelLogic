using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PixelLogic.Core
{
    /// <summary>String key/value store shared by blocks and conditions. Missing keys fall back to the default in <see cref="Specs"/>.</summary>
    public abstract class Node
    {
        public string Id = NewId();
        public string Type;
        public Dictionary<string, string> Props = new Dictionary<string, string>();

        public abstract Spec Spec { get; }

        public string Get(string key)
        {
            string v;
            if (Props.TryGetValue(key, out v)) return v;
            Spec s = Spec;
            Field f = s == null ? null : s.Field(key);
            return f == null ? "" : f.Default;
        }

        public bool GetBool(string key) { return Get(key) == "true"; }

        public static string NewId() { return Guid.NewGuid().ToString("N").Substring(0, 12); }

        protected JsonObject PropsToJson()
        {
            var o = new JsonObject();
            foreach (var kv in Props) o[kv.Key] = Json.StringToScalar(kv.Value);
            return o;
        }

        protected void PropsFromJson(JsonObject o)
        {
            if (o == null) return;
            foreach (var kv in o.Items) Props[kv.Key] = Json.ScalarToString(kv.Value);
        }
    }

    /// <summary>A test that is true or false. Any condition can be negated; "all" / "any" combine child conditions.</summary>
    public class Condition : Node
    {
        public bool Negate;
        public List<Condition> Children = new List<Condition>();

        public Condition(string type) { Type = type; }
        public override Spec Spec { get { return Specs.Condition(Type); } }

        public Condition Set(string key, object value)
        {
            Props[key] = Json.ScalarToString(value);
            return this;
        }

        public Condition Clone(bool newIds)
        {
            return new Condition(Type)
            {
                Id = newIds ? NewId() : Id,
                Negate = Negate,
                Props = new Dictionary<string, string>(Props),
                Children = Children.Select(c => c.Clone(newIds)).ToList()
            };
        }

        public IEnumerable<Condition> All() { return new[] { this }.Concat(Children.SelectMany(c => c.All())); }

        public JsonObject ToJson()
        {
            var o = new JsonObject();
            o["type"] = Type;
            if (Negate) o["not"] = true;
            if (Props.Count > 0) o["props"] = PropsToJson();
            if (Children.Count > 0) o["conditions"] = Children.Select(c => (object)c.ToJson()).ToList();
            return o;
        }

        public static Condition FromJson(JsonObject o)
        {
            var c = new Condition(o.Str("type", "always")) { Negate = o.Bool("not", false) };
            if (c.Spec == null) throw new FormatException("Unknown condition type: " + c.Type);
            c.PropsFromJson(o.Obj("props"));
            c.Children = o.List("conditions").OfType<JsonObject>().Select(FromJson).ToList();
            return c;
        }
    }

    /// <summary>A nested list of blocks inside a block: a loop body or an If / Else If / Else branch.</summary>
    public class Slot
    {
        public string Kind;            // body, if, elseif, else
        public Condition Cond;         // if / elseif only
        public List<Block> Blocks = new List<Block>();

        public Slot(string kind)
        {
            Kind = kind;
            if (kind == "if" || kind == "elseif") Cond = new Condition("image");
        }

        public Slot Clone(bool newIds)
        {
            return new Slot(Kind)
            {
                Cond = Cond == null ? null : Cond.Clone(newIds),
                Blocks = Blocks.Select(b => b.Clone(newIds)).ToList()
            };
        }
    }

    public class Block : Node
    {
        public bool Enabled = true;
        public string Note = "";
        public Condition Cond;         // loops, wait-until and "repeat while" actions
        public List<Slot> Slots = new List<Slot>();

        public override Spec Spec { get { return Specs.Block(Type); } }

        /// <summary>Creates a block with the slots and condition its type needs.</summary>
        public static Block Create(string type)
        {
            var b = new Block { Type = type };
            Spec s = b.Spec;
            if (s == null) throw new FormatException("Unknown block type: " + type);
            if (type == "if") b.Slots.Add(new Slot("if"));
            else if (s.HasBody) b.Slots.Add(new Slot("body"));
            if (s.HasCondition) b.Cond = new Condition(type == "waituntil" ? "image" : "always");
            return b;
        }

        public Block Set(string key, object value)
        {
            Props[key] = Json.ScalarToString(value);
            return this;
        }

        public Block Clone(bool newIds)
        {
            return new Block
            {
                Id = newIds ? NewId() : Id,
                Type = Type,
                Enabled = Enabled,
                Note = Note,
                Props = new Dictionary<string, string>(Props),
                Cond = Cond == null ? null : Cond.Clone(newIds),
                Slots = Slots.Select(s => s.Clone(newIds)).ToList()
            };
        }

        public IEnumerable<Condition> AllConditions()
        {
            IEnumerable<Condition> own = Cond == null ? new Condition[0] : Cond.All();
            return own.Concat(Slots.Where(s => s.Cond != null).SelectMany(s => s.Cond.All()));
        }

        public JsonObject ToJson()
        {
            var o = new JsonObject();
            o["type"] = Type;
            if (!Enabled) o["enabled"] = false;
            if (Note != "") o["note"] = Note;
            if (Props.Count > 0) o["props"] = PropsToJson();
            if (Cond != null) o["condition"] = Cond.ToJson();
            if (Slots.Count > 0)
            {
                var l = new List<object>();
                foreach (Slot s in Slots)
                {
                    var so = new JsonObject();
                    so["kind"] = s.Kind;
                    if (s.Cond != null) so["condition"] = s.Cond.ToJson();
                    so["blocks"] = s.Blocks.Select(b => (object)b.ToJson()).ToList();
                    l.Add(so);
                }
                o["slots"] = l;
            }
            return o;
        }

        public static Block FromJson(JsonObject o)
        {
            Block b = Create(o.Str("type"));
            b.Enabled = o.Bool("enabled", true);
            b.Note = o.Str("note");
            b.PropsFromJson(o.Obj("props"));
            if (b.Cond != null && o.Obj("condition") != null) b.Cond = Condition.FromJson(o.Obj("condition"));
            List<JsonObject> slots = o.List("slots").OfType<JsonObject>().ToList();
            if (b.Slots.Count > 0 && slots.Count > 0)
            {
                string first = b.Slots[0].Kind;
                b.Slots.Clear();
                foreach (JsonObject so in slots)
                {
                    string kind = so.Str("kind", first);
                    bool valid = b.Slots.Count == 0 ? kind == first : first == "if" && (kind == "elseif" || kind == "else");
                    if (!valid) throw new FormatException("Unexpected \"" + kind + "\" branch in a \"" + b.Type + "\" block");
                    var s = new Slot(kind);
                    if (s.Cond != null && so.Obj("condition") != null) s.Cond = Condition.FromJson(so.Obj("condition"));
                    s.Blocks = so.List("blocks").OfType<JsonObject>().Select(FromJson).ToList();
                    b.Slots.Add(s);
                }
            }
            return b;
        }
    }

    public class Function
    {
        public string Id = Node.NewId();
        public string Name = "";
        public string Note = "";
        public List<string> Params = new List<string>();
        public List<Block> Blocks = new List<Block>();

        public Function Clone(bool newIds)
        {
            return new Function
            {
                Id = newIds ? Node.NewId() : Id,
                Name = Name,
                Note = Note,
                Params = new List<string>(Params),
                Blocks = Blocks.Select(b => b.Clone(newIds)).ToList()
            };
        }

        public JsonObject ToJson()
        {
            var o = new JsonObject();
            o["name"] = Name;
            if (Note != "") o["note"] = Note;
            if (Params.Count > 0) o["params"] = Params.Select(p => (object)p).ToList();
            o["blocks"] = Blocks.Select(b => (object)b.ToJson()).ToList();
            return o;
        }

        public static Function FromJson(JsonObject o)
        {
            return new Function
            {
                Name = o.Str("name", "Function"),
                Note = o.Str("note"),
                Params = o.List("params").Select(Json.ScalarToString).ToList(),
                Blocks = o.List("blocks").OfType<JsonObject>().Select(Block.FromJson).ToList()
            };
        }

        public IEnumerable<Block> AllBlocks() { return Walk(Blocks); }

        public static IEnumerable<Block> Walk(IEnumerable<Block> blocks)
        {
            foreach (Block b in blocks)
            {
                yield return b;
                foreach (Slot s in b.Slots)
                    foreach (Block c in Walk(s.Blocks)) yield return c;
            }
        }
    }

    /// <summary>A complete project: the main flow plus reusable functions. Functions[0] is always the main flow.</summary>
    public class Profile
    {
        public const string MainName = "Main";
        const string ProfileFormat = "PixelLogic profile";
        const string FunctionFormat = "PixelLogic functions";

        public string Name = "";
        public bool RepeatMain;
        public List<Function> Functions = new List<Function>();

        public Function Main { get { return Functions[0]; } }

        public static Profile CreateEmpty()
        {
            var p = new Profile();
            p.Functions.Add(new Function { Name = MainName });
            return p;
        }

        public Function Find(string name)
        {
            return Functions.Skip(1).FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        public string UniqueFunctionName(string wanted)
        {
            string name = wanted;
            for (int i = 2; Functions.Any(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)); i++) name = wanted + " " + i;
            return name;
        }

        public Profile Clone()
        {
            return new Profile { Name = Name, RepeatMain = RepeatMain, Functions = Functions.Select(f => f.Clone(false)).ToList() };
        }

        public IEnumerable<Block> AllBlocks() { return Functions.SelectMany(f => f.AllBlocks()); }

        /// <summary>Renames a function and every call to it.</summary>
        public void RenameFunction(Function f, string newName)
        {
            foreach (Block b in AllBlocks())
                if (b.Type == "call" && string.Equals(b.Get("function"), f.Name, StringComparison.OrdinalIgnoreCase)) b.Props["function"] = newName;
            f.Name = newName;
        }

        public string ToJson()
        {
            var o = new JsonObject();
            o["format"] = ProfileFormat;
            o["version"] = 1;
            o["name"] = Name;
            o["repeatMain"] = RepeatMain;
            o["functions"] = Functions.Select(f => (object)f.ToJson()).ToList();
            return Json.Write(o);
        }

        public static Profile FromJson(string text)
        {
            JsonObject o = Json.ParseObject(text);
            if (o.Str("format") != ProfileFormat) throw new FormatException(L.T("This file is not a PixelLogic profile."));
            CheckVersion(o);
            var p = new Profile
            {
                Name = o.Str("name"),
                RepeatMain = o.Bool("repeatMain", false),
                Functions = o.List("functions").OfType<JsonObject>().Select(Function.FromJson).ToList()
            };
            if (p.Functions.Count == 0) p.Functions.Add(new Function());
            p.Main.Name = MainName;
            return p;
        }

        static void CheckVersion(JsonObject o)
        {
            if (o.Int("version", 1) > 1) throw new FormatException(L.T("This file was made by a newer version of PixelLogic."));
        }

        /// <summary>Exports a function together with every function it calls, so the file works on its own.</summary>
        public string ExportFunction(Function f)
        {
            var found = new List<Function> { f };
            for (int i = 0; i < found.Count; i++)
                foreach (Block b in found[i].AllBlocks().Where(x => x.Type == "call"))
                {
                    Function called = Find(b.Get("function"));
                    if (called != null && !found.Contains(called)) found.Add(called);
                }
            var o = new JsonObject();
            o["format"] = FunctionFormat;
            o["version"] = 1;
            o["functions"] = found.Select(x => (object)x.ToJson()).ToList();
            return Json.Write(o);
        }

        /// <summary>Adds functions from an exported file. Names already in use get a number; calls inside the file follow the new names.</summary>
        public List<Function> ImportFunctions(string text)
        {
            JsonObject o = Json.ParseObject(text);
            string format = o.Str("format");
            if (format != FunctionFormat && format != ProfileFormat)
                throw new FormatException(L.T("This file does not contain PixelLogic functions."));
            CheckVersion(o);
            List<Function> added = o.List("functions").OfType<JsonObject>().Select(Function.FromJson).ToList();
            if (format == ProfileFormat) added = added.Skip(1).ToList();
            var renames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Function f in added)
            {
                string name = UniqueFunctionName(f.Name);
                renames[f.Name] = name;
                f.Name = name;
                Functions.Add(f);
            }
            foreach (Block b in added.SelectMany(f => f.AllBlocks()).Where(x => x.Type == "call"))
            {
                string name;
                if (renames.TryGetValue(b.Get("function"), out name)) b.Props["function"] = name;
            }
            return added;
        }

        /// <summary>Writes through a temporary file so a crash never leaves a half-written profile.</summary>
        public static void WriteFile(string path, string text)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text, new System.Text.UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
    }
}
