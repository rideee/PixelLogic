using System;
using System.Globalization;

namespace PixelLogic.Core
{
    /// <summary>
    /// Evaluates what a user types into a number field: a number, a variable name or simple arithmetic
    /// such as "hp - 10" or "random(1, 5)". true = 1, false = 0.
    /// </summary>
    public class Expression
    {
        readonly string s;
        readonly Func<string, double> variable;
        readonly Func<double, double, double> random;
        int p;
        int depth;

        Expression(string text, Func<string, double> variable, Func<double, double, double> random)
        {
            s = text;
            this.variable = variable;
            this.random = random;
        }

        public static double Eval(string text, Func<string, double> variable, Func<double, double, double> random)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0;
            double plain;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out plain) &&
                !double.IsNaN(plain) && !double.IsInfinity(plain)) return plain;
            var e = new Expression(text, variable, random);
            double v = e.Sum();
            e.SkipWs();
            if (e.p != text.Length || double.IsNaN(v) || double.IsInfinity(v)) throw e.Error();
            return v;
        }

        /// <summary>Returns null when the text can be evaluated, otherwise the problem.</summary>
        public static string Validate(string text)
        {
            try { Eval(text, n => 1, (a, b) => a); return null; }
            catch (FormatException ex) { return ex.Message; }
        }

        public static bool IsName(string text)
        {
            if (string.IsNullOrEmpty(text) || !(char.IsLetter(text[0]) || text[0] == '_')) return false;
            foreach (char c in text) if (!char.IsLetterOrDigit(c) && c != '_') return false;
            return text != "true" && text != "false" && text != "random";
        }

        FormatException Error() { return new FormatException(L.F("Cannot understand the value \"{0}\".", s)); }

        void SkipWs() { while (p < s.Length && char.IsWhiteSpace(s[p])) p++; }

        bool Eat(char c)
        {
            SkipWs();
            if (p >= s.Length || s[p] != c) return false;
            p++;
            return true;
        }

        double Sum()
        {
            double v = Product();
            while (true)
            {
                if (Eat('+')) v += Product();
                else if (Eat('-')) v -= Product();
                else return v;
            }
        }

        double Product()
        {
            double v = Unary();
            while (true)
            {
                if (Eat('*')) v *= Unary();
                else if (Eat('/')) { double d = Unary(); v = d == 0 ? 0 : v / d; }
                else if (Eat('%')) { double d = Unary(); v = d == 0 ? 0 : v % d; }
                else return v;
            }
        }

        double Unary()
        {
            if (++depth > 100) throw Error();
            double v = Primary();
            depth--;
            return v;
        }

        double Primary()
        {
            if (Eat('-')) return -Unary();
            if (Eat('('))
            {
                double v = Sum();
                if (!Eat(')')) throw Error();
                return v;
            }
            SkipWs();
            int start = p;
            if (p < s.Length && (char.IsDigit(s[p]) || s[p] == '.'))
            {
                while (p < s.Length && (char.IsDigit(s[p]) || s[p] == '.')) p++;
                double n;
                if (!double.TryParse(s.Substring(start, p - start), NumberStyles.Float, CultureInfo.InvariantCulture, out n)) throw Error();
                return n;
            }
            while (p < s.Length && (char.IsLetterOrDigit(s[p]) || s[p] == '_')) p++;
            if (p == start) throw Error();
            string name = s.Substring(start, p - start);
            if (name == "true") return 1;
            if (name == "false") return 0;
            if (name != "random") return variable(name);
            if (!Eat('(')) throw Error();
            double a = Sum();
            if (!Eat(',')) throw Error();
            double b = Sum();
            if (!Eat(')')) throw Error();
            return random(a, b);
        }
    }
}
