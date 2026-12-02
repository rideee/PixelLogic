using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using PixelLogic.Core;
using PixelLogic.UI;
using PixelLogic.Windows;

namespace PixelLogic.Tests
{
    /// <summary>Records everything the engine does; the "screen" is a picture in memory.</summary>
    class FakePlatform : IPlatform, IInput, IScreen, IAlerts
    {
        public readonly List<string> Events = new List<string>();
        public readonly List<double> Times = new List<double>();
        public readonly PixelBuffer Picture = new PixelBuffer();
        public int Captures, CursorX = 500, CursorY = 500;
        readonly Stopwatch w = Stopwatch.StartNew();

        public FakePlatform() { Picture.Resize(400, 300); }

        void Add(string s) { lock (Events) { Events.Add(s); Times.Add(w.Elapsed.TotalMilliseconds); } }
        public int Count(string s) { lock (Events) return Events.Count(e => e == s); }

        public IInput Input { get { return this; } }
        public IScreen Screen { get { return this; } }
        public IAlerts Alerts { get { return this; } }
        public void SetPreciseTiming(bool on) { if (on) Native.timeBeginPeriod(1); else Native.timeEndPeriod(1); }

        public void GetCursor(out int x, out int y) { x = CursorX; y = CursorY; }
        public void MoveTo(int x, int y) { CursorX = x; CursorY = y; Add("move " + x + "," + y); }
        public void Button(string b, bool down) { Add(b + (down ? " down" : " up")); }
        public void Scroll(int n, bool h) { Add("scroll " + n + (h ? " h" : "")); }
        public void Key(string k, bool down) { Add(k.ToLower() + (down ? " down" : " up")); }
        public void TypeChar(char c) { Add("type " + c); }
        public bool IsKnownKey(string k) { return KeyNames.ToVk(k) != 0; }

        public void Capture(RectI r, PixelBuffer t)
        {
            Captures++;
            t.Resize(r.W, r.H);
            for (int y = 0; y < r.H; y++)
                for (int x = 0; x < r.W; x++)
                    t.Data[y * r.W + x] = r.X + x < 400 && r.Y + y < 300 && r.X + x >= 0 && r.Y + y >= 0 ? Picture.Data[(r.Y + y) * 400 + r.X + x] : 0;
        }
        public RectI VirtualBounds { get { return new RectI(0, 0, 400, 300); } }
        public RectI MonitorAt(int x, int y) { return new RectI(0, 0, 1000, 800); }
        public PixelBuffer DecodeImage(string s) { return new WinScreen().DecodeImage(s); }
        public string ActiveWindowTitle() { return "Notepad"; }
        public void Play(string s, string f, int v, int t) { Add("sound " + s); }
        public void StopSound() { }
        public void Notify(string t) { Add("notify " + t); }
    }

    static class Program
    {
        static int passed, failed;
        static string root;

        static void Check(string name, bool ok, object detail = null)
        {
            if (ok) { passed++; return; }
            failed++;
            Console.WriteLine("FAILED: " + name + (detail == null ? "" : "  [" + detail + "]"));
        }

        static void Throws(string name, Action a)
        {
            try { a(); }
            catch (FormatException) { passed++; return; }
            Check(name, false, "no FormatException");
        }

        [STAThread]
        static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            root = args[0];
            if (args.Length > 1) return DevTools.Run(args);
            TestJson();
            TestExpressions();
            TestModel();
            TestMatcher();
            TestControlFlow();
            TestActions();
            TestPauseAndStop();
            TestKeys();
            TestTranslations();
            TestExampleFile();
            Console.WriteLine(passed + " passed, " + failed + " failed");
            return failed == 0 ? 0 : 1;
        }

        // ---- helpers

        static Block B(string type, params object[] props)
        {
            Block b = Block.Create(type);
            for (int i = 0; i < props.Length; i += 2) b.Set((string)props[i], props[i + 1]);
            return b;
        }

        static Block With(Block b, params Block[] body) { b.Slots[0].Blocks.AddRange(body); return b; }
        static Condition Var(string left, string op, object right) { return new Condition("var").Set("left", left).Set("op", op).Set("right", right); }
        static Block Cond(Block b, Condition c) { b.Cond = c; return b; }

        class Run
        {
            public FakePlatform Os = new FakePlatform();
            public Engine Engine;
            public List<LogEntry> Log = new List<LogEntry>();
            public Profile Profile = Profile.CreateEmpty();
            public EngineOptions Options = new EngineOptions { ScanInterval = 20 };
            public double Ms;

