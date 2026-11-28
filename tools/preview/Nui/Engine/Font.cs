using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Navi.Preview
{
    /// <summary>
    /// Text metrics from the agreed stand-in for the TV's font: Roboto (.tools/Roboto.ttf, a variable font; tools/shot.py
    /// renders with the same file). Advances from hmtx with the weight axis applied through HVAR (bold = wght 700, what
    /// Chrome picks for font-weight 700), kerning from GPOS pair adjustment (the 'kern' feature of the Latin script,
    /// with its variation deltas, applied like HarfBuzz), line height from hhea rounded like FreeType (ascender up,
    /// descender down to whole pixels, as DALi gets them). No other shaping (no ligatures); a character Roboto lacks
    /// counts as .notdef. Reading the tables needs no package: the format is small and fixed (OpenType 1.8).
    /// </summary>
    internal sealed class Font
    {
        static Font instance;
        public static Font Default => instance ?? (instance = new Font(File.ReadAllBytes(Host.FontFile)));

        readonly byte[] d;
        readonly Dictionary<string, int> tables = new Dictionary<string, int>();
        public readonly int Upm, Ascender, Descender;
        /// <summary>head.flags bit 3 ("force ppem to integer"): FreeType's TrueType driver then rounds the line metrics.</summary>
        public readonly bool IntegerPpem;
        readonly int numHMetrics, hmtx;
        readonly int cmap4 = -1, cmap12 = -1;
        readonly (string tag, float min, float def, float max)[] axes;
        readonly List<(float from, float to)>[] avar;
        readonly VarStore hvarStore, gdefStore;
        readonly int hvarMap = -1;
        readonly List<int> kernSubtables = new List<int>();
        readonly Dictionary<int, int> glyphs = new Dictionary<int, int>();
        readonly Dictionary<(int gid, int weight), float> advances = new Dictionary<(int, int), float>();
        readonly Dictionary<(int a, int b, int weight), float> kerns = new Dictionary<(int, int, int), float>();
        readonly Dictionary<int, float[]> coords = new Dictionary<int, float[]>();

        public Font(byte[] data)
        {
            d = data;
            int n = U16(4);
            for (int i = 0; i < n; i++) tables[Encoding.ASCII.GetString(d, 12 + 16 * i, 4)] = (int)U32(12 + 16 * i + 8);
            int head = tables["head"], hhea = tables["hhea"];
            Upm = U16(head + 18);
            IntegerPpem = (U16(head + 16) & 8) != 0;
            Ascender = S16(hhea + 4);
            Descender = S16(hhea + 6);
            numHMetrics = U16(hhea + 34);
            hmtx = tables["hmtx"];

            int cm = tables["cmap"];
            for (int i = 0, count = U16(cm + 2); i < count; i++)
            {
                int pid = U16(cm + 4 + 8 * i), eid = U16(cm + 6 + 8 * i), off = cm + (int)U32(cm + 8 + 8 * i);
                int fmt = U16(off);
                if (fmt == 12 && (pid == 3 && eid == 10 || pid == 0)) cmap12 = off;
                if (fmt == 4 && (pid == 3 && eid == 1 || pid == 0)) cmap4 = off;
            }

            if (tables.TryGetValue("fvar", out int fvar))
            {
                int axesOff = fvar + U16(fvar + 4), count = U16(fvar + 8), size = U16(fvar + 10);
                axes = new (string, float, float, float)[count];
                for (int i = 0; i < count; i++)
                {
                    int p = axesOff + i * size;
                    axes[i] = (Encoding.ASCII.GetString(d, p, 4), Fixed(p + 4), Fixed(p + 8), Fixed(p + 12));
                }
            }
            else axes = new (string, float, float, float)[0];

            avar = new List<(float, float)>[axes.Length];
            if (tables.TryGetValue("avar", out int av))
            {
                int p = av + 8;
                for (int a = 0; a < Math.Min(axes.Length, U16(av + 6)); a++)
                {
                    int pairs = U16(p); p += 2;
                    avar[a] = new List<(float, float)>();
                    for (int k = 0; k < pairs; k++, p += 4) avar[a].Add((F2Dot14(p), F2Dot14(p + 2)));
                }
            }

            if (tables.TryGetValue("HVAR", out int hvar))
            {
                hvarStore = new VarStore(this, hvar + (int)U32(hvar + 4));
                uint map = U32(hvar + 8);
                if (map != 0) hvarMap = hvar + (int)map;
            }

            if (tables.TryGetValue("GDEF", out int gdef) && U16(gdef) == 1 && U16(gdef + 2) >= 3)
            {
                uint store = U32(gdef + 14);
                if (store != 0) gdefStore = new VarStore(this, gdef + (int)store);
            }

            if (tables.TryGetValue("GPOS", out int gpos)) FindKerning(gpos);
        }

        // ---- public measures ------------------------------------------------------------------------------------------

        /// <summary>
        /// The first baseline below a label's top at [px] pixels per em: FreeType's size metrics, which DALi's text layout
        /// uses (line ascender). A TrueType font with head flag 8 (Roboto) has them rounded by the TrueType driver
        /// (tt_size_reset); other fonts get FreeType's grid fit (ascender rounded up, descender down).
        /// </summary>
        public float Ascent(float px) => (float)(IntegerPpem ? Math.Round(Ascender * px / Upm, MidpointRounding.AwayFromZero) : Math.Ceiling(Ascender * px / Upm));

        /// <summary>The descent below the baseline (positive), rounded like <see cref="Ascent"/>.</summary>
        public float Descent(float px) => (float)(IntegerPpem ? -Math.Round(Descender * px / Upm, MidpointRounding.AwayFromZero) : -Math.Floor(Descender * px / Upm));

        /// <summary>DALi's line height: ascender + descent of the size metrics.</summary>
        public float LineHeight(float px) => Ascent(px) + Descent(px);

        /// <summary>The advance width of [text] in pixels (kerned), at [weight] (100…900).</summary>
        public float Width(string text, float px, int weight)
        {
            if (string.IsNullOrEmpty(text) || px <= 0) return 0f;
            var g = Glyphs(text);
            float units = 0;
            for (int i = 0; i < g.Count; i++) units += Advance(g[i], weight);
            units += KernTotal(g, weight);
            return units * px / Upm;
        }

        /// <summary>
        /// Lines of [text] wrapped greedily at [width] px (paragraphs at '\n', breaks after spaces and hyphens, a word
        /// wider than the line broken between characters), like DALi's word wrap.
        /// </summary>
        public int Lines(string text, float px, int weight, float width)
        {
            if (string.IsNullOrEmpty(text)) return 1;
            int lines = 0;
            foreach (var para in text.Split('\n'))
            {
                lines++;
                float line = 0;
                foreach (var word in Words(para))
                {
                    float w = Width(word.TrimEnd(' '), px, weight), full = Width(word, px, weight);
                    if (line > 0 && line + w > width + 0.01f) { lines++; line = 0; }
                    if (line == 0 && w > width + 0.01f)
                    {
                        // A word longer than the line: character by character.
                        float run = 0;
                        foreach (var ch in word)
                        {
                            float cw = Width(ch.ToString(), px, weight);
                            if (run > 0 && run + cw > width + 0.01f) { lines++; run = 0; }
                            run += cw;
                        }
                        line = run;
                        continue;
                    }
                    line += full;
                }
            }
            return lines;
        }

        /// <summary>The widest paragraph (no wrapping) in px.</summary>
        public float WidestLine(string text, float px, int weight)
        {
            float max = 0;
            foreach (var para in (text ?? "").Split('\n')) max = Math.Max(max, Width(para, px, weight));
            return max;
        }

        static IEnumerable<string> Words(string para)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < para.Length; i++)
            {
                char c = para[i];
                sb.Append(c);
                bool next = i + 1 < para.Length;
                if ((c == ' ' && next && para[i + 1] != ' ') || (c == '-' && next && para[i + 1] != ' ' && sb.Length > 1)) { yield return sb.ToString(); sb.Clear(); }
            }
            if (sb.Length > 0) yield return sb.ToString();
        }

        // ---- glyphs and advances ----------------------------------------------------------------------------------------

        List<int> Glyphs(string text)
        {
            var g = new List<int>(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                int cp = text[i];
                if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) { cp = char.ConvertToUtf32(text[i], text[i + 1]); i++; }
                if (cp == '\r' || cp == '\n') continue;
                g.Add(Glyph(cp));
            }
            return g;
        }

        int Glyph(int cp)
        {
            if (glyphs.TryGetValue(cp, out int gid)) return gid;
            gid = cmap12 >= 0 ? Cmap12(cp) : cmap4 >= 0 && cp <= 0xFFFF ? Cmap4(cp) : 0;
            glyphs[cp] = gid;
            return gid;
        }

        int Cmap12(int cp)
        {
            uint groups = U32(cmap12 + 12);
            int lo = 0, hi = (int)groups - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2, p = cmap12 + 16 + 12 * mid;
                uint start = U32(p), end = U32(p + 4);
                if (cp < start) hi = mid - 1;
                else if (cp > end) lo = mid + 1;
                else return (int)(U32(p + 8) + (cp - start));
            }
            return 0;
        }

        int Cmap4(int cp)
        {
            int segs = U16(cmap4 + 6) / 2, ends = cmap4 + 14, starts = ends + 2 * segs + 2, deltas = starts + 2 * segs, ranges = deltas + 2 * segs;
            for (int i = 0; i < segs; i++)
            {
                if (cp > U16(ends + 2 * i)) continue;
                int start = U16(starts + 2 * i);
                if (cp < start) return 0;
                int delta = S16(deltas + 2 * i), ro = U16(ranges + 2 * i);
                if (ro == 0) return (cp + delta) & 0xFFFF;
                int g = U16(ranges + 2 * i + ro + 2 * (cp - start));
                return g == 0 ? 0 : (g + delta) & 0xFFFF;
            }
            return 0;
        }

        float Advance(int gid, int weight)
        {
            if (advances.TryGetValue((gid, weight), out float a)) return a;
            a = U16(hmtx + 4 * Math.Min(gid, numHMetrics - 1));
            if (hvarStore != null)
            {
                int outer = 0, inner = gid;
                if (hvarMap >= 0) (outer, inner) = DeltaSetIndex(hvarMap, gid);
                a += hvarStore.Delta(outer, inner, Coords(weight));
            }
            advances[(gid, weight)] = a;
            return a;
        }

        /// <summary>Normalized axis coordinates for a weight (the other axes at their default), avar applied.</summary>
        internal float[] Coords(int weight)
        {
            if (coords.TryGetValue(weight, out var c)) return c;
            c = new float[axes.Length];
            for (int i = 0; i < axes.Length; i++)
            {
                var (tag, min, def, max) = axes[i];
                float v = tag == "wght" ? Math.Max(min, Math.Min(max, weight)) : def;
                float n = v < def ? (def > min ? (v - def) / (def - min) : 0) : v > def ? (max > def ? (v - def) / (max - def) : 0) : 0;
                if (avar[i] != null && avar[i].Count > 1)
                {
                    var map = avar[i];
                    for (int k = 1; k < map.Count; k++)
                    {
                        if (n > map[k].from) continue;
                        var (f0, t0) = map[k - 1];
                        var (f1, t1) = map[k];
                        n = f1 == f0 ? t1 : t0 + (t1 - t0) * (n - f0) / (f1 - f0);
                        break;
                    }
                }
                c[i] = n;
            }
            coords[weight] = c;
            return c;
        }

        (int outer, int inner) DeltaSetIndex(int map, int gid)
        {
            int format = d[map], entry = d[map + 1];
            int count = format == 0 ? U16(map + 2) : (int)U32(map + 2), data = map + (format == 0 ? 4 : 6);
            int size = ((entry >> 4) & 3) + 1, innerBits = (entry & 0xF) + 1;
            int i = Math.Min(gid, count - 1), p = data + i * size;
            uint v = 0;
            for (int k = 0; k < size; k++) v = (v << 8) | d[p + k];
            return ((int)(v >> innerBits), (int)(v & ((1u << innerBits) - 1)));
        }

        // ---- kerning (GPOS lookup type 2, through type 9 extensions) ------------------------------------------------------

        void FindKerning(int gpos)
        {
            int scripts = gpos + U16(gpos + 4), features = gpos + U16(gpos + 6), lookups = gpos + U16(gpos + 8);
            int langSys = -1;
            foreach (var want in new[] { "latn", "DFLT" })
            {
                for (int i = 0, n = U16(scripts); i < n && langSys < 0; i++)
                {
                    if (Encoding.ASCII.GetString(d, scripts + 2 + 6 * i, 4) != want) continue;
                    int script = scripts + U16(scripts + 6 + 6 * i), def = U16(script);
                    if (def != 0) langSys = script + def;
                }
                if (langSys >= 0) break;
            }
            if (langSys < 0) return;
            var lookupIds = new SortedSet<int>();
            for (int i = 0, n = U16(langSys + 4); i < n; i++)
            {
                int fi = U16(langSys + 6 + 2 * i);
                if (Encoding.ASCII.GetString(d, features + 2 + 6 * fi, 4) != "kern") continue;
                int feature = features + U16(features + 6 + 6 * fi);
                for (int k = 0, m = U16(feature + 2); k < m; k++) lookupIds.Add(U16(feature + 4 + 2 * k));
            }
            foreach (int li in lookupIds)
            {
                int lookup = lookups + U16(lookups + 2 + 2 * li);
                int type = U16(lookup);
                for (int s = 0, n = U16(lookup + 4); s < n; s++)
                {
                    int sub = lookup + U16(lookup + 6 + 2 * s), t = type;
                    if (t == 9) { t = U16(sub + 2); sub += (int)U32(sub + 4); }
                    if (t == 2) kernSubtables.Add(sub);
                }
                kernSubtables.Add(-1); // lookup boundary
            }
        }

        /// <summary>The sum of the pair adjustments over the glyph run, lookup by lookup, as HarfBuzz applies them.</summary>
        float KernTotal(List<int> g, int weight)
        {
            if (kernSubtables.Count == 0 || g.Count < 2) return 0;
            float total = 0;
            int start = 0;
            while (start < kernSubtables.Count)
            {
                int end = kernSubtables.IndexOf(-1, start);
                if (end < 0) end = kernSubtables.Count;
                for (int i = 0; i + 1 < g.Count;)
                {
                    int step = 1;
                    for (int s = start; s < end; s++)
                    {
                        var r = Pair(kernSubtables[s], g[i], g[i + 1], weight);
                        if (r == null) continue;
                        total += r.Value.adv;
                        step = r.Value.skip;
                        break;
                    }
                    i += step;
                }
                start = end + 1;
            }
            return total;
        }

        (float adv, int skip)? Pair(int sub, int a, int b, int weight)
        {
            int fmt = U16(sub), cov = Coverage(sub + U16(sub + 2), a);
            if (cov < 0) return null;
            int vf1 = U16(sub + 4), vf2 = U16(sub + 6), size1 = ValueSize(vf1), size2 = ValueSize(vf2);
            int skip = vf2 != 0 ? 2 : 1;
            if (fmt == 1)
            {
                int set = sub + U16(sub + 10 + 2 * cov), count = U16(set), rec = 2 + size1 + size2;
                int lo = 0, hi = count - 1;
                while (lo <= hi)
                {
                    int mid = (lo + hi) / 2, p = set + 2 + mid * rec, second = U16(p);
                    if (b < second) hi = mid - 1;
                    else if (b > second) lo = mid + 1;
                    else return (Value(set, p + 2, vf1, weight) + Value(set, p + 2 + size1, vf2, weight), skip); // format 1: device offsets from the PairSet
                }
                return null;
            }
            if (fmt == 2)
            {
                int c1 = ClassOf(sub + U16(sub + 8), a), c2 = ClassOf(sub + U16(sub + 10), b);
                int n1 = U16(sub + 12), n2 = U16(sub + 14);
                if (c1 >= n1 || c2 >= n2) return null;
                int p = sub + 16 + (c1 * n2 + c2) * (size1 + size2);
                return (Value(sub, p, vf1, weight) + Value(sub, p + size1, vf2, weight), skip);
            }
            return null;
        }

        static int ValueSize(int f) { int n = 0; for (int b = f & 0xFF; b != 0; b >>= 1) n += b & 1; return 2 * n; }

        /// <summary>A value record's XAdvance (font units) with its variation delta (device offsets from [baseAt]).</summary>
        float Value(int baseAt, int p, int f, int weight)
        {
            if (f == 0) return 0;
            float adv = 0;
            int dev = 0;
            for (int bit = 1; bit <= 0x80; bit <<= 1)
            {
                if ((f & bit) == 0) continue;
                if (bit == 0x04) adv = S16(p);
                if (bit == 0x40) dev = U16(p);
                p += 2;
            }
            if (dev != 0 && gdefStore != null)
            {
                int t = baseAt + dev;
                if (U16(t + 4) == 0x8000) adv += gdefStore.Delta(U16(t), U16(t + 2), Coords(weight));
            }
            return adv;
        }

        int Coverage(int t, int gid)
        {
            int fmt = U16(t), n = U16(t + 2);
            int lo = 0, hi = n - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (fmt == 1)
                {
                    int g = U16(t + 4 + 2 * mid);
                    if (gid < g) hi = mid - 1; else if (gid > g) lo = mid + 1; else return mid;
                }
                else
                {
                    int p = t + 4 + 6 * mid, start = U16(p), end = U16(p + 2);
                    if (gid < start) hi = mid - 1; else if (gid > end) lo = mid + 1; else return U16(p + 4) + gid - start;
                }
            }
            return -1;
        }

        int ClassOf(int t, int gid)
        {
            int fmt = U16(t);
            if (fmt == 1)
            {
                int start = U16(t + 2), n = U16(t + 4);
                return gid >= start && gid < start + n ? U16(t + 6 + 2 * (gid - start)) : 0;
            }
            int lo = 0, hi = U16(t + 2) - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2, p = t + 4 + 6 * mid, s = U16(p), e = U16(p + 2);
                if (gid < s) hi = mid - 1; else if (gid > e) lo = mid + 1; else return U16(p + 4);
            }
            return 0;
        }

        // ---- reading ------------------------------------------------------------------------------------------------------

        internal int U16(int p) => (d[p] << 8) | d[p + 1];
        internal int S16(int p) => (short)U16(p);
        internal uint U32(int p) => (uint)((d[p] << 24) | (d[p + 1] << 16) | (d[p + 2] << 8) | d[p + 3]);
        internal int S32(int p) => (int)U32(p);
        internal float F2Dot14(int p) => S16(p) / 16384f;
        float Fixed(int p) => S32(p) / 65536f;
        internal byte Byte(int p) => d[p];

        /// <summary>An ItemVariationStore (HVAR, GDEF): deltas of items for normalized coordinates.</summary>
        sealed class VarStore
        {
            readonly Font f;
            readonly int regions, axisCount;
            readonly int[] data;

            public VarStore(Font f, int at)
            {
                this.f = f;
                regions = at + (int)f.U32(at + 2);
                axisCount = f.U16(regions);
                int n = f.U16(at + 6);
                data = new int[n];
                for (int i = 0; i < n; i++) data[i] = at + (int)f.U32(at + 8 + 4 * i);
            }

            public float Delta(int outer, int inner, float[] coords)
            {
                if (outer >= data.Length) return 0;
                int ivd = data[outer], items = f.U16(ivd), wordField = f.U16(ivd + 2), regionCount = f.U16(ivd + 4);
                if (inner >= items) return 0;
                bool longWords = (wordField & 0x8000) != 0;
                int words = wordField & 0x7FFF, wordSize = longWords ? 4 : 2, smallSize = longWords ? 2 : 1;
                int rowSize = words * wordSize + (regionCount - words) * smallSize;
                int row = ivd + 6 + 2 * regionCount + inner * rowSize;
                float sum = 0;
                for (int r = 0; r < regionCount; r++)
                {
                    float scalar = Scalar(f.U16(ivd + 6 + 2 * r), coords);
                    if (scalar == 0) continue;
                    int delta;
                    if (r < words) delta = longWords ? f.S32(row + 4 * r) : f.S16(row + 2 * r);
                    else
                    {
                        int p = row + words * wordSize + (r - words) * smallSize;
                        delta = longWords ? f.S16(p) : (sbyte)f.Byte(p);
                    }
                    sum += scalar * delta;
                }
                return sum;
            }

            float Scalar(int region, float[] coords)
            {
                float s = 1;
                int p = regions + 4 + region * axisCount * 6;
                for (int a = 0; a < axisCount; a++, p += 6)
                {
                    float start = f.F2Dot14(p), peak = f.F2Dot14(p + 2), end = f.F2Dot14(p + 4);
                    if (peak == 0 || start > peak || peak > end || (start < 0 && end > 0)) continue;
                    float v = a < coords.Length ? coords[a] : 0;
                    if (v == peak) continue;
                    if (v <= start || v >= end) return 0;
                    s *= v < peak ? (v - start) / (peak - start) : (end - v) / (end - peak);
                }
                return s;
            }
        }
    }
}
