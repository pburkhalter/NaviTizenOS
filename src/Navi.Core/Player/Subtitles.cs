using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Navi.Core.Net;

namespace Navi.Core.Player
{
    /// <summary>
    /// The cues of an external text subtitle, sorted by start (ms). The player shows them itself: one callback per change
    /// (<see cref="NextChange"/>) from the playback position, no polling. (Tizen's own path, <c>SetSubtitle</c>, needs a
    /// local file; Android's joins lines without breaks and never clears a cue that ended.) Android's player/Subtitles.kt.
    /// </summary>
    public sealed class Cues
    {
        const int Overlap = 3;
        readonly long[] start, end;
        readonly string[] text;

        public Cues(long[] start, long[] end, string[] text) { this.start = start; this.end = end; this.text = text; }

        public int Size => start.Length;

        /// <summary>The last cue starting at or before [pos], or −1.</summary>
        int Last(long pos)
        {
            int lo = 0, hi = start.Length - 1, found = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (start[mid] <= pos) { found = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return found;
        }

        /// <summary>What shows at [pos]: the active cue(s), "" for none.</summary>
        public string TextAt(long pos)
        {
            int i = Last(pos);
            if (i < 0) return "";
            int from = i;
            while (from > 0 && i - from < Overlap && end[from - 1] > pos) from--;
            var active = new List<int>(2);
            for (int k = from; k <= i; k++) if (end[k] > pos) active.Add(k);
            switch (active.Count)
            {
                case 0: return "";
                case 1: return text[active[0]];
                default: return string.Join("\n", active.Select(k => text[k]));
            }
        }

        /// <summary>The next time after [pos] when the shown text changes; <see cref="long.MaxValue"/> after the last cue.</summary>
        public long NextChange(long pos)
        {
            int i = Last(pos);
            long next = i + 1 < start.Length ? start[i + 1] : long.MaxValue;
            for (int j = i; j >= 0 && i - j <= Overlap; j--)
                if (end[j] > pos && end[j] < next) next = end[j];
            return next;
        }
    }

    public static class Subtitles
    {
        static readonly Regex Tags = new Regex("<[^>]*>|\\{\\\\[^}]*\\}", RegexOptions.CultureInvariant);
        static readonly Regex Time = new Regex(
            "^((?:[0-9]+:)?[0-9]{1,2}:[0-9]{2}[.,][0-9]{1,3})\\s+-->\\s+((?:[0-9]+:)?[0-9]{1,2}:[0-9]{2}[.,][0-9]{1,3}).*$", RegexOptions.CultureInvariant);
        static readonly Regex BlankLine = new Regex("\n[ \t]*\n", RegexOptions.CultureInvariant);
        static readonly Regex LineBreak = new Regex("\r\n|\n|\r", RegexOptions.CultureInvariant);

        /// <summary>
        /// Blocking (a worker). The cues of [url] (SubRip or WebVTT), or null when it cannot be fetched or holds none.
        /// Fetched only when picked, with a long timeout: a server extracting a text track from an MKV needed more than 20 s.
        /// </summary>
        public static Cues Fetch(string url, IReadOnlyDictionary<string, string> headers)
        {
            var h = new Dictionary<string, string>();
            if (headers != null) foreach (var kv in headers) h[kv.Key] = kv.Value;
            h["Accept"] = "*/*";
            Http.Response r;
            try { r = Http.Get(url, h, timeoutMs: 120_000).GetAwaiter().GetResult(); }
            catch (Exception e)
            {
                PluginRegistry.Log("player: subtitle fetch failed: " + e.GetType().Name);
                return null;
            }
            if (!r.Ok) { PluginRegistry.Log("player: subtitle fetch: HTTP " + r.Code); return null; }
            var c = Parse(r.Text());
            return c.Size > 0 ? c : null;
        }

        /// <summary>SubRip and WebVTT alike: blocks with a "start --> end" line, the text below it; headers and notes skipped.</summary>
        public static Cues Parse(string src)
        {
            var starts = new List<long>();
            var ends = new List<long>();
            var texts = new List<string>();
            var s = (src ?? "").TrimStart('﻿').Replace("\r\n", "\n").Replace('\r', '\n');
            foreach (var block in BlankLine.Split(s))
            {
                var lines = block.Split('\n');
                int at = Array.FindIndex(lines, l => Time.IsMatch(l.Trim()));
                if (at < 0) continue;
                var m = Time.Match(lines[at].Trim());
                if (!m.Success) continue;
                var text = Plain(string.Join("\n", lines.Skip(at + 1)));
                if (text.Length == 0) continue;
                starts.Add(Ms(m.Groups[1].Value));
                ends.Add(Ms(m.Groups[2].Value));
                texts.Add(text);
            }
            var order = Enumerable.Range(0, starts.Count).OrderBy(i => starts[i]).ToArray();
            return new Cues(order.Select(i => starts[i]).ToArray(), order.Select(i => ends[i]).ToArray(), order.Select(i => texts[i]).ToArray());
        }

        static long Ms(string t)
        {
            var parts = t.Replace(',', '.').Split(':');
            long h = parts.Length == 3 ? long.Parse(parts[0]) : 0L;
            long m = long.Parse(parts[parts.Length - 2]);
            var last = parts[parts.Length - 1];
            int dot = last.IndexOf('.');
            long sec = long.Parse(dot < 0 ? last : last.Substring(0, dot));
            var frac = (dot < 0 ? "0" : last.Substring(dot + 1)).PadRight(3, '0').Substring(0, 3);
            return ((h * 60 + m) * 60 + sec) * 1000 + long.Parse(frac);
        }

        /// <summary>A cue as plain text: markup (<c>&lt;i&gt;</c>, <c>{\an8}</c>) removed, lines trimmed, blank ones dropped.</summary>
        public static string Plain(string cue) =>
            string.Join("\n", LineBreak.Split(Tags.Replace(cue ?? "", "")).Select(l => l.Trim()).Where(l => l.Length > 0));
    }
}
