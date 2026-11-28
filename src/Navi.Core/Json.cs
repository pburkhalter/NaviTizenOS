using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Navi.Core
{
    /// <summary>
    /// A small JSON reader/writer (objects → Dictionary, arrays → List, numbers → double), so the app needs no extra
    /// assemblies on the TV. Enough for the service APIs (box, Home Assistant, Spotify …) and the app's own files.
    /// </summary>
    public static class Json
    {
        /// <summary>Parses JSON; malformed input or nesting deeper than 64 throws FormatException.</summary>
        public static object Parse(string s)
        {
            int i = 0;
            try
            {
                var v = Value(s ?? "", ref i, 0);
                Ws(s, ref i);
                if (i != s.Length) throw new FormatException("trailing data");
                return v;
            }
            catch (IndexOutOfRangeException) { throw new FormatException("unexpected end of JSON"); }
            catch (ArgumentOutOfRangeException) { throw new FormatException("unexpected end of JSON"); }
        }

        static void Expect(string s, ref int i, char c)
        {
            Ws(s, ref i);
            if (s[i] != c) throw new FormatException($"'{c}' expected at {i}");
            i++;
        }

        static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

        static object Value(string s, ref int i, int depth)
        {
            if (depth > 64) throw new FormatException("JSON nested too deeply");
            Ws(s, ref i);
            if (i >= s.Length) return null;
            char c = s[i];
            if (c == '{')
            {
                var d = new Dictionary<string, object>();
                i++; Ws(s, ref i);
                if (s[i] == '}') { i++; return d; }
                while (true)
                {
                    Ws(s, ref i);
                    string k = Str(s, ref i);
                    Expect(s, ref i, ':');
                    d[k] = Value(s, ref i, depth + 1);
                    Ws(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    Expect(s, ref i, '}');
                    return d;
                }
            }
            if (c == '[')
            {
                var l = new List<object>();
                i++; Ws(s, ref i);
                if (s[i] == ']') { i++; return l; }
                while (true)
                {
                    l.Add(Value(s, ref i, depth + 1));
                    Ws(s, ref i);
                    if (s[i] == ',') { i++; continue; }
                    Expect(s, ref i, ']');
                    return l;
                }
            }
            if (c == '"') return Str(s, ref i);
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (s.Length - i >= 5 && string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int st = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            if (i == st) throw new FormatException($"unexpected '{c}' at {i}");
            return double.Parse(s.Substring(st, i - st), CultureInfo.InvariantCulture);
        }

        static string Str(string s, ref int i)
        {
            var sb = new StringBuilder();
            if (s[i] != '"') throw new FormatException($"string expected at {i}");
            i++;
            while (s[i] != '"')
            {
                char c = s[i++];
                if (c != '\\') { sb.Append(c); continue; }
                char e = s[i++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u': sb.Append((char)Convert.ToInt32(s.Substring(i, 4), 16)); i += 4; break;
                    default: sb.Append(e); break;
                }
            }
            i++;
            return sb.ToString();
        }

        public static string Quote(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s ?? "")
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }

        public static string Write(object v)
        {
            switch (v)
            {
                case null: return "null";
                case string s: return Quote(s);
                case bool b: return b ? "true" : "false";
                case double d: return double.IsNaN(d) || double.IsInfinity(d) ? "null" : d.ToString(CultureInfo.InvariantCulture);
                case float f: return f.ToString("0.###", CultureInfo.InvariantCulture);
                case int n: return n.ToString(CultureInfo.InvariantCulture);
                case long n: return n.ToString(CultureInfo.InvariantCulture);
                case IDictionary<string, object> d:
                {
                    var sb = new StringBuilder("{");
                    bool first = true;
                    foreach (var kv in d) { if (!first) sb.Append(','); first = false; sb.Append(Quote(kv.Key)).Append(':').Append(Write(kv.Value)); }
                    return sb.Append('}').ToString();
                }
                case System.Collections.IEnumerable e:
                {
                    var sb = new StringBuilder("[");
                    bool first = true;
                    foreach (var x in e) { if (!first) sb.Append(','); first = false; sb.Append(Write(x)); }
                    return sb.Append(']').ToString();
                }
                default: return Quote(v.ToString());
            }
        }
    }

    /// <summary>Convenience accessors on parsed JSON.</summary>
    public static class J
    {
        public static Dictionary<string, object> Obj(this object o, string k) =>
            (o as Dictionary<string, object>) != null && ((Dictionary<string, object>)o).TryGetValue(k, out var v) ? v as Dictionary<string, object> : null;

        public static List<object> Arr(this object o, string k) =>
            (o as Dictionary<string, object>) != null && ((Dictionary<string, object>)o).TryGetValue(k, out var v) ? v as List<object> ?? new List<object>() : new List<object>();

        public static string Str(this object o, string k, string def = "") =>
            (o as Dictionary<string, object>) != null && ((Dictionary<string, object>)o).TryGetValue(k, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : def;

        public static bool Bool(this object o, string k) =>
            (o as Dictionary<string, object>) != null && ((Dictionary<string, object>)o).TryGetValue(k, out var v) && v is bool b && b;

        public static double Num(this object o, string k, double def = 0) =>
            (o as Dictionary<string, object>) != null && ((Dictionary<string, object>)o).TryGetValue(k, out var v) && v is double d ? d : def;

        /// <summary>A whole number (JSON numbers are doubles; numeric strings are accepted too).</summary>
        public static long Long(this object o, string k, long def = 0)
        {
            if (!(o is Dictionary<string, object> d) || !d.TryGetValue(k, out var v) || v == null) return def;
            if (v is double n) return (long)n;
            return v is string s && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l : def;
        }

        public static int Int(this object o, string k, int def = 0) => (int)Long(o, k, def);

        /// <summary>True when the key exists with a non-null value.</summary>
        public static bool Has(this object o, string k) =>
            o is Dictionary<string, object> d && d.TryGetValue(k, out var v) && v != null;

        // ---- the opt helpers of Android's core/net/Json.kt: missing = the default, JSON null = null ----------------------

        /// <summary>The string at [k] (Android's str): null when the object is null, the key missing, its value JSON null or "".</summary>
        public static string StrOrNull(this object o, string k)
        {
            var s = Str(o, k, null);
            return string.IsNullOrEmpty(s) ? null : s;
        }

        /// <summary>A number at [k] as an int; null when missing, JSON null or not a number.</summary>
        public static int? IntOrNull(this object o, string k) => LongOrNull(o, k) is long l ? (int?)(int)l : null;

        /// <summary>A whole number at [k] (numeric strings too); null when missing, JSON null or not a number.</summary>
        public static long? LongOrNull(this object o, string k)
        {
            if (!(o is Dictionary<string, object> d) || !d.TryGetValue(k, out var v) || v == null) return null;
            if (v is double n) return (long)n;
            return v is string s && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? (long?)l : null;
        }

        /// <summary>A boolean at [k] ("true"/"false" strings too, as org.json reads them); [def] when missing or anything else.</summary>
        public static bool Bool(this object o, string k, bool def)
        {
            if (!(o is Dictionary<string, object> d) || !d.TryGetValue(k, out var v)) return def;
            if (v is bool b) return b;
            if (v is string s && bool.TryParse(s, out var p)) return p;
            return def;
        }

        /// <summary>A boolean at [k]; null when missing, JSON null or not a boolean.</summary>
        public static bool? BoolOrNull(this object o, string k) =>
            o is Dictionary<string, object> d && d.TryGetValue(k, out var v) && v is bool b ? (bool?)b : null;

        /// <summary>The entries as strings (a number or object as its JSON text), in order; JSON null and "" are left out (as <see cref="StrOrNull"/>).</summary>
        public static List<string> Strings(this List<object> a)
        {
            var outp = new List<string>(a?.Count ?? 0);
            if (a == null) return outp;
            foreach (var v in a)
            {
                if (v == null) continue;
                var s = v as string ?? Json.Write(v);
                if (s.Length > 0) outp.Add(s);
            }
            return outp;
        }

        /// <summary>The object entries, in order; other entries are left out.</summary>
        public static List<Dictionary<string, object>> Objects(this List<object> a)
        {
            var outp = new List<Dictionary<string, object>>(a?.Count ?? 0);
            if (a != null) foreach (var v in a) if (v is Dictionary<string, object> d) outp.Add(d);
            return outp;
        }

        /// <summary>[action] for every object entry, in order, without a list in between.</summary>
        public static void ForEachObject(this List<object> a, Action<Dictionary<string, object>> action)
        {
            if (a != null) foreach (var v in a) if (v is Dictionary<string, object> d) action(d);
        }
    }
}