            public Run(params Block[] blocks)
            {
                Profile.Main.Blocks.AddRange(blocks);
                Engine = new Engine(Os);
                Engine.Logged += e => { lock (Log) Log.Add(e); };
            }

            public Run Start() { Engine.Start(Profile, Options); return this; }

            public Run Finish(int timeout = 5000)
            {
                var w = Stopwatch.StartNew();
                if (!Engine.IsActive) Start();
                if (!Engine.Join(timeout)) { Check("run finishes in time", false, Engine.CurrentText); Engine.Stop(); Engine.Join(1000); }
                Ms = w.Elapsed.TotalMilliseconds;
                return this;
            }

            public double V(string name)
            {
                double v;
                return Engine.SnapshotVariables().TryGetValue(name, out v) ? v : double.NaN;
            }

            public bool HasLog(LogLevel l, string part) { lock (Log) return Log.Any(e => e.Level == l && e.Text.Contains(part)); }
        }

        // ---- tests

        static void TestJson()
        {
            string text = "quote \" slash \\ line\n tab\t ą 😀 \u0001";
            var o = new JsonObject();
            o["s"] = text; o["n"] = 1.5; o["b"] = true; o["l"] = new List<object> { "x", 2.0 };
            JsonObject r = Json.ParseObject(Json.Write(o));
            Check("json string", r.Str("s") == text);
            Check("json number", r.Num("n", 0) == 1.5 && r.Bool("b", false) && r.List("l").Count == 2);
            foreach (string bad in new[] { "", "{", "[1,]", "{\"a\":1", "{\"a\" 1}", "\"\\u12\"", "1 2", "{a:1}", new string('[', 5000) })
                Throws("json rejects " + (bad.Length > 10 ? "deep nesting" : bad), () => Json.Parse(bad));
            foreach (string s in new[] { "007", "1e5", "1.0", "true", "", "12", "-3.5", "+1", " 1", "NaN", "Infinity" })
            {
                var p = new JsonObject();
                p["v"] = Json.StringToScalar(s);
                Check("scalar round trip " + s, Json.ParseObject(Json.Write(p)).Str("v") == s);
            }
        }

        static void TestExpressions()
        {
            Func<string, double> e = s => Expression.Eval(s, n => n == "hp" ? 40 : 0, (a, b) => b);
            Check("numbers", e("12") == 12 && e("-1.5") == -1.5 && e("") == 0);
            Check("arithmetic", e("2 + 3 * 4") == 14 && e("(2+3)*4") == 20 && e("10 - 3 - 2") == 5 && e("7 % 4") == 3 && e("-(hp - 10)") == -30);
            Check("variables", e("hp / 2") == 20 && e("true") == 1 && e("random(1, 6)") == 6 && e("5 / 0") == 0);
            foreach (string bad in new[] { "2 +", "(1", "1 2", "a b", "#", "random(1)", "1..2", new string('(', 5000), new string('-', 5000) + "1", "NaN" })
                if (bad != "NaN") Check("rejects " + (bad.Length > 10 ? "deep" : bad), Expression.Validate(bad) != null);
            Check("names", Expression.IsName("a_1") && Expression.IsName("życie") && !Expression.IsName("1a") && !Expression.IsName("a b") && !Expression.IsName("true"));
        }

