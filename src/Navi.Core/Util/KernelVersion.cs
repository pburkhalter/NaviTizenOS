using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Navi.Core.Util
{
    /// <summary>
    /// The kernel's release and build date (Einstellungen → System, owner 2026-12-05; Android's core/KernelVersion.kt),
    /// read from Linux's `/proc/version`: `Linux version 4.1.10 (abuild@builder) (gcc …) #1 SMP PREEMPT Wed Jan 16 21:18:26
    /// KST 2019`. The release is the word after „Linux version“; the date is the build stamp after `#&lt;n&gt;` and its flags
    /// (SMP, PREEMPT, PREEMPT_DYNAMIC …), taken as written (its own time zone, no conversion). <see cref="Built"/> null: no
    /// stamp that reads as a date. Pure text, no I/O: the caller reads the file on a worker, or builds the line from
    /// uname(2)'s release and version where the file is closed. CoreCheck runs Android's samples.
    /// </summary>
    public sealed class KernelVersion
    {
        public string Release { get; }
        /// <summary>The build date (a day, no time), or null.</summary>
        public DateTime? Built { get; }

        public KernelVersion(string release, DateTime? built) { Release = release ?? ""; Built = built; }

        /// <summary>The release's version numbers alone („5.10.136“ of `5.10.136-android12-9-…`): what a settings row has room for.</summary>
        public string Version
        {
            get
            {
                var m = Numbers.Match(Release);
                return m.Success ? m.Value : Release;
            }
        }

        static readonly Regex Numbers = new Regex(@"^\d+(?:\.\d+)+", RegexOptions.CultureInvariant);
        static readonly Regex ReleaseRx = new Regex(@"Linux version (\S+)", RegexOptions.CultureInvariant);
        static readonly string[] Months = { "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec" };

        /// <summary>`Fri Nov 12 11:36:25 UTC 2021`, `Wed Jan 16 21:18:26 KST 2019`, `Mon Oct 9 10:00:00 +0200 2023` (zone optional).</summary>
        static readonly Regex Stamp = new Regex(
            @"\b(?:Mon|Tue|Wed|Thu|Fri|Sat|Sun)\s+(Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)\s+(\d{1,2})\s+\d{1,2}:\d{2}(?::\d{2})?(?:\s+[A-Za-z][A-Za-z0-9+-]{0,7}|\s+[+-]\d{4})?\s+(\d{4})\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Debian's kind: `#1 SMP PREEMPT_DYNAMIC Debian 6.1.55-1 (2023-09-29)`.</summary>
        static readonly Regex Iso = new Regex(@"\b(\d{4})-(\d{2})-(\d{2})\b", RegexOptions.CultureInvariant);

        static readonly Regex BuildNumber = new Regex(@"#\d+", RegexOptions.CultureInvariant);

        /// <summary>[text] from `/proc/version`; null when it names no release.</summary>
        public static KernelVersion Parse(string text)
        {
            text = text ?? "";
            var r = ReleaseRx.Match(text);
            if (!r.Success) return null;
            var release = r.Groups[1].Value;
            // The stamp follows the build number: search from the last "#<n>" on (a compiler's own date stays out).
            var numbers = BuildNumber.Matches(text);
            if (numbers.Count == 0) return new KernelVersion(release, null);
            int from = numbers[numbers.Count - 1].Index;
            DateTime? built = null;
            var stamps = Stamp.Matches(text, from);
            if (stamps.Count > 0)
            {
                var m = stamps[stamps.Count - 1];
                built = Date(m.Groups[3].Value, Array.IndexOf(Months, m.Groups[1].Value.ToLowerInvariant()) + 1, m.Groups[2].Value);
            }
            else
            {
                var isos = Iso.Matches(text, from);
                if (isos.Count > 0)
                {
                    var m = isos[isos.Count - 1];
                    built = Date(m.Groups[1].Value, int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), m.Groups[3].Value);
                }
            }
            return new KernelVersion(release, built);
        }

        static readonly Regex Compact = new Regex(@"(?<!\d)((?:19|20)\d{2})[.\-/]?(\d{2})[.\-/]?(\d{2})(?!\d)", RegexOptions.CultureInvariant);

        /// <summary>
        /// A date in [s] as a system's build information may write it (Tizen's `system/build.date`; not known on the Mac,
        /// the TV session checks the Q60R's): a stamp like the kernel's (`Wed Jan 16 21:18:26 KST 2019`), `2019-01-16`,
        /// `2019.01.16` or `20190116[.2128]`; null when nothing reads as a date.
        /// </summary>
        public static DateTime? DateIn(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            var st = Stamp.Matches(s);
            if (st.Count > 0)
            {
                var m = st[st.Count - 1];
                return Date(m.Groups[3].Value, Array.IndexOf(Months, m.Groups[1].Value.ToLowerInvariant()) + 1, m.Groups[2].Value);
            }
            var c = Compact.Match(s);
            return c.Success ? Date(c.Groups[1].Value, int.Parse(c.Groups[2].Value, CultureInfo.InvariantCulture), c.Groups[3].Value) : null;
        }

        static DateTime? Date(string year, int month, string day)
        {
            try { return new DateTime(int.Parse(year, CultureInfo.InvariantCulture), month, int.Parse(day, CultureInfo.InvariantCulture)); }
            catch (ArgumentOutOfRangeException) { return null; }
            catch (FormatException) { return null; }
        }
    }
}
