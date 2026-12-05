using System.Collections.Generic;
using System.Linq;

namespace Navi.Core
{
    // Ansehen (`watch`): the library and live TV plugins, the overview looks, the player's track
    // and subtitle defaults; and the app rows of Ansehen and Musik (`watch.apps`, `music.apps`).
    public sealed partial class Config
    {
        /// <summary>The player's subtitle defaults (<see cref="SubtitleMode"/> … <see cref="SubtitlePosition"/>), in the order the settings list them.</summary>
        public static readonly string[] SubtitleModes = { "default", "always", "forced", "off" };
        public static readonly string[] SubtitleSizes = { "small", "medium", "large" };
        public static readonly string[] SubtitleBackgrounds = { "none", "shadow", "box" };
        public static readonly string[] SubtitlePositions = { "bottom", "raised" };

        /// <summary>The media library shown on Ansehen (`watch.library`, a plugin id; "" = the first one).</summary>
        public string WatchLibrary => Str("watch", "library");

        /// <summary>The live TV plugin (`watch.liveTv`, a plugin id; "" = the first one).</summary>
        public string WatchLiveTv => Str("watch", "liveTv");

        /// <summary>
        /// How the overview grids show the library [key] ("movies", "series"; `watch.views.&lt;key&gt;`: view, size,
        /// sort, filters), or null while it was never set. A copy: the caller only reads it.
        /// </summary>
        public Dictionary<string, object> LibraryView(string key)
        {
            lock (sync)
                return root.Obj("watch").Obj("views").Obj(key) is Dictionary<string, object> v ? Copy(v) : null;
        }

        /// <summary>Keeps [v] as the library [key]'s look (written shortly after; no listeners: only the page that set it reads it).</summary>
        public void SetLibraryView(string key, Dictionary<string, object> v)
        {
            var json = Json.Write(v ?? new Dictionary<string, object>());
            Mutate(r => Section(Section(r, "watch"), "views")[key] = Json.Parse(json));
            SaveLater();
        }

        /// <summary>
        /// Fokus's look of a series' episodes (`watch.episodes`: look "pictures" | "grid" | "list", text, hideSeen,
        /// newestFirst; Android's FocusEpisodesPage), or null while it was never set. A copy: the caller only reads it.
        /// </summary>
        public Dictionary<string, object> EpisodesView()
        {
            lock (sync)
                return root.Obj("watch").Obj("episodes") is Dictionary<string, object> v ? Copy(v) : null;
        }

        /// <summary>Keeps [v] as the episodes' look (written shortly after; no listeners: only the page that set it reads it).</summary>
        public void SetEpisodesView(Dictionary<string, object> v)
        {
            var json = Json.Write(v ?? new Dictionary<string, object>());
            Mutate(r => Section(r, "watch")["episodes"] = Json.Parse(json));
            SaveLater();
        }

        // The player's defaults: applied when a stream opens, never sent to the server's user settings. Languages are
        // ISO 639-1 codes; "" = the file's default audio / Navi's language.

        public string AudioLanguage { get => Str("watch", "audioLanguage"); set => Put("watch", "audioLanguage", value ?? ""); }

        /// <summary>`watch.subtitleMode`: "default" (the server's choice), "always", "forced" (only forced tracks) or "off".</summary>
        public string SubtitleMode
        {
            get => OneOf(Str("watch", "subtitleMode"), SubtitleModes, "default");
            set => Put("watch", "subtitleMode", OneOf(value, SubtitleModes, "default"));
        }

        public string SubtitleLanguage { get => Str("watch", "subtitleLanguage"); set => Put("watch", "subtitleLanguage", value ?? ""); }

        /// <summary>`watch.rememberPerSeries`: an episode's audio and subtitle choice applies to the series' other episodes (default on).</summary>
        public bool RememberPerSeries { get => Bool("watch", "rememberPerSeries", true); set => Put("watch", "rememberPerSeries", value); }

        /// <summary>`watch.subtitleSize` "small"/"medium"/"large", `…Background` "none"/"shadow"/"box", `…Position` "bottom"/"raised".</summary>
        public string SubtitleSize
        {
            get => OneOf(Str("watch", "subtitleSize"), SubtitleSizes, "medium");
            set => Put("watch", "subtitleSize", OneOf(value, SubtitleSizes, "medium"));
        }

        public string SubtitleBackground
        {
            get => OneOf(Str("watch", "subtitleBackground"), SubtitleBackgrounds, "none");
            set => Put("watch", "subtitleBackground", OneOf(value, SubtitleBackgrounds, "none"));
        }

        public string SubtitlePosition
        {
            get => OneOf(Str("watch", "subtitlePosition"), SubtitlePositions, "bottom");
            set => Put("watch", "subtitlePosition", OneOf(value, SubtitlePositions, "bottom"));
        }