        static void TestModel()
        {
            foreach (Spec s in Specs.Blocks)
            {
                Block b = Block.Create(s.Type);
                b.Note = "n"; b.Enabled = false;
                foreach (Field f in s.Fields) b.Props[f.Key] = f.Kind == FieldKind.Choice ? f.Choices[2] : "7";
                foreach (Slot slot in b.Slots) slot.Blocks.Add(Block.Create("sleep"));
                Check("block round trip " + s.Type, Json.Write(Block.FromJson(Json.ParseObject(Json.Write(b.ToJson()))).ToJson()) == Json.Write(b.ToJson()));
                Check("clone " + s.Type, Json.Write(b.Clone(true).ToJson()) == Json.Write(b.ToJson()) && b.Clone(true).Id != b.Id && b.Clone(false).Id == b.Id);
                Check("describe " + s.Type, Describe.Block(Block.Create(s.Type)).Length > 1);
            }
            foreach (Spec s in Specs.Conditions)
            {
                var c = new Condition(s.Type) { Negate = true };
                c.Children.Add(new Condition("chance"));
                Check("condition round trip " + s.Type, Json.Write(Condition.FromJson(Json.ParseObject(Json.Write(c.ToJson()))).ToJson()) == Json.Write(c.ToJson()));
                Check("describe condition " + s.Type, Describe.Condition(c).Length > 1);
            }

            Profile p = Examples.Practice();
            Check("profile round trip", Profile.FromJson(p.ToJson()).ToJson() == p.ToJson());
            string export = p.ExportFunction(p.Functions[1]);
            List<Function> added = p.ImportFunctions(export);
            Check("import renames", added.Count == 1 && added[0].Name == p.Functions[1].Name + " 2");
            var nested = new Function { Name = "Outer" };
            nested.Blocks.Add(B("call", "function", p.Functions[1].Name));
            p.Functions.Add(nested);
            Profile q = Profile.CreateEmpty();
            Check("export includes called functions", q.ImportFunctions(p.ExportFunction(nested)).Count == 2);
            p.RenameFunction(p.Functions[1], "X");
            Check("rename follows calls", nested.Blocks[0].Get("function") == "X");
            foreach (string bad in new[] { "{}", "[]", "{\"format\":\"PixelLogic profile\",\"functions\":[{\"blocks\":[{\"type\":\"nope\"}]}]}",
                "{\"format\":\"PixelLogic profile\",\"version\":2}", "{\"format\":\"PixelLogic profile\",\"functions\":[{\"blocks\":[{\"type\":\"while\",\"slots\":[{\"kind\":\"else\"}]}]}]}" })
                Throws("bad profile", () => Profile.FromJson(bad));

            // moving blocks around in the editor never loses or duplicates one, and undo restores everything
            var ed = new Editor(new AppSettings());
            ed.Load(Examples.Practice(), null);
            string before = ed.Profile.ToJson();
            int count = ed.Function.AllBlocks().Count();
            var rnd = new Random(5);
            for (int i = 0; i < 400; i++)
            {
                List<Block> all = ed.Function.AllBlocks().ToList();
                ed.Select(ed.Function, all[rnd.Next(all.Count)], null);
                if (i % 2 == 0) ed.Move(rnd.Next(2) * 2 - 1);
                else
                {
                    var lists = all.SelectMany(b => b.Slots).Select(s => s.Blocks).Concat(new[] { ed.Function.Blocks }).ToList();
                    List<Block> target = lists[rnd.Next(lists.Count)];
                    ed.MoveTo(ed.Block, target, rnd.Next(target.Count + 1));
                }
            }
            Check("editor keeps all blocks", ed.Function.AllBlocks().Select(b => b.Id).Distinct().Count() == count && ed.Function.AllBlocks().Count() == count);
            ed.Load(Profile.FromJson(before), null);
            string start = ed.Profile.ToJson();
            ed.Add("if"); ed.AddBranch(ed.Block, "else"); ed.Add("sleep"); ed.Duplicate(); ed.Copy(); ed.Paste(); ed.ToggleEnabled(ed.Block); ed.Delete();
            string end = ed.Profile.ToJson();
            int undone = 0;
            while (ed.CanUndo) { ed.Undo(); undone++; }
            Check("undo", ed.Profile.ToJson() == start && undone == 7, undone);
            while (ed.CanRedo) ed.Redo();
            Check("redo", ed.Profile.ToJson() == end);
        }

