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

        static string OneOf(string v, string[] allowed, string def) => v != null && allowed.Contains(v) ? v : def;
    }
}
