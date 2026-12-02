using System;
using System.Collections.Generic;
using System.Linq;

namespace PixelLogic.Core
{
    public enum FieldKind { Number, Text, MultiText, Choice, Bool, Keys, Variable, Timer, Function, Arguments, SoundFile, Image }

    /// <summary>Describes one editable value. The inspector builds its form from these descriptions.</summary>
    public class Field
    {
        public string Key, Label, Unit = "", Hint = "", Default = "";
        public FieldKind Kind;
        public string Section = "";                 // "" = basic field, otherwise the name of an expandable section
        public string[] Choices;                    // pairs: value, label
        public Func<Node, bool> Visible = n => true;
        public string Pick = "";                    // "point": this X field and the following Y field get a screen picker
        public bool Pair;                           // drawn next to the following field
        public bool Optional;                       // an empty value means "use the setting"

        public Field In(string section) { Section = section; return this; }
        public Field When(Func<Node, bool> visible) { Visible = visible; return this; }
        public Field Help(string hint) { Hint = hint; return this; }
        public Field PickPoint() { Pick = "point"; Pair = true; return this; }
        public Field Paired() { Pair = true; return this; }
        public Field Opt() { Optional = true; return this; }

        public string ChoiceLabel(string value)
        {
            for (int i = 0; i + 1 < Choices.Length; i += 2) if (Choices[i] == value) return Choices[i + 1];
            return value;
        }
    }

    /// <summary>Describes a block or condition type.</summary>
    public class Spec
    {
        public string Type, Name, Category, Help;
        public bool HasBody, HasCondition;
        public List<Field> Fields = new List<Field>();

        public Field Field(string key) { return Fields.FirstOrDefault(f => f.Key == key); }
        public Spec Add(params Field[] fields) { Fields.AddRange(fields); return this; }
    }

    /// <summary>Catalog of every block and condition. Adding a feature starts here; the UI and JSON format follow automatically.</summary>
    public static class Specs
    {
        public const string Control = "Control flow", Time = "Time", Mouse = "Mouse", Keyboard = "Keyboard", Data = "Variables & alerts";
        public const string SecRandom = "Randomization", SecAdvanced = "Advanced", SecSafety = "Safety", SecTolerance = "Tolerance";

        public static readonly List<Spec> Blocks = new List<Spec>();
        public static readonly List<Spec> Conditions = new List<Spec>();

        public static Spec Block(string type) { return Blocks.FirstOrDefault(s => s.Type == type); }
        public static Spec Condition(string type) { return Conditions.FirstOrDefault(s => s.Type == type); }

        // ---- field helpers

        static Field Num(string key, string label, string def, string unit = "")
        {
            return new Field { Key = key, Label = label, Default = def, Unit = unit, Kind = FieldKind.Number };
        }

        static Field Of(FieldKind kind, string key, string label, string def = "")
        {
            return new Field { Key = key, Label = label, Default = def, Kind = kind };
        }

        static Field Choice(string key, string label, params string[] choices)
        {
            return new Field { Key = key, Label = label, Default = choices[0], Choices = choices, Kind = FieldKind.Choice };
        }

        static Field[] Guard(Func<Node, bool> when)
        {
            return new[]
            {
                Num("maxIterations", "Max repeats", "").In(SecSafety).When(when).Opt().Paired().Help("Empty = default from Settings, 0 = unlimited."),
                Num("timeoutSec", "Max time", "", "s").In(SecSafety).When(when).Opt().Help("Empty = default from Settings, 0 = unlimited."),
                Choice("onLimit", "When a limit is reached", "exit", "Leave the loop and continue", "stop", "Stop the whole run").In(SecSafety).When(when)
            };
        }

        static Field[] Position()
        {
            Func<Node, bool> point = n => n.Get("pos") == "point";
            return new[]
            {
                Choice("pos", "Position", "point", "Point on screen", "cursor", "Current cursor position"),
                Num("x", "X", "0").When(point).PickPoint(),
                Num("y", "Y", "0").When(point)
            };
        }