        static PixelBuffer Noise(int w, int h, int seed)
        {
            var b = new PixelBuffer();
            b.Resize(w, h);
            var r = new Random(seed);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    // blocks of 3 px plus fine noise: closer to real screen content than pure noise
                    int v = (int)(Math.Abs(Math.Sin((x / 3) * 12.9898 + (y / 3) * 78.233 + seed) * 43758.5453) % 1 * 200) + r.Next(40);
                    b.Data[y * w + x] = v << 16 | (255 - v) << 8 | v / 2;
                }
            return b;
        }

        static PixelBuffer Crop(PixelBuffer s, int x0, int y0, int w, int h)
        {
            var b = new PixelBuffer();
            b.Resize(w, h);
            for (int y = 0; y < h; y++) Array.Copy(s.Data, (y0 + y) * s.Width + x0, b.Data, y * w, w);
            return b;
        }

        static void TestMatcher()
        {
            PixelBuffer a = Noise(60, 40, 1), c = Crop(a, 0, 0, 60, 40);
            Check("identical", ImageMatcher.Pixels(a, c, 0) == 100 && ImageMatcher.Rmse(a, c) == 100);
            for (int i = 0; i < 60 * 10; i++) c.Data[i] = ~c.Data[i] & 0xFFFFFF;
            Check("a quarter changed = 75%", Math.Abs(ImageMatcher.Pixels(a, c, 20) - 75) < 3, ImageMatcher.Pixels(a, c, 20));
            var black = new PixelBuffer(); black.Resize(5, 5);
            var white = new PixelBuffer(); white.Resize(5, 5);
            for (int i = 0; i < 25; i++) white.Data[i] = 0xFFFFFF;
            Check("opposite = 0%", ImageMatcher.Rmse(black, white) == 0 && ImageMatcher.Pixels(black, white, 100) == 0);
            Check("alpha is ignored", Engine.ColorsMatch(unchecked((int)0xFF102030), 0x102030, 0));

            int found = 0;
            var rnd = new Random(3);
            for (int i = 0; i < 30; i++)
            {
                PixelBuffer screen = Noise(160, 120, i);
                int w = rnd.Next(6, 60), h = rnd.Next(6, 50), x = rnd.Next(160 - w), y = rnd.Next(120 - h);
                MatchResult m = ImageMatcher.Template(screen, Crop(screen, x, y, w, h));
                if (m.X == x && m.Y == y && m.Similarity > 99.9) found++;
            }
            Check("template search finds shifted images", found >= 29, found + "/30");
            Check("template search rejects other content", ImageMatcher.Template(Noise(100, 100, 1), Noise(30, 30, 99)).Similarity < 75, ImageMatcher.Template(Noise(100, 100, 1), Noise(30, 30, 99)).Similarity);
            var sw = Stopwatch.StartNew();
            ImageMatcher.Template(Noise(400, 300, 1), Noise(64, 64, 2));
            Check("template search is fast", sw.ElapsedMilliseconds < 400, sw.ElapsedMilliseconds + " ms");
        }

        static Condition ImageCond(FakePlatform os, int x, int y, int w, int h)
        {
            using (var b = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            {
                for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) b.SetPixel(i, j, Color.FromArgb(os.Picture.Data[(y + j) * 400 + x + i] | unchecked((int)0xFF000000)));
                return new Condition("image").Set("x", x).Set("y", y).Set("w", w).Set("h", h).Set("image", WinScreen.ToBase64Png(b));
            }
        }

        static void TestControlFlow()
        {
            Func<string, object, Block> add = (n, v) => B("setvar", "name", n, "op", "add", "value", v);

            // for + continue + break
            Block skip = With(B("if"), B("continue")); skip.Slots[0].Cond = Var("i", "=", 2);
            Block leave = With(B("if"), B("break")); leave.Slots[0].Cond = Var("i", ">", 4);
            Run r = new Run(With(B("for", "count", 10, "index", "i"), skip, leave, add("sum", "i"))).Finish();
            Check("for, break, continue", r.V("sum") == 1 + 3 + 4 && r.Engine.State == RunState.Idle, r.V("sum"));

            // while / do-while
            r = new Run(With(Cond(B("while", "delay", 0), Var("n", "<", 5)), add("n", 1)), With(Cond(B("dowhile", "delay", 0), Var("n", "<", 0)), add("m", 1))).Finish();
            Check("while and do-while", r.V("n") == 5 && r.V("m") == 1);

            // safety limits
            r = new Run(With(Cond(B("while", "maxIterations", 25, "delay", 0), new Condition("always")), add("n", 1)), add("after", 1)).Finish();
            Check("iteration limit", r.V("n") == 25 && r.V("after") == 1 && r.HasLog(LogLevel.Warning, "25"), r.V("n"));
            r = new Run(With(Cond(B("while", "timeoutSec", 0.2, "onLimit", "stop"), new Condition("always")), add("n", 1)), add("after", 1)).Finish();
            Check("time limit stops the run", r.Engine.State == RunState.Stopped && double.IsNaN(r.V("after")) && r.Ms < 600, r.Ms);
            r = new Run(With(Cond(B("while", "delay", 0), new Condition("always")), add("n", 1)));
            r.Options.MaxIterations = 40;
            Check("default limit from settings", r.Finish().V("n") == 40);

            // if / else if / else, AND / OR / NOT
            Block f = With(B("if"), add("a", 1)); f.Slots[0].Cond = Var("x", "=", 1);
            f.Slots.Add(new Slot("elseif")); f.Slots[1].Cond = new Condition("all") { Children = { Var("x", "=", 0), new Condition("window").Set("title", "note") } };
            f.Slots[1].Blocks.Add(add("b", 1));
            f.Slots.Add(new Slot("else")); f.Slots[2].Blocks.Add(add("c", 1));
            r = new Run(f).Finish();
            Check("else if", double.IsNaN(r.V("a")) && r.V("b") == 1 && double.IsNaN(r.V("c")));
            f.Slots[1].Cond.Negate = true;
            Check("else", new Run(f).Finish().V("c") == 1);
            f.Slots[1].Cond = new Condition("any") { Children = { Var("x", ">", 5), Var("x", "<=", 0) } };
            Check("any", new Run(f).Finish().V("b") == 1);

            // functions: parameters are local, return value, recursion guard
            r = new Run(B("call", "function", "f", "arg:p", 20, "result", "out"), add("main", 1));
            var fn = new Function { Name = "f", Params = { "p" } };
            fn.Blocks.AddRange(new[] { B("setvar", "name", "p", "op", "add", "value", 1), With(B("for", "count", 5), B("return", "value", "p * 2")), add("never", 1) });
            r.Profile.Functions.Add(fn);
            r.Finish();
            Check("function call", r.V("out") == 42 && double.IsNaN(r.V("p")) && double.IsNaN(r.V("never")) && r.V("main") == 1, r.V("out"));
            fn.Blocks.Insert(0, B("call", "function", "F"));
            r = new Run(B("call", "function", "f")); r.Profile.Functions.Add(fn);
            Check("endless recursion is stopped", r.Finish().HasLog(LogLevel.Error, "deeply"));
            Check("missing function", new Run(B("call", "function", "zzz")).Finish().HasLog(LogLevel.Error, "zzz"));

            // disabled blocks, empty run, stop block
            Block off = add("n", 1); off.Enabled = false;
            Check("disabled block", double.IsNaN(new Run(off, add("k", 1)).Finish().V("n")));
            Check("empty run", new Run().Finish().HasLog(LogLevel.Warning, "nothing"));
            r = new Run(B("stop"), add("n", 1)).Finish();
            Check("stop block", r.Engine.State == RunState.Stopped && double.IsNaN(r.V("n")));

            // cooldown and timers
            r = new Run(B("timer", "timer", "t"), With(Cond(B("while", "delay", 5), new Condition("elapsed").Set("timer", "t").Set("op", "<").Set("seconds", 0.5)), With(B("every", "seconds", 0.1), add("n", 1)))).Finish();
            Check("every X seconds", r.V("n") >= 4 && r.V("n") <= 6 && r.Ms > 450 && r.Ms < 900, r.V("n") + " in " + r.Ms);
            r = new Run(Cond(B("waituntil", "timeoutSec", 0.2), Var("x", "=", 1)), add("n", 1)).Finish();
            Check("wait until gives up", r.V("n") == 1 && r.Ms > 180 && r.Ms < 600, r.Ms);

            // image conditions
            r = new Run(With(B("if"), add("yes", 1)), With(B("if"), add("no", 1)), With(B("if"), add("none", 1)), With(B("if"), add("pix", 1)), With(B("if"), add("near", 1)));
            PixelBuffer noise = Noise(400, 300, 7);
            Array.Copy(noise.Data, r.Os.Picture.Data, 400 * 300);
            List<Block> m = r.Profile.Main.Blocks;
            m[0].Slots[0].Cond = ImageCond(r.Os, 50, 60, 40, 30);
            m[1].Slots[0].Cond = m[0].Slots[0].Cond.Clone(true); m[1].Slots[0].Cond.Negate = true;
            m[2].Slots[0].Cond = new Condition("image") { Negate = true };
            m[3].Slots[0].Cond = new Condition("pixel").Set("x", 5).Set("y", 5).Set("color", "#" + (r.Os.Picture.Data[5 * 400 + 5] & 0xFFFFFF).ToString("X6"));
            m[4].Slots[0].Cond = m[0].Slots[0].Cond.Clone(true).Set("x", 70).Set("y", 75).Set("algorithm", "template");
            r.Finish();
            Check("image matches", r.V("yes") == 1 && double.IsNaN(r.V("no")) && r.V("pix") == 1);
            Check("NOT with an unselected image never fires", double.IsNaN(r.V("none")) && r.HasLog(LogLevel.Error, "region"));
            Check("moved image is found", r.V("near") == 1 && r.V("match_x") == 70 && r.V("match_y") == 75, r.V("match_x") + "," + r.V("match_y"));
            for (int i = 0; i < 400 * 300; i++) r.Os.Picture.Data[i] = 0;
            Check("If NOT image", r.Finish().V("no") == 1 && double.IsNaN(r.V("yes")));

            // the scan interval limits screen captures even in a tight loop
            r = new Run(With(Cond(B("while", "delay", 0, "timeoutSec", 1), new Condition("image"))));
            r.Profile.Main.Blocks[0].Cond = ImageCond(r.Os, 0, 0, 20, 20);
            r.Options.ScanInterval = 100;
            TimeSpan cpu = Process.GetCurrentProcess().TotalProcessorTime;
            r.Finish();
            double used = (Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds;
            Check("scan interval", r.Os.Captures >= 8 && r.Os.Captures <= 12, r.Os.Captures);
            Check("low processor use while scanning", used < 150, used + " ms of 1000");
            cpu = Process.GetCurrentProcess().TotalProcessorTime;
            new Run(With(Cond(B("while", "delay", 0, "timeoutSec", 1, "maxIterations", 0), new Condition("always")))).Finish();
            used = (Process.GetCurrentProcess().TotalProcessorTime - cpu).TotalMilliseconds;
            Check("an empty endless loop does not hog a core", used < 400, used + " ms of 1000");
        }

        static void TestActions()
        {
            Run r = new Run(B("click", "x", 100, "y", 200, "button", "right", "kind", "double")).Finish();
            Check("double right click", r.Os.Count("move 100,200") == 1 && r.Os.Count("right down") == 2 && r.Os.Count("right up") == 2);

            // rate: 20 clicks at 20 per second take 0.95 s
            r = new Run(B("click", "x", 1, "y", 1, "repeat", "times", "count", 20, "unit", "cps", "interval", 20, "jitter", 10)).Finish();
            Check("click rate", r.Os.Count("left down") == 20 && r.Ms > 850 && r.Ms < 1150, r.Ms);
            List<double> t = r.Os.Times.Where((x, i) => r.Os.Events[i] == "left down").ToList();
            List<double> gaps = t.Skip(1).Select((x, i) => x - t[i]).ToList();
            Check("timing variance", gaps.Min() > 30 && gaps.Max() < 75 && gaps.Max() - gaps.Min() > 4, gaps.Min() + ".." + gaps.Max());
            Check("very fast clicking works", new Run(B("click", "pos", "cursor", "repeat", "times", "count", 100, "unit", "cps", "interval", 200)).Finish().Ms < 900);

            // scatter stays in the area and on the monitor
            foreach (string mode in new[] { "rect", "radius" })
            {
                r = new Run(B("click", "x", 5, "y", 300, "repeat", "times", "count", 200, "interval", 1, "hold", 0, "settle", 0, "scatter", mode, "dx", 20, "dy", 8, "radius", 20)).Finish();
                List<int[]> p = r.Os.Events.Where(e => e.StartsWith("move")).Select(e => e.Substring(5).Split(',').Select(int.Parse).ToArray()).ToList();
                int dy = mode == "rect" ? 8 : 20;
                Check("scatter " + mode, p.Count == 200 && p.All(q => q[0] >= 0 && q[0] <= 25 && Math.Abs(q[1] - 300) <= dy) && p.Select(q => q[0]).Distinct().Count() > 10 && p.Any(q => q[0] == 0));
            }
            r = new Run(B("click", "pos", "cursor", "repeat", "times", "count", 100, "interval", 1, "scatter", "rect", "dx", 3, "dy", 3)).Finish();
            Check("scatter around the cursor does not drift", Math.Abs(r.Os.CursorX - 500) <= 3 && Math.Abs(r.Os.CursorY - 500) <= 3);

            // repeat while a condition holds
            r = new Run(B("click", "x", 1, "y", 1, "repeat", "while", "interval", 20));
            r.Profile.Main.Blocks[0].Cond = new Condition("elapsed").Set("op", "<").Set("seconds", 0.3);
            r.Finish();
            Check("repeat while", r.Os.Count("left down") >= 10 && r.Os.Count("left down") <= 18, r.Os.Count("left down"));

            r = new Run(B("key", "keys", "Ctrl+Shift+S", "repeat", "times", "count", 2, "interval", 30)).Finish();
            Check("shortcut order", string.Join(" ", r.Os.Events.Take(6)) == "ctrl down shift down s down s up shift up ctrl up" && r.Os.Events.Count == 12, string.Join(" ", r.Os.Events));
            Check("unknown key", new Run(B("key", "keys", "Ctrl+Foo")).Finish().HasLog(LogLevel.Error, "Foo"));
            r = new Run(B("setvar", "name", "n", "value", 2.5), B("type", "text", "a{n}{x y}", "interval", 0), B("scroll", "direction", "up", "notches", 2, "pos", "cursor"),
                B("drag", "x", 1, "y", 2, "x2", 30, "y2", 40, "duration", 50), B("setvar", "name", "flag", "op", "toggle")).Finish();
            Check("type with variable", string.Concat(r.Os.Events.Where(e => e.StartsWith("type ")).Select(e => e.Substring(5))) == "a2.5{x y}");
            Check("scroll, drag, toggle", r.Os.Count("scroll 2") == 1 && r.Os.CursorX == 30 && r.Os.CursorY == 40 && r.Os.Events.Last() == "left up" && r.V("flag") == 1);
        }

        static void TestPauseAndStop()
        {
            // a held key is released on stop, even in the middle of a long wait
            Run r = new Run(B("key", "keys", "W", "kind", "press"), B("click", "kind", "press", "pos", "cursor"), B("sleep", "ms", 60000)).Start();
            Thread.Sleep(150);
            var w = Stopwatch.StartNew();
            r.Engine.Stop();
            r.Engine.Join(2000);
            Check("emergency stop is immediate", w.ElapsedMilliseconds < 100 && r.Engine.State == RunState.Stopped, w.ElapsedMilliseconds + " ms");
            Check("held input is released", r.Os.Count("w up") == 1 && r.Os.Count("left up") == 1);

            // pause freezes time, releases held keys and restores them
            r = new Run(B("key", "keys", "W", "kind", "press"), B("sleep", "ms", 300), B("setvar", "name", "done", "value", 1)).Start();
            Thread.Sleep(100);
            r.Engine.Pause();
            Thread.Sleep(500);
            Check("pause holds the run", r.Engine.State == RunState.Paused && double.IsNaN(r.V("done")) && r.Os.Count("w up") == 1);
            r.Engine.Resume();
            Thread.Sleep(80);
            Check("pause does not use up waiting time", double.IsNaN(r.V("done")) && r.Os.Count("w down") == 2);
            r.Finish();
            Check("resume finishes", r.V("done") == 1 && r.Engine.State == RunState.Idle && r.Os.Count("w up") == 2);

            // alert with auto-pause, then stop while paused
            r = new Run(B("alert", "sound", "chime", "message", "hey", "pause", true), B("setvar", "name", "n", "value", 1)).Start();
            Thread.Sleep(150);
            Check("alert pauses", r.Engine.State == RunState.Paused && r.Os.Count("sound chime") == 1 && r.Os.Count("notify hey") == 1);
            r.Engine.Stop();
            r.Engine.Join(1000);
            Check("stop while paused", r.Engine.State == RunState.Stopped && double.IsNaN(r.V("n")));

            // repeated main flow runs until stopped; many quick start / stop cycles stay consistent
            r = new Run(B("setvar", "name", "n", "op", "add", "value", 1));
            r.Profile.RepeatMain = true;
            r.Start();
            Thread.Sleep(200);
            Check("main repeats", r.V("n") > 5 && r.Engine.State == RunState.Running);
            Check("second start is refused", !r.Engine.Start(r.Profile, r.Options));
            r.Engine.Stop(); r.Engine.Join(1000);
            var rnd = new Random(1);
            bool ok = true;
            for (int i = 0; i < 60; i++)
            {
                ok &= r.Engine.Start(r.Profile, r.Options);
                if (rnd.Next(2) == 0) r.Engine.Pause();
                if (rnd.Next(2) == 0) Thread.Sleep(rnd.Next(4));
                if (rnd.Next(2) == 0) r.Engine.Resume();
                r.Engine.Stop();
                ok &= r.Engine.Join(1000) && r.Engine.State == RunState.Stopped;
            }
            Check("quick start / stop cycles", ok);
        }

        static void TestKeys()
        {
            Check("split", Engine.SplitKeys("Ctrl++").SequenceEqual(new[] { "Ctrl", "Plus" }) && Engine.SplitKeys("+")[0] == "Plus" && Engine.SplitKeys(" Alt + 1 ").Count == 2 && Engine.SplitKeys("").Count == 0);
            uint m, v;
            Check("hotkey parse", HotkeyManager.Parse("Ctrl+Alt+F6", out m, out v) == null && m == 3 && v == 0x75);
            Check("hotkey rejects", HotkeyManager.Parse("Ctrl", out m, out v) != null && HotkeyManager.Parse("A+B", out m, out v) != null && HotkeyManager.Parse("Foo", out m, out v) != null);
            Check("wav header", WinAlerts.Synthesize("chime", 1, 2).Take(4).SequenceEqual(Encoding.ASCII.GetBytes("RIFF")));
        }

        /// <summary>Every text passed to L.T / L.F and every label in Specs must have a Polish translation with the same placeholders.</summary>
        public static SortedSet<string> UiTexts()
        {
            var texts = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string file in Directory.GetFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
            {
                string s = File.ReadAllText(file);
                foreach (Match m in Regex.Matches(s, @"\bL\.[TF]\(|\bNote\((?=B|c|e)"))
                {
                    // read string literals up to the end of the first argument (for Note: the last argument)
                    int depth = 1, i = m.Index + m.Length;
                    bool note = m.Value.StartsWith("Note");
                    string last = null;
                    for (; depth > 0 && i < s.Length; i++)
                    {
                        if (s[i] == '(' || s[i] == '[' || s[i] == '{') depth++;
                        else if (s[i] == ')' || s[i] == ']' || s[i] == '}') depth--;
                        else if (s[i] == ',' && depth == 1 && !note) break;
                        else if (s[i] == '"')
                        {
                            int from = ++i;
                            while (s[i] != '"') i += s[i] == '\\' ? 2 : 1;
                            last = Regex.Unescape(s.Substring(from, i - from));
                            bool compared = Regex.IsMatch(s.Substring(0, from - 1), @"==\s*$");
                            if (depth == 1 && !note && !compared) texts.Add(last);
                        }
                    }
                    if (note && last != null && file.EndsWith("PracticeArena.cs")) texts.Add(last);
                }
            }
            foreach (Spec s in Specs.Blocks.Concat(Specs.Conditions))
            {
                texts.Add(s.Name);
                texts.Add(s.Help);
                if (s.Category != null) texts.Add(s.Category);
                foreach (Field f in s.Fields)
                {
                    texts.Add(f.Label);
                    texts.Add(f.Hint);
                    texts.Add(f.Section);
                    if (f.Unit.Length > 2 && f.Unit != "0-255" && f.Unit != "± ms") texts.Add(f.Unit);
                    if (f.Choices != null) for (int i = 1; i < f.Choices.Length; i += 2) texts.Add(f.Choices[i]);
                }
            }
            foreach (string button in new[] { "left", "right", "middle" })
                foreach (string kind in new[] { "single", "double", "press", "release" }) texts.Add(button + " " + kind);
            texts.RemoveWhere(t => t.Trim().Length < 2);
            return texts;
        }

        static void TestTranslations()
        {
            Dictionary<string, string> pl = L.Parse(File.ReadAllText(Path.Combine(root, @"src\App\pl.txt")));
            Dictionary<string, string> en = L.Parse(File.ReadAllText(Path.Combine(root, @"src\App\en.txt")));
            SortedSet<string> texts = UiTexts();
            foreach (string t in texts)
            {
                string v;
                bool ok = pl.TryGetValue(t, out v);
                Check("Polish translation: " + t.Replace("\n", "\\n"), ok);
                if (ok) Check("placeholders: " + t, Enumerable.Range(0, 5).All(i => t.Contains("{" + i + "}") == v.Contains("{" + i + "}")));
            }
            foreach (string t in pl.Keys.Where(k => !texts.Contains(k))) Check("unused translation: " + t, false);
            foreach (string t in texts.Where(x => Regex.IsMatch(x, "^(left|right|middle) ")))  Check("English name of " + t, en.ContainsKey(t));
        }

        static void TestExampleFile()
        {
            string path = Path.Combine(root, @"examples\practice-heal-and-click.json");
            Check("example file is current", File.Exists(path) && Profile.FromJson(File.ReadAllText(path)).ToJson() == Examples.Practice().ToJson(), "run DevTools export");
        }
    }
}
