using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Navi.Core.Player
{
    // The player menu's rules (docs/design.md → player → menu; Android's player/PlayerPrefs.kt), free of views so they are
    // CoreCheck cases: the person's defaults, which tracks a stream starts with, what a series remembers, quality, speed
    // and picture size.

    /// <summary>
    /// The defaults of Einstellungen → Ansehen → Wiedergabe (config <c>watch.*</c>), read once per stream.
    /// [AudioLanguage] and [SubtitleLanguage] are ISO 639-1 codes ("" = the file's default audio / Navi's own language);
    /// [SubtitleMode] one of <see cref="Config.SubtitleModes"/> ("default" = the server's choice: the file's flags, the
    /// person's server settings); [PerSeries]: a choice made in an episode applies to the series' other episodes.
    /// </summary>
    public sealed class TrackPrefs
    {
        public string AudioLanguage { get; }
        public string SubtitleMode { get; }
        public string SubtitleLanguage { get; }
        public bool PerSeries { get; }

        public TrackPrefs(string audioLanguage = "", string subtitleMode = "default", string subtitleLanguage = "", bool perSeries = true)
        {
            AudioLanguage = audioLanguage ?? ""; SubtitleMode = subtitleMode ?? "default"; SubtitleLanguage = subtitleLanguage ?? "";
            PerSeries = perSeries;
        }

        public static TrackPrefs Of(Config cfg) => new TrackPrefs(cfg.AudioLanguage, cfg.SubtitleMode, cfg.SubtitleLanguage, cfg.RememberPerSeries);
    }

    /// <summary>
    /// How Navi draws text subtitles (<see cref="Config.SubtitleSizes"/>, <see cref="Config.SubtitleBackgrounds"/>,
    /// <see cref="Config.SubtitlePositions"/>): background "none" = the dark outline only, "shadow" = a soft drop shadow,
    /// "box" = a translucent box.
    /// </summary>
    public sealed class SubtitleStyle
    {
        public string Size { get; }
        public string Background { get; }
        public string Position { get; }

        public SubtitleStyle(string size = "medium", string background = "none", string position = "bottom")
        { Size = size ?? "medium"; Background = background ?? "none"; Position = position ?? "bottom"; }

        /// <summary>Text size in canvas px.</summary>
        public float TextPx => Size == "small" ? 36f : Size == "large" ? 54f : 44f;

        /// <summary>How far the line sits above its usual place (canvas px).</summary>
        public float Raise => Position == "raised" ? 110f : 0f;

        public static SubtitleStyle Of(Config cfg) => new SubtitleStyle(cfg.SubtitleSize, cfg.SubtitleBackground, cfg.SubtitlePosition);
    }

    /// <summary>
    /// Languages as the files and the settings name them. Android asks Java's Locale; .NET's culture names are not
    /// reliably there on the TV (and come only in the UI culture), so the ISO codes and the names in Navi's languages are
    /// data here (generated once from ICU's CLDR names, the source Java uses too). A new UI language adds its names;
    /// until then it gets the English ones.
    /// </summary>
    public static class Langs
    {
        /// <summary>The languages the settings offer (ISO 639-1), in this order.</summary>
        public static readonly IReadOnlyList<string> Choices = new[] { "de", "en", "fr", "it", "es", "ja" };

        /// <summary>ISO 639-2/B codes (as Matroska files often carry them) → 639-2/T.</summary>
        static readonly Dictionary<string, string> Bibliographic = new Dictionary<string, string>
        {
            ["ger"] = "deu", ["fre"] = "fra", ["dut"] = "nld", ["chi"] = "zho", ["cze"] = "ces", ["gre"] = "ell", ["per"] = "fas",
            ["rum"] = "ron", ["slo"] = "slk", ["ice"] = "isl", ["mac"] = "mkd", ["alb"] = "sqi", ["arm"] = "hye", ["baq"] = "eus",
            ["bur"] = "mya", ["geo"] = "kat", ["mao"] = "mri", ["may"] = "msa", ["tib"] = "bod", ["wel"] = "cym",
        };

        /// <summary>ISO 639-1 (or 639-2 where there is none) | 639-2/T | English name | German name.</summary>
        static readonly string[] Table =
        {
            "af|afr|Afrikaans|Afrikaans", "ak|aka|Akan|Akan", "am|amh|Amharic|Amharisch", "ar|ara|Arabic|Arabisch",
            "as|asm|Assamese|Assamesisch", "az|aze|Azerbaijani|Aserbaidschanisch", "ba|bak|Bashkir|Baschkirisch", "be|bel|Belarusian|Belarussisch",
            "bg|bul|Bulgarian|Bulgarisch", "bm|bam|Bambara|Bambara", "bn|ben|Bangla|Bengalisch", "bo|bod|Tibetan|Tibetisch",
            "br|bre|Breton|Bretonisch", "bs|bos|Bosnian|Bosnisch", "ca|cat|Catalan|Katalanisch", "ce|che|Chechen|Tschetschenisch",
            "co|cos|Corsican|Korsisch", "cr|cre|Cree|Cree", "cs|ces|Czech|Tschechisch", "cv|chv|Chuvash|Tschuwaschisch",
            "cy|cym|Welsh|Walisisch", "da|dan|Danish|Dänisch", "de|deu|German|Deutsch", "dv|div|Dhivehi|Dhivehi",
            "dz|dzo|Dzongkha|Dzongkha", "ee|ewe|Ewe|Ewe", "el|ell|Greek|Griechisch", "en|eng|English|Englisch",
            "eo|epo|Esperanto|Esperanto", "es|spa|Spanish|Spanisch", "et|est|Estonian|Estnisch", "eu|eus|Basque|Baskisch",
            "fa|fas|Persian|Persisch", "ff|ful|Fula|Ful", "fi|fin|Finnish|Finnisch", "fil|fil|Filipino|Filipino",
            "fo|fao|Faroese|Färöisch", "fr|fra|French|Französisch", "fy|fry|Western Frisian|Westfriesisch", "ga|gle|Irish|Irisch",
            "gd|gla|Scottish Gaelic|Gälisch (Schottland)", "gl|glg|Galician|Galicisch", "gn|grn|Guarani|Guaraní", "gsw|gsw|Swiss German|Schweizerdeutsch",
            "gu|guj|Gujarati|Gujarati", "gv|glv|Manx|Manx", "ha|hau|Hausa|Haussa", "he|heb|Hebrew|Hebräisch",
            "hi|hin|Hindi|Hindi", "hr|hrv|Croatian|Kroatisch", "ht|hat|Haitian Creole|Haiti-Kreolisch", "hu|hun|Hungarian|Ungarisch",
            "hy|hye|Armenian|Armenisch", "ia|ina|Interlingua|Interlingua", "id|ind|Indonesian|Indonesisch", "ie|ile|Interlingue|Interlingue",
            "ig|ibo|Igbo|Igbo", "ii|iii|Liangshan Yi|Yi", "io|ido|Ido|Ido", "is|isl|Icelandic|Isländisch",
            "it|ita|Italian|Italienisch", "iu|iku|Inuktitut|Inuktitut", "ja|jpn|Japanese|Japanisch", "jv|jav|Javanese|Javanisch",
            "ka|kat|Georgian|Georgisch", "ki|kik|Kikuyu|Kikuyu", "kk|kaz|Kazakh|Kasachisch", "kl|kal|Kalaallisut|Grönländisch",
            "km|khm|Khmer|Khmer", "kn|kan|Kannada|Kannada", "ko|kor|Korean|Koreanisch", "ks|kas|Kashmiri|Kaschmiri",
            "ku|kur|Kurdish|Kurdisch", "kw|cor|Cornish|Kornisch", "ky|kir|Kyrgyz|Kirgisisch", "la|lat|Latin|Latein",
            "lb|ltz|Luxembourgish|Luxemburgisch", "lg|lug|Ganda|Ganda", "ln|lin|Lingala|Lingala", "lo|lao|Lao|Laotisch",
            "lt|lit|Lithuanian|Litauisch", "lu|lub|Luba-Katanga|Luba-Katanga", "lv|lav|Latvian|Lettisch", "mg|mlg|Malagasy|Malagasy",
            "mi|mri|Māori|Māori", "mk|mkd|Macedonian|Mazedonisch", "ml|mal|Malayalam|Malayalam", "mn|mon|Mongolian|Mongolisch",
            "mr|mar|Marathi|Marathi", "ms|msa|Malay|Malaiisch", "mt|mlt|Maltese|Maltesisch", "my|mya|Burmese|Birmanisch",
            "nb|nob|Norwegian Bokmål|Norwegisch (Bokmål)", "nd|nde|North Ndebele|Nord-Ndebele", "ne|nep|Nepali|Nepalesisch", "nl|nld|Dutch|Niederländisch",
            "nn|nno|Norwegian Nynorsk|Norwegisch (Nynorsk)", "no|nor|Norwegian|Norwegisch", "nr|nbl|South Ndebele|Süd-Ndebele", "nv|nav|Navajo|Navajo",
            "ny|nya|Nyanja|Nyanja", "oc|oci|Occitan|Okzitanisch", "om|orm|Oromo|Oromo", "or|ori|Odia|Oriya",
            "os|oss|Ossetic|Ossetisch", "pa|pan|Punjabi|Punjabi", "pl|pol|Polish|Polnisch", "ps|pus|Pashto|Paschtu",
            "pt|por|Portuguese|Portugiesisch", "qu|que|Quechua|Quechua", "rm|roh|Romansh|Rätoromanisch", "rn|run|Rundi|Rundi",
            "ro|ron|Romanian|Rumänisch", "ru|rus|Russian|Russisch", "rw|kin|Kinyarwanda|Kinyarwanda", "sa|san|Sanskrit|Sanskrit",
            "sc|srd|Sardinian|Sardisch", "sd|snd|Sindhi|Sindhi", "se|sme|North Sámi|Nordsamisch", "sg|sag|Sango|Sango",
            "si|sin|Sinhala|Singhalesisch", "sk|slk|Slovak|Slowakisch", "sl|slv|Slovenian|Slowenisch", "sm|smo|Samoan|Samoanisch",
            "sn|sna|Shona|Shona", "so|som|Somali|Somali", "sq|sqi|Albanian|Albanisch", "sr|srp|Serbian|Serbisch",
            "ss|ssw|Swati|Swazi", "st|sot|Southern Sotho|Süd-Sotho", "su|sun|Sundanese|Sundanesisch", "sv|swe|Swedish|Schwedisch",
            "sw|swa|Swahili|Suaheli", "ta|tam|Tamil|Tamil", "te|tel|Telugu|Telugu", "tg|tgk|Tajik|Tadschikisch",
            "th|tha|Thai|Thailändisch", "ti|tir|Tigrinya|Tigrinya", "tk|tuk|Turkmen|Turkmenisch", "tl|tgl|Tagalog|Tagalog",
            "tn|tsn|Tswana|Tswana", "to|ton|Tongan|Tongaisch", "tr|tur|Turkish|Türkisch", "ts|tso|Tsonga|Tsonga",
            "tt|tat|Tatar|Tatarisch", "ug|uig|Uyghur|Uigurisch", "uk|ukr|Ukrainian|Ukrainisch", "ur|urd|Urdu|Urdu",
            "uz|uzb|Uzbek|Usbekisch", "ve|ven|Venda|Venda", "vi|vie|Vietnamese|Vietnamesisch", "wa|wln|Walloon|Wallonisch",
            "wo|wol|Wolof|Wolof", "xh|xho|Xhosa|Xhosa", "yi|yid|Yiddish|Jiddisch", "yo|yor|Yoruba|Yoruba",
            "yue|yue|Cantonese|Kantonesisch", "za|zha|Zhuang|Zhuang", "zh|zho|Chinese|Chinesisch", "zu|zul|Zulu|Zulu",
        };

        static readonly Dictionary<string, string> threeLetter = new Dictionary<string, string>();
        static readonly Dictionary<string, string> twoLetter = new Dictionary<string, string>();
        static readonly Dictionary<string, string[]> names = new Dictionary<string, string[]>();

        static Langs()
        {
            foreach (var row in Table)
            {
                var f = row.Split('|');
                threeLetter[f[0]] = f[1];
                twoLetter[f[1]] = f[0];
                names[f[1]] = new[] { f[2], f[3] };
            }
        }

        /// <summary>A comparable code (ISO 639-2/T: "deu" for "de", "ger", "deu", "de-CH"); null for none or "und".</summary>
        public static string Norm(string code)
        {
            if (code == null) return null;
            var c = code.Trim().ToLowerInvariant();
            int cut = c.IndexOfAny(new[] { '-', '_' });
            if (cut >= 0) c = c.Substring(0, cut);
            if (c.Length == 0 || c == "und" || c == "mul" || c == "zxx" || c == "mis") return null;
            if (Bibliographic.TryGetValue(c, out var t)) return t;
            if (c.Length == 2) return threeLetter.TryGetValue(c, out var three) ? three : c;
            return c;
        }

        public static bool Same(string a, string b)
        {
            var x = Norm(a);
            return x != null && x == Norm(b);
        }

        /// <summary>"Deutsch" in [language] (Navi's UI language, "de"/"en"), or null when the code is unknown.</summary>
        public static string Name(string code, string language)
        {
            var n = Norm(code);
            if (n == null || !names.TryGetValue(n, out var both)) return null;
            return language == "de" ? both[1] : both[0];
        }

        /// <summary>The two-letter code where there is one ("de" for "ger", "deu", "de-CH"), else the comparable one; null for none.</summary>
        public static string Short(string code)
        {
            var n = Norm(code);
            return n == null ? null : twoLetter.TryGetValue(n, out var two) ? two : n;
        }
    }

    /// <summary>The tracks a stream starts with: audio by server index (null = as the stream has it), subtitle (−1 = off).</summary>
    public sealed class TrackChoice
    {
        public int? Audio { get; }
        public int Subtitle { get; }
        public TrackChoice(int? audio, int subtitle) { Audio = audio; Subtitle = subtitle; }
    }

    /// <summary>
    /// What a series remembers of the last episode's choice: the audio language, and the subtitle language with its
    /// "forced" flag, or [SubtitleOff]. Codes as <see cref="Langs.Norm"/>; null = not chosen.
    /// </summary>
    public sealed class SeriesChoice
    {
        public string Audio { get; }
        public string Subtitle { get; }
        public bool Forced { get; }
        public bool SubtitleOff { get; }

        public SeriesChoice(string audio, string subtitle, bool forced = false, bool subtitleOff = false)
        { Audio = audio; Subtitle = subtitle; Forced = forced; SubtitleOff = subtitleOff; }
    }

    public static class Tracks
    {
        static readonly Regex Commentary = new Regex("comment|kommentar|commento|comentario|descri|deskription|audio ?desc",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>A commentary or audio description: never chosen for a language by itself.</summary>
        public static bool IsCommentary(MediaTrack t) => (t.Title != null && Commentary.IsMatch(t.Title)) || Commentary.IsMatch(t.Label);

        /// <summary>
        /// The tracks [src] starts with for [prefs] and what the series [remembered] (applied only with
        /// <see cref="TrackPrefs.PerSeries"/>). [uiLanguage] stands in for an empty subtitle language. Audio: the
        /// remembered, else the preferred language (its default-flagged track first, never a commentary), else the
        /// server's. Subtitles: the remembered language or "off"; else by mode: "off" none, "default" the server's,
        /// "always" the subtitle language (else the server's), "forced" a forced track in the audio's or the subtitle
        /// language, else none. Text tracks win over picture tracks (those are burnt in: the video is encoded).
        /// </summary>
        public static TrackChoice Choose(PlaybackSource src, TrackPrefs prefs, SeriesChoice remembered, string uiLanguage)
        {
            var memo = prefs.PerSeries ? remembered : null;
            var serverAudio = src.AudioIndex;
            int serverSub = src.SubtitleIndex is int si && si >= 0 ? si : -1;
            var audio = ChooseAudio(src.AudioTracks, memo?.Audio ?? (prefs.AudioLanguage.Length > 0 ? prefs.AudioLanguage : null)) ?? serverAudio;
            var audioLang = src.AudioTracks.FirstOrDefault(t => t.Index == audio)?.Language;
            var subs = src.SubtitleTracks;
            if (subs.Count == 0) return new TrackChoice(audio, serverSub);
            if (memo != null && (memo.SubtitleOff || memo.Subtitle != null))
            {
                if (memo.SubtitleOff) return new TrackChoice(audio, -1);
                var m = Best(subs.Where(t => Langs.Same(t.Language, memo.Subtitle) && t.Forced == memo.Forced));
                if (m != null) return new TrackChoice(audio, m.Index);
            }
            var subLang = prefs.SubtitleLanguage.Length > 0 ? prefs.SubtitleLanguage : uiLanguage;
            int sub;
            switch (prefs.SubtitleMode)
            {
                case "off": sub = -1; break;
                case "always":
                    sub = Best(subs.Where(t => Langs.Same(t.Language, subLang) && !t.Forced))?.Index
                        ?? Best(subs.Where(t => Langs.Same(t.Language, subLang)))?.Index ?? serverSub;
                    break;
                case "forced":
                    sub = Best(subs.Where(t => t.Forced && (Langs.Same(t.Language, audioLang) || Langs.Same(t.Language, subLang))))?.Index
                        ?? Best(subs.Where(t => t.Forced && string.IsNullOrEmpty(t.Language)))?.Index ?? -1;
                    break;
                default: sub = serverSub; break;
            }
            return new TrackChoice(audio, sub);
        }

        static int? ChooseAudio(IReadOnlyList<MediaTrack> tracks, string language)
        {
            if (language == null || tracks.Count < 2) return null;
            var inLang = tracks.Where(t => Langs.Same(t.Language, language) && !IsCommentary(t)).ToList();
            return (inLang.FirstOrDefault(t => t.IsDefault) ?? inLang.FirstOrDefault())?.Index;
        }

        /// <summary>Text before picture, plain before SDH, the default-flagged first; null for none.</summary>
        public static MediaTrack Best(IEnumerable<MediaTrack> tracks) =>
            tracks.OrderBy(t => t.Picture).ThenBy(t => t.HearingImpaired).ThenBy(t => !t.IsDefault).FirstOrDefault();

        /// <summary>
        /// Whether [src] carries every audio track of the file (direct play, or a static direct stream), so another one is
        /// a switch in the player; a server stream (HLS) carries only the one it was asked for.
        /// </summary>
        public static bool WholeFile(PlaybackSource src) => src.Method == PlayMethod.DirectPlay ||
            (src.Method == PlayMethod.DirectStream && src.Facts != null && src.Facts.OutContainer == null);

        /// <summary>Whether starting with [c] needs a new stream from the server: other audio in a server stream, or a burn-in.</summary>
        public static bool NeedsNewStream(PlaybackSource src, TrackChoice c)
        {
            if (c.Audio != null && c.Audio != src.AudioIndex && !WholeFile(src)) return true;
            int resolvedSub = src.SubtitleIndex is int si && si >= 0 ? si : -1;
            if (c.Subtitle == resolvedSub) return false;
            // A picture track is burnt in by the server; one that is burnt in now goes away only with a new stream.
            bool burned = resolvedSub >= 0 && !src.Subtitles.ContainsKey(resolvedSub);
            return burned || (c.Subtitle >= 0 && !src.Subtitles.ContainsKey(c.Subtitle));
        }

        /// <summary>
        /// The platform's audio index of the server's track [serverIndex] in a whole file whose player lists [localCount]
        /// audio tracks, or −1 when it cannot be told. The same count: the file's order. Fewer: the platform left out the
        /// tracks it does not decode (a TV lists no DTS or TrueHD: <see cref="TizenPlayer.UnlistedAudio"/>), so the
        /// server's tracks of the other codecs are matched in order. Android passes none (its reader lists every track).
        /// </summary>
        public static int LocalAudio(PlaybackSource src, int? serverIndex, int localCount, IReadOnlyCollection<string> unlisted = null)
        {
            if (serverIndex == null || localCount <= 0) return -1;
            var tracks = src.AudioTracks;
            if (tracks.Count != localCount && unlisted != null && unlisted.Count > 0)
                tracks = tracks.Where(t => t.Codec == null || !unlisted.Contains(t.Codec.Trim().ToLowerInvariant())).ToList();
            if (tracks.Count != localCount) return -1;
            for (int i = 0; i < tracks.Count; i++) if (tracks[i].Index == serverIndex) return i;
            return -1;
        }

        /// <summary>What a pick in the menu makes the series remember (the tracks shown now).</summary>
        public static SeriesChoice Remember(PlaybackSource src, int? audio, int subtitle)
        {
            var a = Langs.Norm(src.AudioTracks.FirstOrDefault(t => t.Index == audio)?.Language);
            var s = src.SubtitleTracks.FirstOrDefault(t => t.Index == subtitle);
            return new SeriesChoice(a, Langs.Norm(s?.Language), s?.Forced == true, subtitleOff: subtitle < 0);
        }
    }

    /// <summary>
    /// What each series remembers (<see cref="SeriesChoice"/> by series id), the <see cref="Max"/> most recent ones (each
    /// entry carries its turn "n"; the oldest go); [load] and [save] carry the JSON (the app's own file:
    /// <see cref="ForApp"/>). One per process, read ahead on a worker (<see cref="Load"/>: the main thread never reads the
    /// file); any thread.
    /// </summary>
    public sealed class SeriesMemory
    {
        public const int Max = 100;
        const string FileName = "navi_player.json";
        const string Key = "series";

        readonly Func<string> load;
        readonly Action<string> save;
        Dictionary<string, object> all;

        public SeriesMemory(Func<string> load, Action<string> save) { this.load = load; this.save = save; }

        readonly object gate = new object();

        /// <summary>Reads the file now if it was not read yet (a worker, ahead of the first playback).</summary>
        public void Load() { lock (gate) All(); }

        Dictionary<string, object> All()
        {
            if (all != null) return all;
            try { all = load() is string s ? Json.Parse(s) as Dictionary<string, object> : null; }
            catch (Exception) { all = null; }
            return all ?? (all = new Dictionary<string, object>());
        }

        public SeriesChoice Get(string seriesId)
        {
            Dictionary<string, object> o;
            lock (gate) { if (seriesId == null || (o = All().Obj(seriesId)) == null) return null; }
            string Or(string v) => v.Length == 0 ? null : v;
            return new SeriesChoice(Or(o.Str("a")), Or(o.Str("s")), o.Bool("f"), o.Bool("off"));
        }

        public void Put(string seriesId, SeriesChoice c)
        {
            if (string.IsNullOrEmpty(seriesId)) return;
            lock (gate) PutLocked(seriesId, c);
        }

        void PutLocked(string seriesId, SeriesChoice c)
        {
            var a = All();
            a.Remove(seriesId);
            var keys = a.Keys.ToList();
            long turn = keys.Count == 0 ? 0 : keys.Max(k => Turn(a, k));
            if (keys.Count >= Max)
                foreach (var k in keys.OrderBy(k => Turn(a, k)).Take(keys.Count - Max + 1)) a.Remove(k);
            a[seriesId] = new Dictionary<string, object>
            {
                ["a"] = c.Audio ?? "", ["s"] = c.Subtitle ?? "", ["f"] = c.Forced, ["off"] = c.SubtitleOff, ["n"] = (double)(turn + 1),
            };
            save(Json.Write(a));
        }

        /// <summary>An entry's turn "n" (0 when it has none).</summary>
        static long Turn(Dictionary<string, object> all, string key) => all.Obj(key).Long("n");

        /// <summary>
        /// The memory in the app's data folder (<c>navi_player.json</c>: <c>{"series": {…}}</c>, Android's
        /// SharedPreferences "navi_player"); written off the main thread, the newest state last.
        /// </summary>
        public static SeriesMemory ForApp(string dataDir)
        {
            var path = Path.Combine(dataDir, FileName);
            var gate = new object();
            string pending = null;
            return new SeriesMemory(
                () =>
                {
                    try { return FileSync.Read(path) is string t && Json.Parse(t) is Dictionary<string, object> o && o.Obj(Key) is Dictionary<string, object> s ? Json.Write(s) : null; }
                    catch (Exception) { return null; }
                },
                json =>
                {
                    lock (gate) pending = json;
                    Bg.Io.StartNew(() =>
                    {
                        lock (gate)
                        {
                            if (pending == null) return;
                            try { FileSync.Write(path, "{\"" + Key + "\":" + pending + "}"); }
                            catch (Exception e) { PluginRegistry.Log("player: " + FileName + ": " + e.Message); }
                            pending = null;
                        }
                    });
                });
        }
    }

    /// <summary>"Qualität": the stream's bit rate limit.</summary>
    public static class Quality
    {
        /// <summary>No limit: the file as it is whenever the TV decodes it.</summary>
        public const int Original = -1;
        /// <summary>Navi's own limit (<see cref="PlaybackDevice.MaxBitrate"/> from <see cref="DeviceCaps"/>): the default.</summary>
        public const int Auto = 0;
        public static readonly IReadOnlyList<int> Steps = new[] { 40_000_000, 20_000_000, 10_000_000, 6_000_000, 4_000_000, 2_000_000 };
        /// <summary>What "no limit" asks the server for (far above any file of a home library).</summary>
        public const int Unlimited = 400_000_000;

        /// <summary>The choices for a file of [fileBitrate] bit/s (0 = unknown): Original, Automatisch, then only the steps below it.</summary>
        public static IReadOnlyList<int> Options(long fileBitrate) =>
            new[] { Original, Auto }.Concat(Steps.Where(s => fileBitrate <= 0 || s < fileBitrate)).ToList();

        /// <summary>The device's limit for the choice [q] when Navi's own is [auto].</summary>
        public static int MaxBitrate(int q, int auto) => q == Original ? Math.Max(auto, Unlimited) : q <= Auto ? auto : q;
    }

    /// <summary>"Geschwindigkeit".</summary>
    public static class Speeds
    {
        public static readonly IReadOnlyList<float> All = new[] { 0.5f, 0.75f, 1f, 1.25f, 1.5f, 2f };

        static volatile bool refused;

        /// <summary>
        /// Whether this TV plays any speed but 1× at all: false once a player refused one for good (Tizen refuses rates
        /// for streams, docs/research/player-tizen.md check 4); the menu then leaves Geschwindigkeit out for the rest of
        /// the process.
        /// </summary>
        public static bool Supported => !refused;

        /// <summary>The platform refused a speed for good (<see cref="NotSupportedException"/> from the engine).</summary>
        public static void Refuse() => refused = true;

        /// <summary>The checks' reset.</summary>
        internal static void Reset() => refused = false;
    }

    /// <summary>
    /// "Bild": how the picture fills the screen. Android's FIT is <see cref="Contain"/> (C# allows no member named like its
    /// type); the API's names are <see cref="Fits.Id"/>.
    /// </summary>
    public enum Fit
    {
        /// <summary>The whole picture, bars where the aspect differs ("fit", Anpassen).</summary>
        Contain,
        /// <summary>The screen filled, the picture cropped ("fill", Füllen).</summary>
        Fill,
        /// <summary>The screen filled, the picture stretched ("stretch", Strecken).</summary>
        Stretch,
    }

    public static class Fits
    {
        public static readonly IReadOnlyList<Fit> All = new[] { Fit.Contain, Fit.Fill, Fit.Stretch };

        /// <summary>The API's and the config's name: "fit", "fill", "stretch".</summary>
        public static string Id(Fit f) => f == Fit.Fill ? "fill" : f == Fit.Stretch ? "stretch" : "fit";

        /// <summary>The choice named [id], or null.</summary>
        public static Fit? Of(string id) => All.Where(f => Id(f) == id).Select(f => (Fit?)f).FirstOrDefault();

        /// <summary>The picture's size for a [vw]×[vh] video on a [sw]×[sh] screen, as width shl 32 or height (no allocation).</summary>
        public static long Size(Fit f, int vw, int vh, int sw, int sh)
        {
            if (f == Fit.Stretch || vw <= 0 || vh <= 0) return Pack(sw, sh);
            float scale = f == Fit.Contain ? Math.Min((float)sw / vw, (float)sh / vh) : Math.Max((float)sw / vw, (float)sh / vh);
            return Pack((int)(vw * scale + 0.5f), (int)(vh * scale + 0.5f));
        }

        public static long Pack(int w, int h) => ((long)w << 32) | (h & 0xFFFFFFFFL);
        public static int Width(long p) => (int)((ulong)p >> 32);
        public static int Height(long p) => (int)p;
    }
}
