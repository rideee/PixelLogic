using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PixelLogic.Core
{
    /// <summary>Minimal JSON object that keeps key order; scalars are string, double, bool or null.</summary>
    public class JsonObject
    {
        public readonly List<KeyValuePair<string, object>> Items = new List<KeyValuePair<string, object>>();

        public object this[string key]
        {
            get
            {
                foreach (var kv in Items) if (kv.Key == key) return kv.Value;
                return null;
            }
            set
            {
                for (int i = 0; i < Items.Count; i++)
                    if (Items[i].Key == key) { Items[i] = new KeyValuePair<string, object>(key, value); return; }
                Items.Add(new KeyValuePair<string, object>(key, value));
            }
        }

        public string Str(string key, string def = "")
        {
            object v = this[key];
            return v == null ? def : Json.ScalarToString(v);
        }

        public double Num(string key, double def)
        {
            double d;
            return double.TryParse(Str(key, ""), NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : def;
        }

        public int Int(string key, int def) { return (int)Math.Max(int.MinValue, Math.Min(int.MaxValue, Num(key, def))); }

        public bool Bool(string key, bool def)
        {
            object v = this[key];
            return v is bool ? (bool)v : def;
        }

        public JsonObject Obj(string key) { return this[key] as JsonObject; }
        public List<object> List(string key) { return this[key] as List<object> ?? new List<object>(); }
    }

    public static class Json
    {
        const int MaxDepth = 200;

        public static string ScalarToString(object v)
        {
            if (v == null) return "";
            if (v is bool) return (bool)v ? "true" : "false";
            if (v is double) return ((double)v).ToString("R", CultureInfo.InvariantCulture);
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        /// <summary>Turns "12" / "true" into real JSON scalars when the conversion is loss-free, so files stay readable.</summary>
        public static object StringToScalar(string s)
        {
            if (s == "true") return true;
            if (s == "false") return false;
            double d;
            if (s != null && s.Length > 0 && s.Length < 16 &&
                double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) &&
                !double.IsInfinity(d) && !double.IsNaN(d) && d.ToString("R", CultureInfo.InvariantCulture) == s) return d;
            return s;
        }

        public static string Write(object value)
        {
            var sb = new StringBuilder();
            Write(sb, value, 0);
            return sb.ToString();
        }

        static void Write(StringBuilder sb, object v, int indent)
        {
            var o = v as JsonObject;
            var l = v as List<object>;
            if (v == null) sb.Append("null");
            else if (o != null)
            {
                if (o.Items.Count == 0) { sb.Append("{}"); return; }
                sb.Append("{\n");
                for (int i = 0; i < o.Items.Count; i++)
                {
                    sb.Append(' ', (indent + 1) * 2);
                    WriteString(sb, o.Items[i].Key);
                    sb.Append(": ");
                    Write(sb, o.Items[i].Value, indent + 1);
                    sb.Append(i < o.Items.Count - 1 ? ",\n" : "\n");
                }
                sb.Append(' ', indent * 2).Append('}');
            }
            else if (l != null)
            {
                if (l.Count == 0) { sb.Append("[]"); return; }
                sb.Append("[\n");
                for (int i = 0; i < l.Count; i++)
                {
                    sb.Append(' ', (indent + 1) * 2);
                    Write(sb, l[i], indent + 1);
                    sb.Append(i < l.Count - 1 ? ",\n" : "\n");
                }
                sb.Append(' ', indent * 2).Append(']');
            }
            else if (v is string) WriteString(sb, (string)v);
            else if (v is bool) sb.Append((bool)v ? "true" : "false");
            else sb.Append(ScalarToString(Convert.ToDouble(v, CultureInfo.InvariantCulture)));
        }

        static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                if (c == '"') sb.Append("\\\"");
                else if (c == '\\') sb.Append("\\\\");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            sb.Append('"');
        }

        public static object Parse(string text)
        {
            int pos = text.Length > 0 && text[0] == '﻿' ? 1 : 0;
            object v = ReadValue(text, ref pos, 0);
            SkipWs(text, ref pos);
            if (pos != text.Length) throw Error(pos);
            return v;
        }

        public static JsonObject ParseObject(string text)
        {
            var o = Parse(text) as JsonObject;
            if (o == null) throw new FormatException("JSON: an object was expected");
            return o;
        }

        static FormatException Error(int pos) { return new FormatException("Invalid JSON at character " + pos); }

        static void SkipWs(string s, ref int p) { while (p < s.Length && char.IsWhiteSpace(s[p])) p++; }

        static object ReadValue(string s, ref int p, int depth)
        {
            if (depth > MaxDepth) throw new FormatException("JSON is nested too deeply");
            SkipWs(s, ref p);
            if (p >= s.Length) throw Error(p);
            char c = s[p];
            if (c == '{')
            {
                var o = new JsonObject();
                p++; SkipWs(s, ref p);
                if (p < s.Length && s[p] == '}') { p++; return o; }
                while (true)
                {
                    SkipWs(s, ref p);
                    if (p >= s.Length || s[p] != '"') throw Error(p);
                    string key = ReadString(s, ref p);
                    SkipWs(s, ref p);
                    if (p >= s.Length || s[p] != ':') throw Error(p);
                    p++;
                    o[key] = ReadValue(s, ref p, depth + 1);
                    SkipWs(s, ref p);
                    if (p < s.Length && s[p] == ',') { p++; continue; }
                    if (p < s.Length && s[p] == '}') { p++; return o; }
                    throw Error(p);
                }
            }
            if (c == '[')
            {
                var l = new List<object>();
                p++; SkipWs(s, ref p);
                if (p < s.Length && s[p] == ']') { p++; return l; }
                while (true)
                {
                    l.Add(ReadValue(s, ref p, depth + 1));
                    SkipWs(s, ref p);
                    if (p < s.Length && s[p] == ',') { p++; continue; }
                    if (p < s.Length && s[p] == ']') { p++; return l; }
                    throw Error(p);
                }
            }
            if (c == '"') return ReadString(s, ref p);
            if (Match(s, ref p, "true")) return true;
            if (Match(s, ref p, "false")) return false;
            if (Match(s, ref p, "null")) return null;
            int start = p;
            while (p < s.Length && "+-0123456789.eE".IndexOf(s[p]) >= 0) p++;
            double d;
            if (p > start && double.TryParse(s.Substring(start, p - start), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            throw Error(start);
        }

        static bool Match(string s, ref int p, string word)
        {
            if (string.CompareOrdinal(s, p, word, 0, word.Length) != 0) return false;
            p += word.Length;
            return true;
        }

        static string ReadString(string s, ref int p)
        {
            p++;
            var sb = new StringBuilder();
            while (p < s.Length)
            {
                char c = s[p++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (p >= s.Length) break;
                c = s[p++];
                switch (c)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        int code;
                        if (p + 4 > s.Length || !int.TryParse(s.Substring(p, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code)) throw Error(p);
                        sb.Append((char)code);
                        p += 4;
                        break;
                    default: sb.Append(c); break;
                }
            }
            throw Error(p);
        }
    }
}
