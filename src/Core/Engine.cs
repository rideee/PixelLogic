using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace PixelLogic.Core
{
    public enum RunState { Idle, Running, Paused, Stopped }
    public enum LogLevel { Step, Info, Warning, Error }

    public class LogEntry
    {
        public DateTime Time;
        public LogLevel Level;
        public string Text;
    }

    public class EngineOptions
    {
        public int ScanInterval = 150;             // ms between two looks at the same screen region
        public double MaxIterations = 10000;       // default guard of While / Do-While loops, 0 = unlimited
        public double TimeoutSec = 3600;
        public bool LogSteps = true;
    }

    /// <summary>
    /// Interprets a profile on its own background thread. All waiting goes through <see cref="Wait"/>, which sleeps on
    /// an event: no busy loops, and Pause or Stop take effect at once even in the middle of a long wait.
    /// </summary>
    public class Engine
    {
        enum Flow { Next, Break, Continue, Return }

        class StopRun : Exception
        {
            public StopRun(string reason) : base(reason) { }
        }

        const int MaxCallDepth = 50;

        readonly IPlatform os;
        readonly object sync = new object();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly Stopwatch clock = new Stopwatch();     // stands still while paused
        readonly Random rnd = new Random();

        Thread thread;
        volatile RunState state = RunState.Idle;
        volatile bool stopRequested;
        volatile string currentBlock = "";
        volatile string currentText = "";

        // run data, touched only by the engine thread unless noted
        Profile profile;
        EngineOptions options = new EngineOptions();
        readonly Dictionary<string, double> globals = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);   // lock(globals)
        Dictionary<string, double> locals;
        readonly Dictionary<string, double> timers = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, double> nextRun = new Dictionary<string, double>();
        readonly Dictionary<string, double> lastScan = new Dictionary<string, double>();
        readonly Dictionary<string, ImageProbe> probes = new Dictionary<string, ImageProbe>();
        readonly HashSet<string> reported = new HashSet<string>();
        readonly List<KeyValuePair<bool, string>> held = new List<KeyValuePair<bool, string>>();   // true = key, false = mouse button
        double returnValue;
        int callDepth;
        int stepsSinceWait;
        double stepWindowStart;
        int stepWindowCount;

        public Engine(IPlatform platform) { os = platform; }

        public event Action<RunState> StateChanged;     // raised on the thread that caused the change
        public event Action<LogEntry> Logged;

        public RunState State { get { return state; } }
        public bool IsActive { get { return state == RunState.Running || state == RunState.Paused; } }
        public string CurrentBlock { get { return currentBlock; } }
        public string CurrentText { get { return currentText; } }

        // ------------------------------------------------------------ control, callable from any thread

        /// <summary>Starts a run. Pass blocks to test only a part of the profile, or null for the main flow.</summary>
        public bool Start(Profile source, EngineOptions opt, List<Block> only = null)
        {
            lock (sync)
            {
                if (IsActive || (thread != null && thread.IsAlive)) return false;
                profile = source.Clone();
                options = opt;
                bool repeat = only == null && profile.RepeatMain;
                List<Block> blocks = (only ?? profile.Main.Blocks).Select(b => b.Clone(false)).ToList();
                stopRequested = false;
                wake.Reset();
                thread = new Thread(() => Run(blocks, repeat), 8 * 1024 * 1024) { IsBackground = true, Name = "PixelLogic engine" };
                state = RunState.Running;
            }
            RaiseState();
            thread.Start();
            return true;
        }

        public void Pause()
        {
            lock (sync)
            {
                if (state != RunState.Running) return;
                state = RunState.Paused;
                clock.Stop();
            }
            wake.Set();
            Log(LogLevel.Info, L.T("Paused"));
            RaiseState();
        }

        public void Resume()
        {
            lock (sync)
            {
                if (state != RunState.Paused || stopRequested) return;
                state = RunState.Running;
                clock.Start();
            }
            wake.Set();
            Log(LogLevel.Info, L.T("Resumed"));
            RaiseState();
        }

        /// <summary>Halts everything: loops, functions, held keys and sounds.</summary>
        public void Stop()
        {
            if (!IsActive) { os.Alerts.StopSound(); return; }
            stopRequested = true;
            wake.Set();
            os.Alerts.StopSound();
        }

        /// <summary>Blocks until the engine thread has ended (used when the program exits).</summary>
        public bool Join(int ms)
        {
            Thread t = thread;
            return t == null || t.Join(ms);
        }

        public Dictionary<string, double> SnapshotVariables()
        {
            lock (globals) return new Dictionary<string, double>(globals);
        }

        public void Log(LogLevel level, string text)
        {
            Action<LogEntry> h = Logged;
            if (h != null) h(new LogEntry { Time = DateTime.Now, Level = level, Text = text });
        }

        void RaiseState()
        {
            Action<RunState> h = StateChanged;
            if (h != null) h(state);
        }

        // ------------------------------------------------------------ run

        void Run(List<Block> blocks, bool repeat)
        {
            RunState end = RunState.Idle;
            try
            {
                os.SetPreciseTiming(true);
                lock (globals) globals.Clear();
                locals = null;
                timers.Clear();
                nextRun.Clear();
                lastScan.Clear();
                probes.Clear();
                reported.Clear();
                held.Clear();
                callDepth = stepsSinceWait = stepWindowCount = 0;
                stepWindowStart = 0;
                lock (sync)
                {
                    clock.Reset();
                    if (state == RunState.Running) clock.Start();
                }
                Log(LogLevel.Info, L.T("Started"));
                if (!blocks.Any(b => b.Enabled)) Log(LogLevel.Warning, L.T("There is nothing to run - add a block first."));
                else
                    do
                    {
                        RunList(blocks);
                        if (repeat) Wait(10);
                    } while (repeat);
                Log(LogLevel.Info, L.T("Finished"));
            }
            catch (StopRun ex)
            {
                end = RunState.Stopped;
                Log(LogLevel.Info, ex.Message);
            }
            catch (Exception ex)
            {
                end = RunState.Stopped;
                Log(LogLevel.Error, L.F("Stopped because of an error in \"{0}\": {1}", currentText, ex.Message));
            }
            finally
            {
                try { ReleaseHeld(); }
                catch (Exception ex) { Log(LogLevel.Error, ex.Message); }
                os.SetPreciseTiming(false);
                probes.Clear();
                currentBlock = "";
                currentText = "";
                lock (sync)
                {
                    clock.Stop();
                    state = end;
                    thread = null;
                }
                RaiseState();
            }
        }

        double Now { get { return clock.Elapsed.TotalMilliseconds; } }

        /// <summary>Reacts to Stop and Pause. Held keys are released while paused and pressed again on resume.</summary>
        void Checkpoint()
        {
            if (stopRequested) throw new StopRun(L.T("Stopped"));
            if (state != RunState.Paused) return;
            var keep = held.ToList();
            ReleaseHeld();
            while (state == RunState.Paused && !stopRequested) wake.WaitOne();
            if (stopRequested) throw new StopRun(L.T("Stopped"));
            foreach (var h in keep)
                if (h.Key) KeyDown(h.Value); else ButtonDown(h.Value);
        }

        void Wait(double ms)
        {
            Checkpoint();
            if (ms <= 0) return;
            stepsSinceWait = 0;
            double until = Now + ms;
            double left;
            while ((left = until - Now) > 0)
            {
                wake.WaitOne((int)Math.Min(60000, Math.Ceiling(left)));
                Checkpoint();
            }
        }

        /// <summary>Called for every block and loop pass; forces a short sleep when nothing else does, so no loop can hog a core.</summary>
        void Tick()
        {
            Checkpoint();
            if (++stepsSinceWait >= 100) Wait(1);
        }

        Flow RunList(List<Block> list)
        {
            foreach (Block b in list)
            {
                if (!b.Enabled) continue;
                Tick();
                Flow f = RunBlock(b);
                if (f != Flow.Next) return f;
            }
            return Flow.Next;
        }

        Flow RunBlock(Block b)
        {
            currentBlock = b.Id;
            currentText = Describe.Block(b);
            LogStep(currentText);
            switch (b.Type)
            {
                case "if": return RunIf(b);
                case "for": return RunFor(b);
                case "while": return RunWhile(b, false);
                case "dowhile": return RunWhile(b, true);
                case "every": return RunEvery(b);
                case "call": RunCall(b); break;
                case "break": return Flow.Break;
                case "continue": return Flow.Continue;
                case "return": returnValue = Num(b, "value"); return Flow.Return;
                case "stop": throw new StopRun(L.T("Stopped by a Stop block"));
                case "sleep": Wait(Jittered(Num(b, "ms"), Num(b, "jitter"))); break;
                case "waituntil": RunWaitUntil(b); break;
                case "timer": timers[b.Get("timer")] = Now; break;
                case "click": RunClick(b); break;
                case "move": RunMove(b); break;
                case "drag": RunDrag(b); break;
                case "scroll": RunScroll(b); break;
                case "key": RunKey(b); break;
                case "type": RunType(b); break;
                case "setvar": RunSetVar(b); break;
                case "alert": RunAlert(b); break;
                case "log": Log(LogLevel.Info, Fill(b.Get("text"))); break;
                default: throw new InvalidOperationException("Unknown block type: " + b.Type);
            }
            return Flow.Next;
        }

        void LogStep(string text)
        {
            if (!options.LogSteps) return;
            if (Now - stepWindowStart > 1000) { stepWindowStart = Now; stepWindowCount = 0; }
            if (++stepWindowCount < 40) Log(LogLevel.Step, text);
            else if (stepWindowCount == 40) Log(LogLevel.Step, L.T("… more steps in this second are not listed"));
        }

        // ------------------------------------------------------------ control flow

        Flow RunIf(Block b)
        {
            foreach (Slot s in b.Slots)
                if (s.Cond == null || Test(s.Cond)) return RunList(s.Blocks);
            return Flow.Next;
        }

        Flow RunFor(Block b)
        {
            double count = Math.Floor(Num(b, "count"));
            string index = b.Get("index");
            for (double i = 1; i <= count; i++)
            {
                Tick();
                if (index != "") SetVar(index, i);
                Flow f = RunList(b.Slots[0].Blocks);
                if (f == Flow.Break) break;
                if (f == Flow.Return) return f;
            }
            return Flow.Next;
        }

        /// <summary>Iteration and time limit of a loop. Empty fields use the defaults from Settings; 0 switches a limit off.</summary>
        class Guard
        {
            public double Max, Timeout, Started, Count;
            public bool StopRun;
        }

        Guard NewGuard(Block b)
        {
            return new Guard
            {
                Max = b.Get("maxIterations") == "" ? options.MaxIterations : Num(b, "maxIterations"),
                Timeout = 1000 * (b.Get("timeoutSec") == "" ? options.TimeoutSec : Num(b, "timeoutSec")),
                Started = Now,
                StopRun = b.Get("onLimit") == "stop"
            };
        }

        /// <summary>False when the limit has been reached and the loop must end.</summary>
        bool GuardAllows(Guard g, Block b)
        {
            string problem = null;
            if (g.Max > 0 && g.Count >= g.Max) problem = L.F("Safety limit: {0} repeats reached in \"{1}\"", g.Max, Describe.Block(b));
            else if (g.Timeout > 0 && Now - g.Started >= g.Timeout) problem = L.F("Safety limit: {0} s reached in \"{1}\"", g.Timeout / 1000, Describe.Block(b));
            g.Count++;
            if (problem == null) return true;
            Log(LogLevel.Warning, problem);
            if (g.StopRun) throw new StopRun(L.T("Stopped by a safety limit"));
            return false;
        }

        Flow RunWhile(Block b, bool runFirst)
        {
            Guard g = NewGuard(b);
            double delay = Num(b, "delay");
            while (true)
            {
                Tick();
                if ((!runFirst || g.Count > 0) && !Test(b.Cond)) break;
                if (!GuardAllows(g, b)) break;
                Flow f = RunList(b.Slots[0].Blocks);
                if (f == Flow.Break) break;
                if (f == Flow.Return) return f;
                Wait(delay);
            }
            return Flow.Next;
        }

        Flow RunEvery(Block b)
        {
            double next;
            bool known = nextRun.TryGetValue(b.Id, out next);
            if (known && Now < next) return Flow.Next;
            nextRun[b.Id] = Now + Jittered(Num(b, "seconds") * 1000, Num(b, "jitter"));
            if (!known && b.Get("first") == "later") return Flow.Next;
            return RunList(b.Slots[0].Blocks);
        }

        void RunCall(Block b)
        {
            Function f = profile.Find(b.Get("function"));
            if (f == null) throw new InvalidOperationException(L.F("Function \"{0}\" does not exist.", b.Get("function")));
            if (callDepth >= MaxCallDepth) throw new InvalidOperationException(L.T("Functions call each other too deeply."));
            var args = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (string p in f.Params) args[p] = Number(b.Get("arg:" + p));
            Dictionary<string, double> outer = locals;
            locals = args;
            callDepth++;
            returnValue = 0;
            RunList(f.Blocks);
            callDepth--;
            locals = outer;
            if (b.Get("result") != "") SetVar(b.Get("result"), returnValue);
        }

        void RunWaitUntil(Block b)
        {
            double limit = Num(b, "timeoutSec") * 1000, start = Now;
            while (!Test(b.Cond))
            {
                if (limit > 0 && Now - start >= limit)
                {
                    Log(LogLevel.Warning, L.F("Gave up waiting after {0} s", limit / 1000));
                    if (b.Get("onLimit") == "stop") throw new StopRun(L.T("Stopped by a safety limit"));
                    return;
                }
                double pause = Math.Max(10, options.ScanInterval);
                Wait(limit > 0 ? Math.Min(pause, Math.Max(1, limit - (Now - start))) : pause);
            }
        }

        // ------------------------------------------------------------ actions

        /// <summary>Runs an action once or repeatedly. The schedule is kept against the clock, so the rate does not drift.</summary>
        void Repeat(Block b, bool allowed, Action<double> action)
        {
            string mode = allowed ? b.Get("repeat") : "once";
            if (mode == "once") { action(double.MaxValue); return; }
            double interval = Interval(b), jitter = Num(b, "jitter");
            double count = mode == "times" ? Math.Floor(Num(b, "count")) : double.MaxValue;
            Guard g = mode == "while" ? NewGuard(b) : null;
            double next = Now, lastTest = double.MinValue;
            for (double i = 0; i < count; i++)
            {
                Checkpoint();
                if (g != null)
                {
                    if (Now - lastTest >= options.ScanInterval)
                    {
                        if (!Test(b.Cond)) break;
                        lastTest = Now;
                    }
                    if (!GuardAllows(g, b)) break;
                }
                action(interval);
                if (i + 1 >= count) break;
                next += Math.Max(1, Jittered(interval, jitter));
                if (next <= Now) { next = Now; Wait(1); }       // the target rate is not reachable, go as fast as is safe
                else Wait(next - Now);
            }
        }

        double Interval(Block b)
        {
            double v = Num(b, "interval");
            if (b.Get("unit") == "cps") v = v <= 0 ? 1000 : 1000 / v;
            return Math.Max(1, v);
        }

        /// <summary>When repeating quickly the press may take at most half of the interval.</summary>
        double HoldTime(Block b, double interval) { return Math.Min(Jittered(Num(b, "hold"), Num(b, "holdJitter")), interval / 2); }

        void ResolvePoint(Block b, string kx, string ky, out int x, out int y)
        {
            if (b.Spec.Field("pos") != null && b.Get("pos") == "cursor") os.Input.GetCursor(out x, out y);
            else { x = ToInt(Num(b, kx)); y = ToInt(Num(b, ky)); }
            Scatter(b, ref x, ref y);
        }

        void Scatter(Block b, ref int x, ref int y)
        {
            string mode = b.Get("scatter");
            if (mode != "rect" && mode != "radius") return;
            RectI m = os.Screen.MonitorAt(x, y);
            if (mode == "rect")
            {
                int dx = Math.Min(20000, Math.Abs(ToInt(Num(b, "dx")))), dy = Math.Min(20000, Math.Abs(ToInt(Num(b, "dy"))));
                x += rnd.Next(-dx, dx + 1);
                y += rnd.Next(-dy, dy + 1);
            }
            else
            {
                // the square root spreads the points evenly over the disc
                double r = Math.Abs(Num(b, "radius")) * Math.Sqrt(rnd.NextDouble()), a = rnd.NextDouble() * Math.PI * 2;
                x += (int)Math.Truncate(r * Math.Cos(a));
                y += (int)Math.Truncate(r * Math.Sin(a));
            }
            x = Math.Max(m.X, Math.Min(m.X + m.W - 1, x));
            y = Math.Max(m.Y, Math.Min(m.Y + m.H - 1, y));
        }

        void RunClick(Block b)
        {
            string button = b.Get("button"), kind = b.Get("kind");
            int homeX, homeY;
            os.Input.GetCursor(out homeX, out homeY);
            bool fromCursor = b.Get("pos") == "cursor", scattered = b.Get("scatter") != "none";
            int lastX = int.MinValue, lastY = int.MinValue;

            Repeat(b, kind == "single" || kind == "double", interval =>
            {
                if (!fromCursor || scattered)
                {
                    int x, y;
                    if (fromCursor)
                    {
                        // follow the user, but do not let our own offsets add up
                        os.Input.GetCursor(out x, out y);
                        if (x != lastX || y != lastY) { homeX = x; homeY = y; }
                        x = homeX; y = homeY;
                        Scatter(b, ref x, ref y);
                    }
                    else ResolvePoint(b, "x", "y", out x, out y);
                    os.Input.MoveTo(x, y);
                    os.Input.GetCursor(out lastX, out lastY);
                    Wait(Math.Min(Num(b, "settle"), interval / 4));
                }
                if (kind == "press") { ButtonDown(button); return; }
                if (kind == "release") { ButtonUp(button); return; }
                double hold = HoldTime(b, interval);
                if (kind == "double") hold = Math.Min(hold, 60);
                ButtonDown(button); Wait(hold); ButtonUp(button);
                if (kind == "double")
                {
                    Wait(Math.Min(40, interval / 4));
                    ButtonDown(button); Wait(hold); ButtonUp(button);
                }
            });
            if (b.GetBool("restore") && (!fromCursor || scattered)) os.Input.MoveTo(homeX, homeY);
        }

        void RunMove(Block b)
        {
            int x, y;
            ResolvePoint(b, "x", "y", out x, out y);
            Travel(x, y, Num(b, "duration"));
        }

        void Travel(int x, int y, double ms)
        {
            int x0, y0;
            os.Input.GetCursor(out x0, out y0);
            double start = Now;
            while (ms > 0 && Now - start < ms)
            {
                double t = (Now - start) / ms;
                t = t * t * (3 - 2 * t);
                os.Input.MoveTo((int)Math.Round(x0 + (x - x0) * t), (int)Math.Round(y0 + (y - y0) * t));
                Wait(10);
            }
            os.Input.MoveTo(x, y);
        }

        void RunDrag(Block b)
        {
            int x1, y1, x2, y2;
            ResolvePoint(b, "x", "y", out x1, out y1);
            ResolvePoint(b, "x2", "y2", out x2, out y2);
            os.Input.MoveTo(x1, y1);
            Wait(30);
            ButtonDown(b.Get("button"));
            Wait(50);
            Travel(x2, y2, Num(b, "duration"));
            Wait(50);
            ButtonUp(b.Get("button"));
        }

        void RunScroll(Block b)
        {
            string d = b.Get("direction");
            int notches = Math.Max(0, Math.Min(1000, ToInt(Num(b, "notches"))));
            Repeat(b, true, interval =>
            {
                if (b.Get("pos") != "cursor" || b.Get("scatter") != "none")
                {
                    int x, y;
                    ResolvePoint(b, "x", "y", out x, out y);
                    os.Input.MoveTo(x, y);
                    Wait(Math.Min(10, interval / 4));
                }
                os.Input.Scroll(d == "up" || d == "right" ? notches : -notches, d == "left" || d == "right");
            });
        }

        void RunKey(Block b)
        {
            List<string> keys = SplitKeys(b.Get("keys"));
            if (keys.Count == 0) throw new InvalidOperationException(L.T("No key is set."));
            foreach (string k in keys) if (!os.Input.IsKnownKey(k)) throw new InvalidOperationException(L.F("Unknown key: {0}", k));
            string kind = b.Get("kind");
            Repeat(b, kind == "tap", interval =>
            {
                if (kind != "release") foreach (string k in keys) KeyDown(k);
                if (kind == "tap") Wait(HoldTime(b, interval));
                if (kind != "press") foreach (string k in Enumerable.Reverse(keys)) KeyUp(k);
            });
        }

        /// <summary>"Ctrl+Shift+S" -> Ctrl, Shift, S. A plus sign is written as "Plus", but "Ctrl++" also works.</summary>
        public static List<string> SplitKeys(string text)
        {
            text = (text ?? "").Trim();
            if (text == "+") return new List<string> { "Plus" };
            if (text.EndsWith("++")) text = text.Substring(0, text.Length - 1) + "Plus";
            return text.Split('+').Select(k => k.Trim()).Where(k => k != "").ToList();
        }

        void RunType(Block b)
        {
            foreach (char c in Fill(b.Get("text")).Replace("\r\n", "\n"))
            {
                os.Input.TypeChar(c);
                Wait(Jittered(Num(b, "interval"), Num(b, "jitter")));
            }
        }

        void RunSetVar(Block b)
        {
            string name = b.Get("name");
            if (!Expression.IsName(name)) throw new InvalidOperationException(L.F("\"{0}\" is not a valid variable name.", name));
            double old = GetVar(name, false), v = b.Get("op") == "toggle" ? 0 : Num(b, "value");
            switch (b.Get("op"))
            {
                case "add": v = old + v; break;
                case "sub": v = old - v; break;
                case "mul": v = old * v; break;
                case "toggle": v = old == 0 ? 1 : 0; break;
            }
            SetVar(name, v);
        }

        void RunAlert(Block b)
        {
            string message = Fill(b.Get("message"));
            if (message != "")
            {
                Log(LogLevel.Warning, message);
                os.Alerts.Notify(message);
            }
            int volume = b.Get("volume") == "" ? -1 : ToInt(Num(b, "volume"));
            if (b.Get("sound") != "none") os.Alerts.Play(b.Get("sound"), b.Get("file"), volume, Math.Max(1, Math.Min(100, ToInt(Num(b, "times")))));
            if (b.GetBool("pause"))
            {
                Pause();
                Checkpoint();
            }
        }

        // ------------------------------------------------------------ input bookkeeping

        void KeyDown(string k) { Remember(true, k); os.Input.Key(k, true); }
        void KeyUp(string k) { Forget(true, k); os.Input.Key(k, false); }
        void ButtonDown(string k) { Remember(false, k); os.Input.Button(k, true); }
        void ButtonUp(string k) { Forget(false, k); os.Input.Button(k, false); }

        void Remember(bool key, string name)
        {
            var item = new KeyValuePair<bool, string>(key, name.ToLowerInvariant());
            if (!held.Contains(item)) held.Add(item);
        }

        void Forget(bool key, string name) { held.Remove(new KeyValuePair<bool, string>(key, name.ToLowerInvariant())); }

        void ReleaseHeld()
        {
            for (int i = held.Count - 1; i >= 0; i--)
                if (held[i].Key) os.Input.Key(held[i].Value, false); else os.Input.Button(held[i].Value, false);
            held.Clear();
        }

        // ------------------------------------------------------------ values

        double Jittered(double ms, double jitter) { return Math.Max(0, ms + (rnd.NextDouble() * 2 - 1) * Math.Abs(jitter)); }

        static int ToInt(double v) { return (int)Math.Max(-1e9, Math.Min(1e9, Math.Round(v))); }

        double Num(Node n, string key) { return Number(n.Get(key)); }

        double Number(string text)
        {
            return Expression.Eval(text, n => GetVar(n, true), (a, b) =>
                a == Math.Floor(a) && b == Math.Floor(b)
                    ? Math.Min(a, b) + Math.Floor(rnd.NextDouble() * (Math.Abs(b - a) + 1))
                    : a + rnd.NextDouble() * (b - a));
        }

        double GetVar(string name, bool warn)
        {
            double v;
            if (locals != null && locals.TryGetValue(name, out v)) return v;
            lock (globals) if (globals.TryGetValue(name, out v)) return v;
            if (warn && reported.Add("var:" + name)) Log(LogLevel.Warning, L.F("Variable \"{0}\" has no value yet, 0 is used.", name));
            return 0;
        }

        void SetVar(string name, double v)
        {
            if (locals != null && locals.ContainsKey(name)) locals[name] = v;
            else lock (globals) globals[name] = v;
        }

        string Fill(string text)
        {
            return Regex.Replace(text, @"\{(\w+)\}", m => Expression.IsName(m.Groups[1].Value)
                ? GetVar(m.Groups[1].Value, true).ToString("0.###", CultureInfo.InvariantCulture)
                : m.Value);
        }

        // ------------------------------------------------------------ conditions

        bool Test(Condition c) { return Evaluate(c) == true; }

        /// <summary>
        /// null = the condition could not be checked (for example no image selected). The whole expression then counts
        /// as false, also when negated, so "If NOT" never fires because of a configuration mistake.
        /// </summary>
        bool? Evaluate(Condition c)
        {
            bool? v;
            switch (c.Type)
            {
                case "always": v = true; break;
                case "image": v = TestImage(c); break;
                case "pixel": v = TestPixel(c); break;
                case "var": v = Compare(Num(c, "left"), c.Get("op"), Num(c, "right")); break;
                case "elapsed":
                    double t;
                    timers.TryGetValue(c.Get("timer"), out t);
                    v = Compare(Now - t, c.Get("op"), Num(c, "seconds") * 1000);
                    break;
                case "window":
                    v = os.Screen.ActiveWindowTitle().IndexOf(c.Get("title"), StringComparison.CurrentCultureIgnoreCase) >= 0;
                    break;
                case "chance": v = rnd.NextDouble() * 100 < Num(c, "percent"); break;
                case "all":
                case "any":
                    bool all = c.Type == "all";
                    v = all;
                    foreach (Condition child in c.Children)
                    {
                        bool? r = Evaluate(child);
                        if (r == null) return null;
                        if (r != all) { v = !all; break; }
                    }
                    break;
                default: throw new InvalidOperationException("Unknown condition type: " + c.Type);
            }
            return c.Negate ? !v : v;
        }

        static bool Compare(double a, string op, double b)
        {
            switch (op)
            {
                case "=": return Math.Abs(a - b) < 1e-9;
                case "!=": return Math.Abs(a - b) >= 1e-9;
                case "<": return a < b;
                case "<=": return a <= b;
                case ">": return a > b;
                default: return a >= b;
            }
        }

        /// <summary>The same region is never captured more often than the scan interval allows; a faster loop waits here.</summary>
        void ThrottleScan(Condition c)
        {
            double last;
            if (lastScan.TryGetValue(c.Id, out last)) Wait(last + options.ScanInterval - Now);
            lastScan[c.Id] = Now;
        }

        bool? TestImage(Condition c)
        {
            ThrottleScan(c);
            ImageProbe probe;
            if (!probes.TryGetValue(c.Id, out probe)) probes[c.Id] = probe = new ImageProbe(os.Screen);
            ImageProbe.Result r = probe.Check(c, Number);
            if (r.Error != null)
            {
                if (reported.Add("img:" + c.Id)) Log(LogLevel.Error, r.Error);
                return null;
            }
            LogStep(L.F("   similarity {0}%", r.Similarity.ToString("0.0", CultureInfo.InvariantCulture)));
            if (r.Match)
            {
                SetVar("match_x", r.Found.X + r.Found.W / 2);
                SetVar("match_y", r.Found.Y + r.Found.H / 2);
            }
            return r.Match;
        }

        readonly PixelBuffer onePixel = new PixelBuffer();

        bool? TestPixel(Condition c)
        {
            ThrottleScan(c);
            int wanted;
            if (!TryParseColor(c.Get("color"), out wanted))
            {
                if (reported.Add("col:" + c.Id)) Log(LogLevel.Error, L.F("\"{0}\" is not a color. Use the format #RRGGBB.", c.Get("color")));
                return null;
            }
            os.Screen.Capture(new RectI(ToInt(Num(c, "x")), ToInt(Num(c, "y")), 1, 1), onePixel);
            return ColorsMatch(onePixel.Data[0], wanted, ToInt(Num(c, "tolerance")));
        }

        public static bool ColorsMatch(int a, int b, int tolerance)
        {
            return Math.Abs((a & 255) - (b & 255)) <= tolerance &&
                   Math.Abs(((a >> 8) & 255) - ((b >> 8) & 255)) <= tolerance &&
                   Math.Abs(((a >> 16) & 255) - ((b >> 16) & 255)) <= tolerance;
        }

        public static bool TryParseColor(string text, out int rgb)
        {
            return int.TryParse((text ?? "").Trim().TrimStart('#'), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb) &&
                   (text ?? "").Trim().TrimStart('#').Length == 6;
        }
    }
}