        /// <summary>
        /// The app row of [page] ("watch" or "music": `&lt;page&gt;.apps`), in order. On the TV [AppRef.Pkg] is the
        /// application id; a fresh file names none (Tizen finds its favourite apps by name, their ids differ between TV
        /// generations).
        /// </summary>
        public List<AppRef> Apps(string page)
        {
            lock (sync)
                return root.Obj(page) is Dictionary<string, object> o && o.TryGetValue("apps", out var a) && a is List<object> l
                    ? l.Select(x => AppRef.From(x as Dictionary<string, object>)).Where(x => x != null).ToList()
                    : new List<AppRef>();
        }

        public void SetApps(string page, List<AppRef> refs)
        {
            var json = Json.Write(refs.Select(x => (object)x.ToJson()).ToList());
            Change(r => Section(r, page)["apps"] = Json.Parse(json));
        }

        // ---- Ansehen phase 2 (owner 2026-11-29) ----

        /// <summary>Für dich's rows (A7): the one to continue, „Neu hinzugefügt“, „Weil du … geschaut hast“, „Nochmals ansehen“.</summary>
        public static readonly string[] ForYouRowIds = { "continue", "new", "because", "again" };
        /// <summary>The parts the player can skip (G1) and what it does there.</summary>
        public static readonly string[] SkipTypes = { "intro", "recap", "outro", "preview" };
        public static readonly string[] SkipModes = { "ask", "auto", "never" };

        /// <summary>
        /// Für dich's rows of [kind] ("movies" or "series") for the library account [account] (owner 2026-11-29, A7: per
        /// account until there are profiles): their ids in order, each on or off (`watch.forYou.&lt;account&gt;.&lt;kind&gt;` =
        /// [{row, on}]). Unknown ids are left out, missing ones added (on) at the end; default <see cref="ForYouRowIds"/>, all on.
        /// </summary>
        public List<KeyValuePair<string, bool>> ForYouRows(string account, string kind)
        {
            var outp = new List<KeyValuePair<string, bool>>();
            lock (sync)
            {
                if (root.Obj("watch").Obj("forYou").Obj(account) is Dictionary<string, object> acc && acc.TryGetValue(kind, out var a) && a is List<object> l)
                    foreach (var x in l)
                    {
                        if (!(x is Dictionary<string, object> o)) continue;
                        var id = AsString(o.TryGetValue("row", out var r) ? r : null, "");
                        if (ForYouRowIds.Contains(id) && outp.All(p => p.Key != id))
                            outp.Add(new KeyValuePair<string, bool>(id, AsBool(o.TryGetValue("on", out var on) ? on : null, true)));
                    }
            }
            foreach (var id in ForYouRowIds) if (outp.All(p => p.Key != id)) outp.Add(new KeyValuePair<string, bool>(id, true));
            return outp;
        }

        /// <summary>Keeps Für dich's rows of [kind] for [account] (null: back to the standard); the pages follow at their next show.</summary>
        public void SetForYouRows(string account, string kind, IReadOnlyList<KeyValuePair<string, bool>> rows)
        {
            var json = rows == null ? null : Json.Write(rows.Select(p => (object)new Dictionary<string, object> { ["row"] = p.Key, ["on"] = p.Value }).ToList());
            Change(r =>
            {
                var acc = Section(Section(Section(r, "watch"), "forYou"), account);
                if (json == null) acc.Remove(kind);
                else acc[kind] = Json.Parse(json);
            });
        }

        /// <summary>What the player does at a skippable part (<see cref="SkipTypes"/>): `watch.skip.&lt;type&gt;` = ask (default) | auto | never.</summary>
        public string SkipMode(string type)
        {
            lock (sync)
                return OneOf(root.Obj("watch").Obj("skip") is Dictionary<string, object> o && o.TryGetValue(type, out var v) ? v as string : null, SkipModes, "ask");
        }

        public void SetSkipMode(string type, string mode)
        {
            var m = OneOf(mode, SkipModes, "ask");
            Change(r => Section(Section(r, "watch"), "skip")[type] = m);
        }

        /// <summary>The skippable parts the player has met (`watch.skipSeen`): the settings offer rows only for these.</summary>
        public ISet<string> SkipSeen => new HashSet<string>(StringList("watch", "skipSeen").Where(t => SkipTypes.Contains(t)));

        /// <summary>The player met [types] (kept once each; written shortly after).</summary>
        public void SawSkips(IEnumerable<string> types)
        {
            var seen = SkipSeen;
            var add = types.Where(t => SkipTypes.Contains(t) && !seen.Contains(t)).ToList();
            if (add.Count == 0) return;
            var all = seen.Concat(add).Distinct().OrderBy(t => System.Array.IndexOf(SkipTypes, t)).Select(t => (object)t).ToList();
            Mutate(r => Section(r, "watch")["skipSeen"] = new List<object>(all));
            SaveLater();
        }

        /// <summary>„Schaust du noch?“ after this many episodes in a row without a key (`watch.stillWatching`, 0 = off, default 3).</summary>
        public int StillWatching
        {
            get { int v = Int("watch", "stillWatching", 3); return v == 0 || v >= 2 && v <= 5 ? v : 3; }
            set => Put("watch", "stillWatching", value == 0 || value >= 2 && value <= 5 ? value : 3);
        }

        static string OneOf(string v, string[] allowed, string def) => v != null && allowed.Contains(v) ? v : def;
    }
}
