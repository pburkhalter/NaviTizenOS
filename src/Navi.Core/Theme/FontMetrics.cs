using System;
using System.Collections.Generic;
using System.Text;

namespace Navi.Core.Theming
{
    /// <summary>
    /// Text widths of one static TrueType font (the shipped Roboto weights in res/fonts), Android's Paint.measureText for
    /// the design's geometry: pill and button widths, the chips that fit, the design's word wrap and ellipsis, without
    /// asking DALi (a NaturalSize lays the text out on the UI thread). Advances from hmtx, kerning from GPOS pair
    /// adjustment (the 'kern' feature of the Latin script, lookup by lookup as HarfBuzz applies it), so a width agrees
    /// with DALi's HarfBuzz layout of the same font. No other shaping; a character the font lacks counts as .notdef.
    /// Thread-safe after construction (the caches lock).
    /// </summary>
    public sealed class FontMetrics
    {
        readonly byte[] d;
        public readonly int Upm, Ascender, Descender;
        readonly int numHMetrics, hmtx, cmap4 = -1, cmap12 = -1;
        /// <summary>Pair adjustment subtables, one list per lookup in the feature's order.</summary>
        readonly List<List<int>> kern = new List<List<int>>();
        readonly Dictionary<int, int> glyphs = new Dictionary<int, int>();

        public FontMetrics(byte[] data)
        {
            d = data ?? throw new ArgumentNullException(nameof(data));
            var tables = new Dictionary<string, int>();
            for (int i = 0, n = U16(4); i < n; i++) tables[Encoding.ASCII.GetString(d, 12 + 16 * i, 4)] = (int)U32(12 + 16 * i + 8);
            int head = tables["head"], hhea = tables["hhea"];
            Upm = U16(head + 18);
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
            if (tables.TryGetValue("GPOS", out int gpos)) FindKerning(gpos);
        }

        /// <summary>The advance width of [text] in px at [px] pixels per em, kerned (line breaks count nothing).</summary>
        public float Width(string text, float px)
        {
            if (string.IsNullOrEmpty(text) || px <= 0) return 0f;
            var g = Glyphs(text);
            long units = 0;
            for (int i = 0; i < g.Count; i++) units += Advance(g[i]);
            units += KernTotal(g);
            return units * px / Upm;
        }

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
            lock (glyphs)
            {
                if (glyphs.TryGetValue(cp, out int gid)) return gid;
                gid = cmap12 >= 0 ? Cmap12(cp) : cmap4 >= 0 && cp <= 0xFFFF ? Cmap4(cp) : 0;
                glyphs[cp] = gid;
                return gid;
            }
        }

        int Cmap12(int cp)
        {
            int lo = 0, hi = (int)U32(cmap12 + 12) - 1;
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

        int Advance(int gid) => U16(hmtx + 4 * Math.Min(gid, numHMetrics - 1));

        // ---- kerning (GPOS lookup type 2, through type 9 extensions) --------------------------------------------------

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
            var ids = new SortedSet<int>();
            for (int i = 0, n = U16(langSys + 4); i < n; i++)
            {
                int fi = U16(langSys + 6 + 2 * i);
                if (Encoding.ASCII.GetString(d, features + 2 + 6 * fi, 4) != "kern") continue;
                int feature = features + U16(features + 6 + 6 * fi);
                for (int k = 0, m = U16(feature + 2); k < m; k++) ids.Add(U16(feature + 4 + 2 * k));
            }
            foreach (int li in ids)
            {
                int lookup = lookups + U16(lookups + 2 + 2 * li), type = U16(lookup);
                var subs = new List<int>();
                for (int s = 0, n = U16(lookup + 4); s < n; s++)
                {
                    int sub = lookup + U16(lookup + 6 + 2 * s), t = type;
                    if (t == 9) { t = U16(sub + 2); sub += (int)U32(sub + 4); }
                    if (t == 2) subs.Add(sub);
                }
                if (subs.Count > 0) kern.Add(subs);
            }
        }

        /// <summary>The sum of the pair adjustments over the glyph run, lookup by lookup.</summary>
        long KernTotal(List<int> g)
        {
            if (kern.Count == 0 || g.Count < 2) return 0;
            long total = 0;
            foreach (var subs in kern)
                for (int i = 0; i + 1 < g.Count;)
                {
                    int step = 1;
                    foreach (var sub in subs)
                    {
                        if (!Pair(sub, g[i], g[i + 1], out int adv, out int skip)) continue;
                        total += adv;
                        step = skip;
                        break;
                    }
                    i += step;
                }
            return total;
        }

        bool Pair(int sub, int a, int b, out int adv, out int skip)
        {
            adv = 0;
            skip = 1;
            int fmt = U16(sub), cov = Coverage(sub + U16(sub + 2), a);
            if (cov < 0) return false;
            int vf1 = U16(sub + 4), vf2 = U16(sub + 6), size1 = ValueSize(vf1), size2 = ValueSize(vf2);
            skip = vf2 != 0 ? 2 : 1;
            if (fmt == 1)
            {
                int set = sub + U16(sub + 10 + 2 * cov), count = U16(set), rec = 2 + size1 + size2;
                int lo = 0, hi = count - 1;
                while (lo <= hi)
                {
                    int mid = (lo + hi) / 2, p = set + 2 + mid * rec, second = U16(p);
                    if (b < second) hi = mid - 1;
                    else if (b > second) lo = mid + 1;
                    else { adv = XAdvance(p + 2, vf1) + XAdvance(p + 2 + size1, vf2); return true; }
                }
                return false;
            }
            if (fmt == 2)
            {
                int c1 = ClassOf(sub + U16(sub + 8), a), c2 = ClassOf(sub + U16(sub + 10), b);
                int n1 = U16(sub + 12), n2 = U16(sub + 14);
                if (c1 >= n1 || c2 >= n2) return false;
                int p = sub + 16 + (c1 * n2 + c2) * (size1 + size2);
                adv = XAdvance(p, vf1) + XAdvance(p + size1, vf2);
                return true;
            }
            return false;
        }

        static int ValueSize(int f) { int n = 0; for (int b = f & 0xFF; b != 0; b >>= 1) n += b & 1; return 2 * n; }

        /// <summary>A value record's XAdvance (font units).</summary>
        int XAdvance(int p, int f)
        {
            for (int bit = 1; bit <= 0x80; bit <<= 1)
            {
                if ((f & bit) == 0) continue;
                if (bit == 0x04) return S16(p);
                p += 2;
            }
            return 0;
        }

        int Coverage(int t, int gid)
        {
            int fmt = U16(t), lo = 0, hi = U16(t + 2) - 1;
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
            if (U16(t) == 1)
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

        int U16(int p) => (d[p] << 8) | d[p + 1];
        int S16(int p) => (short)U16(p);
        uint U32(int p) => (uint)((d[p] << 24) | (d[p + 1] << 16) | (d[p + 2] << 8) | d[p + 3]);
    }
}
