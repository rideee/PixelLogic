using System.Linq;

namespace PixelLogic.Core
{
    /// <summary>One-line, human-readable summaries of blocks and conditions for the flow view, log and tray tooltip.</summary>
    public static class Describe
    {
        static string Label(Node n, string key) { return L.T(n.Spec.Field(key).ChoiceLabel(n.Get(key))); }

        static string Short(string text, int max = 40)
        {
            text = text.Replace("\r", "").Replace("\n", " ⏎ ");
            return text.Length <= max ? text : text.Substring(0, max - 1) + "…";
        }

        static string Plus(Node n, string key)
        {
            string v = n.Get(key);
            return v == "" || v == "0" ? "" : " ± " + v;
        }

        static string Where(Node n)
        {
            return n.Get("pos") == "cursor" ? L.T("at the cursor") : L.F("at ({0}, {1})", n.Get("x"), n.Get("y"));
        }

        static string Spread(Node n)
        {
            switch (n.Get("scatter"))
            {
                case "rect": return L.F(" ± {0}×{1} px", n.Get("dx"), n.Get("dy"));
                case "radius": return L.F(" within {0} px", n.Get("radius"));
                default: return "";
            }
        }

        static string Times(Block b, bool repeats)
        {
            string mode = repeats ? b.Get("repeat") : "once";
            if (mode == "once") return "";
            string pace = b.Get("unit") == "cps"
                ? L.F("{0}× per second", b.Get("interval"))
                : L.F("every {0} ms", b.Get("interval") + Plus(b, "jitter"));
            if (mode == "times") return " · " + L.F("{0} times", b.Get("count")) + ", " + pace;
            if (mode == "while") return " · " + pace + " " + L.F("while {0}", Condition(b.Cond));
            return " · " + pace + " " + L.T("until stopped");
        }

        public static string Block(Block b)
        {
            switch (b.Type)
            {
                case "if": return L.F("If {0}", Condition(b.Slots[0].Cond));
                case "for": return L.F("Repeat {0} times", b.Get("count")) + (b.Get("index") == "" ? "" : "  (" + b.Get("index") + ")");
                case "while": return L.F("While {0}", Condition(b.Cond));
                case "dowhile": return L.F("Do, then repeat while {0}", Condition(b.Cond));
                case "call":
                    string args = string.Join(", ", b.Props.Where(p => p.Key.StartsWith("arg:")).Select(p => p.Key.Substring(4) + " = " + p.Value));
                    return b.Get("function") == "" ? L.T("Call function - none selected") : L.F("Call {0}", b.Get("function")) + (args == "" ? "" : " (" + args + ")");
                case "return": return b.Get("value") == "0" ? L.T("Return") : L.F("Return {0}", b.Get("value"));
                case "sleep": return L.F("Wait {0} ms", b.Get("ms") + Plus(b, "jitter"));
                case "every": return L.F("Every {0} s", b.Get("seconds")) + (Plus(b, "jitter") == "" ? "" : Plus(b, "jitter") + " ms");
                case "waituntil": return L.F("Wait until {0}", Condition(b.Cond));
                case "timer": return L.F("Start timer {0}", b.Get("timer"));
                case "click":
                    string what = b.Get("button") + " " + b.Get("kind");
                    return L.T(what) + " " + Where(b) + Spread(b) + Times(b, b.Get("kind") == "single" || b.Get("kind") == "double");
                case "move": return L.F("Move to ({0}, {1})", b.Get("x"), b.Get("y")) + Spread(b);
                case "drag": return L.F("Drag ({0}, {1}) → ({2}, {3})", b.Get("x"), b.Get("y"), b.Get("x2"), b.Get("y2"));
                case "scroll": return L.F("Scroll {0}", Label(b, "direction").ToLower()) + " ×" + b.Get("notches") + " " + Where(b) + Times(b, true);
                case "key":
                    string keys = b.Get("keys") == "" ? "?" : b.Get("keys");
                    return (b.Get("kind") == "tap" ? L.F("Press {0}", keys) : b.Get("kind") == "press" ? L.F("Hold down {0}", keys) : L.F("Release {0}", keys))
                        + Times(b, b.Get("kind") == "tap");
                case "type": return L.F("Type \"{0}\"", Short(b.Get("text")));
                case "setvar":
                    string n = b.Get("name"), v = b.Get("value");
                    switch (b.Get("op"))
                    {
                        case "add": return n + " = " + n + " + " + v;
                        case "sub": return n + " = " + n + " - " + v;
                        case "mul": return n + " = " + n + " × " + v;
                        case "toggle": return L.F("Switch {0}", n);
                        default: return n + " = " + v;
                    }
                case "alert":
                    return L.F("Alert: {0}", b.Get("message") != "" ? Short(b.Get("message")) : Label(b, "sound")) + (b.GetBool("pause") ? " · " + L.T("then pause") : "");
                case "log": return L.F("Log \"{0}\"", Short(b.Get("text")));
                default: return L.T(b.Spec.Name);
            }
        }

        public static string Slot(Slot s)
        {
            if (s.Kind == "else") return L.T("Else");
            return L.F(s.Kind == "elseif" ? "Else if {0}" : "If {0}", Condition(s.Cond));
        }

        public static string Condition(Condition c)
        {
            string text;
            switch (c.Type)
            {
                case "image":
                    text = c.Get("image") == "" ? L.T("image (not selected yet) matches")
                        : L.F("image at ({0}, {1}) {2}×{3} matches", c.Get("x"), c.Get("y"), c.Get("w"), c.Get("h")) +
                          (c.Get("measure") == "diff" ? " (Δ ≤ " : " (≥ ") + c.Get("threshold") + "%)";
                    break;
                case "pixel": text = L.F("pixel ({0}, {1}) is {2}", c.Get("x"), c.Get("y"), c.Get("color")); break;
                case "var": text = c.Get("left") + " " + c.Get("op").Replace("!=", "≠").Replace("<=", "≤").Replace(">=", "≥") + " " + c.Get("right"); break;
                case "elapsed": text = L.F("timer {0}", c.Get("timer")) + " " + c.Get("op").Replace(">=", "≥") + " " + c.Get("seconds") + " s"; break;
                case "window": text = L.F("active window is \"{0}\"", Short(c.Get("title"), 24)); break;
                case "chance": text = L.F("{0}% chance", c.Get("percent")); break;
                case "all":
                case "any":
                    if (c.Children.Count == 0) text = L.T(c.Type == "all" ? "all of (empty)" : "any of (empty)");
                    else text = "(" + string.Join(" " + L.T(c.Type == "all" ? "AND" : "OR") + " ", c.Children.Select(Condition)) + ")";
                    break;
                default: return L.T(c.Negate ? "never" : "always");
            }
            return c.Negate ? L.T("NOT") + " " + text : text;
        }
    }
}