        static Field[] Scatter()
        {
            return new[]
            {
                Choice("scatter", "Random position offset", "none", "None - always the exact point", "rect", "Within ± X / Y pixels", "radius", "Within a radius")
                    .In(SecRandom).Help("The result never leaves the monitor that contains the target point."),
                Num("dx", "± X", "5", "px").In(SecRandom).When(n => n.Get("scatter") == "rect").Paired(),
                Num("dy", "± Y", "5", "px").In(SecRandom).When(n => n.Get("scatter") == "rect"),
                Num("radius", "Radius", "5", "px").In(SecRandom).When(n => n.Get("scatter") == "radius")
            };
        }

        static Field[] Repeat(Func<Node, bool> when)
        {
            Func<Node, bool> repeats = n => when(n) && n.Get("repeat") != "once";
            return new[]
            {
                Choice("repeat", "Repeat", "once", "Once", "times", "A number of times", "while", "While a condition is true", "forever", "Until stopped").When(when),
                Num("count", "Times", "10").When(n => when(n) && n.Get("repeat") == "times"),
                Num("interval", "Frequency", "100").When(repeats).Paired(),
                Choice("unit", "Unit", "ms", "ms between repeats", "cps", "repeats per second").When(repeats),
                Num("jitter", "Timing variance", "0", "± ms").In(SecRandom).When(repeats).Help("Each interval is shortened or extended by a random time up to this value.")
            }.Concat(Guard(n => when(n) && n.Get("repeat") == "while")).ToArray();
        }

        static void AddBlock(string category, string type, string name, string help, bool body, bool cond, params Field[] fields)
        {
            Blocks.Add(new Spec { Category = category, Type = type, Name = name, Help = help, HasBody = body, HasCondition = cond }.Add(fields));
        }

        static void AddCondition(string type, string name, string help, params Field[] fields)
        {
            Conditions.Add(new Spec { Type = type, Name = name, Help = help }.Add(fields));
        }

