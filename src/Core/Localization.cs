using System;
using System.Collections.Generic;

namespace PixelLogic.Core
{
    /// <summary>UI texts are written in English in the code; a translation table maps them to another language.</summary>
    public static class L
    {
        static Dictionary<string, string> table = new Dictionary<string, string>();

        public static void Load(string text) { table = Parse(text); }

        /// <summary>Parses lines of the form "English => Translation"; \n is a line break and # starts a comment.</summary>
        public static Dictionary<string, string> Parse(string text)
        {
            var d = new Dictionary<string, string>();
            foreach (string raw in (text ?? "").Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                int i = line.IndexOf(" => ", StringComparison.Ordinal);
                if (i > 0 && line[0] != '#') d[line.Substring(0, i).Replace("\\n", "\n")] = line.Substring(i + 4).Replace("\\n", "\n");
            }
            return d;
        }

        public static string T(string en)
        {
            string v;
            return en != null && table.TryGetValue(en, out v) ? v : en;
        }

        public static string F(string en, params object[] args) { return string.Format(T(en), args); }
    }
}