        static Specs()
        {
            Func<Node, bool> always = n => true;

            // ---- control flow
            AddBlock(Control, "if", "If / Else If / Else", "Runs the first branch whose condition is true.", true, false);
            AddBlock(Control, "for", "For loop", "Repeats its blocks a fixed number of times.", true, false,
                Num("count", "Times", "10"),
                Of(FieldKind.Variable, "index", "Counter variable").In(SecAdvanced).Opt().Help("Optional. Counts 1, 2, 3… and can be used in number fields."));
            AddBlock(Control, "while", "While loop", "Repeats as long as the condition is true. Checks before each pass.", true, true,
                new[] { Num("delay", "Pause between passes", "10", "ms").In(SecAdvanced) }.Concat(Guard(always)).ToArray());
            AddBlock(Control, "dowhile", "Do-While loop", "Runs once, then repeats as long as the condition is true.", true, true,
                new[] { Num("delay", "Pause between passes", "10", "ms").In(SecAdvanced) }.Concat(Guard(always)).ToArray());
            AddBlock(Control, "call", "Call function", "Runs one of your functions.", false, false,
                Of(FieldKind.Function, "function", "Function"),
                Of(FieldKind.Arguments, "args", "Arguments"),
                Of(FieldKind.Variable, "result", "Store result in variable").In(SecAdvanced).Opt());
            AddBlock(Control, "break", "Break", "Leaves the innermost loop.", false, false);
            AddBlock(Control, "continue", "Continue", "Skips to the next pass of the innermost loop.", false, false);
            AddBlock(Control, "return", "Return", "Leaves the current function. In Main it ends the current pass.", false, false,
                Num("value", "Return value", "0").In(SecAdvanced));
            AddBlock(Control, "stop", "Stop everything", "Ends the whole run.", false, false);

            // ---- time
            AddBlock(Time, "sleep", "Sleep", "Waits for a given time.", false, false,
                Num("ms", "Wait", "1000", "ms"),
                Num("jitter", "Timing variance", "0", "± ms").In(SecRandom));
            AddBlock(Time, "every", "Every X seconds (cooldown)", "Put it inside a loop: its blocks run only when the cooldown has passed, otherwise they are skipped without waiting.", true, false,
                Num("seconds", "Cooldown", "5", "s"),
                Num("jitter", "Timing variance", "0", "± ms").In(SecRandom),
                Choice("first", "First run", "now", "Immediately", "later", "After the first cooldown").In(SecAdvanced));
            AddBlock(Time, "waituntil", "Wait until", "Waits until a condition becomes true.", false, true,
                Num("timeoutSec", "Give up after", "30", "s").In(SecSafety).Help("0 = wait without a limit."),
                Choice("onLimit", "When the time is up", "exit", "Continue with the next block", "stop", "Stop the whole run").In(SecSafety));
            AddBlock(Time, "timer", "Start / reset timer", "Starts a named timer from zero. Check it with the Elapsed time condition.", false, false,
                Of(FieldKind.Timer, "timer", "Timer name", "timer1"));

            // ---- mouse
            AddBlock(Mouse, "click", "Mouse click", "Clicks, double-clicks, holds, presses or releases a mouse button - once or repeatedly.", false, true,
                new[]
                {
                    Choice("button", "Button", "left", "Left", "right", "Right", "middle", "Middle").Paired(),
                    Choice("kind", "Action", "single", "Click", "double", "Double click", "press", "Press and keep down", "release", "Release")
                }
                .Concat(Position())
                .Concat(Repeat(n => n.Get("kind") == "single" || n.Get("kind") == "double"))
                .Concat(Scatter())
                .Concat(new[]
                {
                    Num("hold", "Hold each click for", "30", "ms").In(SecAdvanced).Paired(),
                    Num("holdJitter", "Hold variance", "0", "± ms").In(SecAdvanced),
                    Num("settle", "Pause after moving", "10", "ms").In(SecAdvanced).Help("Gives the target program time to notice the cursor."),
                    Of(FieldKind.Bool, "restore", "Return the cursor to where it was", "false").In(SecAdvanced)
                }).ToArray());
            AddBlock(Mouse, "move", "Move mouse", "Moves the cursor to a point.", false, false,
                new[] { Num("x", "X", "0").PickPoint(), Num("y", "Y", "0"), Num("duration", "Travel time", "0", "ms") }
                .Concat(Scatter()).ToArray());
            AddBlock(Mouse, "drag", "Mouse drag", "Presses a button at one point, moves and releases it at another.", false, false,
                new[]
                {
                    Choice("button", "Button", "left", "Left", "right", "Right", "middle", "Middle"),
                    Num("x", "From X", "0").PickPoint(), Num("y", "From Y", "0"),
                    Num("x2", "To X", "0").PickPoint(), Num("y2", "To Y", "0"),
                    Num("duration", "Travel time", "300", "ms")
                }
                .Concat(Scatter()).ToArray());
            AddBlock(Mouse, "scroll", "Mouse scroll", "Turns the mouse wheel.", false, true,
                new[]
                {
                    Choice("direction", "Direction", "down", "Down", "up", "Up", "left", "To the left", "right", "To the right").Paired(),
                    Num("notches", "Notches", "3")
                }
                .Concat(Position()).Concat(Repeat(always)).Concat(Scatter()).ToArray());

            // ---- keyboard
            AddBlock(Keyboard, "key", "Key / shortcut", "Presses a key or a combination such as Ctrl+C - once or repeatedly.", false, true,
                new[]
                {
                    Of(FieldKind.Keys, "keys", "Keys").Help("Click Record and press the keys, or type e.g. Ctrl+Shift+S, Alt+1, Q+W."),
                    Choice("kind", "Action", "tap", "Press and release", "press", "Press and keep down", "release", "Release")
                }
                .Concat(Repeat(n => n.Get("kind") == "tap"))
                .Concat(new[]
                {
                    Num("hold", "Hold each press for", "30", "ms").In(SecAdvanced).When(n => n.Get("kind") == "tap").Paired(),
                    Num("holdJitter", "Hold variance", "0", "± ms").In(SecAdvanced).When(n => n.Get("kind") == "tap")
                }).ToArray());
            AddBlock(Keyboard, "type", "Type text", "Types text. {name} inserts the value of a variable.", false, false,
                Of(FieldKind.MultiText, "text", "Text"),
                Num("interval", "Pause between characters", "20", "ms"),
                Num("jitter", "Timing variance", "0", "± ms").In(SecRandom));

            // ---- variables & alerts
            AddBlock(Data, "setvar", "Set / change variable", "Stores a number or true / false under a name.", false, false,
                Of(FieldKind.Variable, "name", "Variable", "counter"),
                Choice("op", "Operation", "set", "Set to", "add", "Add", "sub", "Subtract", "mul", "Multiply by", "toggle", "Switch true / false"),
                Num("value", "Value", "0").When(n => n.Get("op") != "toggle").Help("A number, true / false, a variable or arithmetic: hp - 10, random(1, 5)."));
            AddBlock(Data, "alert", "Alert / sound", "Plays a sound, shows a message and can pause the run so you can take over.", false, false,
                Choice("sound", "Sound", "default", "Default from Settings", "chime", "Chime", "alarm", "Alarm", "ping", "Ping", "file", "Sound file…", "none", "No sound"),
                Of(FieldKind.SoundFile, "file", "Sound file (.wav / .mp3)").When(n => n.Get("sound") == "file"),
                Of(FieldKind.Text, "message", "Message").Opt().Help("Shown in the log and as a Windows notification."),
                Of(FieldKind.Bool, "pause", "Pause the run after the alert", "false"),
                Num("times", "Play", "1", "times").In(SecAdvanced).When(n => n.Get("sound") != "none"),
                Num("volume", "Volume", "", "%").In(SecAdvanced).When(n => n.Get("sound") != "none").Opt().Help("Empty = default from Settings."));
            AddBlock(Data, "log", "Write to log", "Adds a line to the activity log. {name} inserts the value of a variable.", false, false,
                Of(FieldKind.Text, "text", "Text"));

            // ---- conditions
            AddCondition("image", "Screen region matches image", "Compares a part of the screen with a reference image.",
                Num("x", "X", "0").Paired(), Num("y", "Y", "0"),
                Num("w", "Width", "0").Paired(), Num("h", "Height", "0"),
                Of(FieldKind.Image, "image", "Reference image"),
                Choice("measure", "Threshold", "sim", "Min. similarity", "diff", "Max. difference").Paired(),
                Num("threshold", "Value", "90", "%"),
                Choice("algorithm", "Matching method", "pixels", "Matching pixels (recommended)", "rmse", "Average color difference (RMSE)", "template", "Find the image nearby (NCC)")
                    .In(SecTolerance),
                Num("tolerance", "Color tolerance per pixel", "24", "0-255").In(SecTolerance).When(n => n.Get("algorithm") == "pixels")
                    .Help("A pixel counts as matching when red, green and blue each differ by no more than this."),
                Num("margin", "Search distance around the region", "30", "px").In(SecTolerance).When(n => n.Get("algorithm") == "template")
                    .Help("The center of the best match is stored in the variables match_x and match_y, ready for a click."));
            AddCondition("pixel", "Pixel has color", "Checks the color of one point.",
                Num("x", "X", "0").PickPoint(), Num("y", "Y", "0"),
                Of(FieldKind.Text, "color", "Color", "#FF0000").Help("Filled in when you pick a point. Format #RRGGBB."),
                Num("tolerance", "Color tolerance", "16", "0-255").In(SecTolerance));
            AddCondition("var", "Compare values", "Compares a variable or calculation with another value.",
                Num("left", "Value", "counter").Help("A variable name, a number or arithmetic."),
                Choice("op", "Is", "=", "equal to", "!=", "not equal to", "<", "less than", "<=", "at most", ">", "greater than", ">=", "at least"),
                Num("right", "Compared with", "0"));
            AddCondition("elapsed", "Elapsed time", "Checks how long ago a timer was started. A timer that was never started counts from the beginning of the run.",
                Of(FieldKind.Timer, "timer", "Timer name", "timer1"),
                Choice("op", "Elapsed time is", ">=", "at least", "<", "less than").Paired(),
                Num("seconds", "Time", "5", "s"));
            AddCondition("window", "Active window title contains", "True when the window you are working in has this text in its title.",
                Of(FieldKind.Text, "title", "Title contains"));
            AddCondition("chance", "Random chance", "True at random, in the given share of checks.",
                Num("percent", "Chance", "50", "%"));
            AddCondition("all", "All of these (AND)", "True when every condition below is true.");
            AddCondition("any", "Any of these (OR)", "True when at least one condition below is true.");
            AddCondition("always", "Always true", "Use it for loops that run until Break or Stop.");
        }
    }
}
