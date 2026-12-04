using System;
using System.Collections.Generic;
using System.Linq;
using static Navi.Core.Strings;

namespace Navi.Core.Navigation
{
    /// <summary>
    /// One place in Navi the user can go to (Android's nav/Nav.kt, docs/navigation.md): a page, or a section of a page
    /// (Ansehen's sections). The same list feeds Start's entries, Ansehen's sections and the API's navigate, so a
    /// destination added or hidden here is added or hidden everywhere.
    /// </summary>
    public sealed class Destination
    {
        public string Key { get; }
        /// <summary>The page that shows it (the page's key).</summary>
        public string Screen { get; }
        /// <summary>The section of that page (one of Ansehen's tabs); null = the page itself.</summary>
        public string Section { get; }
        /// <summary>Texts are functions: they are read where they are shown (built once per process, like every UI text).</summary>
        public Func<string> Title { get; }
        public Func<string> Subtitle { get; }
        /// <summary>The destination it belongs to (Ansehen for its sections).</summary>
        public string Parent { get; }
        /// <summary>Whether it exists right now (plugins: live TV only with a usable live TV plugin, …).</summary>
        public Func<bool> Available { get; }
        /// <summary>Why it does not exist when <see cref="Available"/> says no (a short line for Einstellungen → Bereiche); "" = nothing to say.</summary>
        public Func<string> Missing { get; }
        /// <summary>One short line for Start's cards ("Filme, Serien und Live-TV"); pages on Start only.</summary>
        public Func<string> StartSubtitle { get; }

        public Destination(string key, string screen, string section, Func<string> title, Func<string> subtitle,
            string parent = null, Func<bool> available = null, Func<string> startSubtitle = null, Func<string> missing = null)
        {
            Key = key; Screen = screen; Section = section; Title = title; Subtitle = subtitle; Parent = parent;
            Available = available ?? (() => true); StartSubtitle = startSubtitle ?? subtitle; Missing = missing ?? (() => "");
        }
    }

    /// <summary>
    /// One entry of Start (docs/navigation.md → Start styles): a top-level destination with the texts both looks draw
    /// from. The looks only differ in how they show it.
    /// </summary>
    public sealed class StartEntry
    {
        public string Key { get; }
        public string Title { get; }
        public string Subtitle { get; }

        public StartEntry(string key, string title, string subtitle) { Key = key; Title = title; Subtitle = subtitle; }
    }

    /// <summary>The navigation model (Android's Nav): every destination, what is available, and the lists built from it.</summary>
    public static class Nav
    {
        public const string Start = "start";
        public const string Watch = "watch";
        /// <summary>The section Ansehen opens with.</summary>
        public const string WatchDefault = "for_you";

        /// <summary>The pages that are always there (`ui.navHide` cannot hide them, Einstellungen → Bereiche does not list them).</summary>
        public static readonly IReadOnlyCollection<string> Fixed = new[] { Start, "settings" };

        static readonly Func<bool> hasLibrary = () => PluginRegistry.Media() != null;
        static readonly Func<string> noLibrary = () => T("settings.areas.no_library");

        /// <summary>
        /// Ansehen's sections its page shows, in its order: no Für dich of its own (it is the first tab of Filme and
        /// Serien), so "for_you" stands for its page.
        /// </summary>
        public static readonly IReadOnlyList<string> WatchSections = new[] { "movies", "series", "requests", "live" };

        /// <summary>The Apps page (owner 2026-12-04, Android 1f2ae65: out of Ansehen, a page of its own between Spielen and Zuhause).</summary>
        public const string Apps = "apps";

        static readonly Lazy<IReadOnlyList<Destination>> all = new Lazy<IReadOnlyList<Destination>>(() => new[]
        {
            new Destination(Start, "start", null, () => T("nav.start"), () => T("nav.start.subtitle")),
            new Destination(Watch, "watch", null, () => T("nav.watch"), () => T("watch.subtitle"),
                startSubtitle: () => T("nav.watch.start")),
            new Destination("for_you", "watch", "for_you", () => T("watch.tab.for_you"), () => T("nav.for_you.subtitle"),
                parent: Watch),
            // Android's subtitle with the guide (a live TV plugin: Swisscom TV's app); Tizen's when its live TV is a source only.
            new Destination("live", "watch", "live", () => T("watch.tab.live"),
                () => PluginRegistry.LiveTvReady() != null ? T("nav.live.subtitle") : T("nav.live.subtitle_tv"),
                // Tizen: a live TV plugin, or a source of category live (the TV box on an input, owner 2026-11-27).
                parent: Watch, available: () => Content.GamesRepo.LiveSources().Count > 0 || PluginRegistry.LiveTvReady() != null,
                missing: () => T("settings.areas.no_live")),
            new Destination("movies", "watch", "movies", () => T("watch.tab.movies"), () => T("nav.movies.subtitle"),
                parent: Watch, available: hasLibrary, missing: noLibrary),
            new Destination("series", "watch", "series", () => T("watch.tab.series"), () => T("nav.series.subtitle"),
                parent: Watch, available: hasLibrary, missing: noLibrary),
            // H2 (owner 2026-11-29): only while the request service (Seerr) is set up and ready.
            new Destination("requests", "watch", "requests", () => T("watch.tab.requests"), () => T("nav.requests.subtitle"),
                parent: Watch, available: Content.RequestsRepo.Ready, missing: () => T("settings.areas.no_requests")),
            new Destination("music", "music", null, () => T("nav.music"), () => T("music.subtitle"),
                startSubtitle: () => T("nav.music.start")),
            new Destination("play", "play", null, () => T("nav.play"), () => T("play.subtitle"),
                startSubtitle: () => T("nav.play.start")),
            // Apps between Spielen and Zuhause (owner 2026-12-04).
            new Destination(Apps, Apps, null, () => T("nav.apps"), () => T("apps.subtitle"),
                startSubtitle: () => T("nav.apps.start")),
            new Destination("home", "home", null, () => T("nav.home"), () => T("home.subtitle"),
                startSubtitle: () => T("nav.home.start")),
            new Destination("settings", "settings", null, () => T("settings.title"), () => T("settings.subtitle"),
                startSubtitle: () => T("nav.settings.start")),
        });

        /// <summary>Every destination, sections after their page.</summary>
        public static IReadOnlyList<Destination> All => all.Value;

        /// <summary>All keys, for the API (navigate) and the MCP tool's options.</summary>
        public static List<string> Keys => All.Select(d => d.Key).ToList();

        public static Destination Get(string key) => All.FirstOrDefault(d => d.Key == key);

        /// <summary>
        /// Usable now (Android's docs/navigation.md → Areas): its plugin is there and the config hides neither it nor the
        /// page it belongs to (`ui.navHide`; Start and Einstellungen cannot be hidden). A page with sections exists while
        /// one of the sections it shows does: Ansehen with all of them switched off is gone. A section it does not show
        /// (Für dich) stands for its page.
        /// </summary>
        public static bool Available(Destination d, Config cfg) => Available(d, cfg.NavHidden);

        /// <summary><see cref="Available(Destination, Config)"/> with the hidden keys [hidden] (config `ui.navHide`).</summary>
        public static bool Available(Destination d, ICollection<string> hidden)
        {
            if (Fixed.Contains(d.Key)) return true;
            if (!d.Available() || hidden.Contains(d.Key)) return false;
            var page = d.Parent != null ? Get(d.Parent) : null;
            if (page != null) return !hidden.Contains(page.Key) && (Shows(d) || Available(page, hidden));
            var sections = All.Where(s => s.Parent == d.Key).ToList();
            return sections.Count == 0 || sections.Any(s => Shows(s) && Available(s, hidden));
        }

        static bool Shows(Destination d) => d.Parent != Watch || WatchSections.Contains(d.Key);

        /// <summary>
        /// What Einstellungen → Allgemein → Bereiche switches, in this order: Ansehen's sections it shows, then the
        /// pages. Not Start and Einstellungen, nor a page with sections (Ansehen goes when all of its sections are off).
        /// </summary>
        public static List<Destination> Switchable() =>
            All.Where(d => !Fixed.Contains(d.Key) && !All.Any(s => s.Parent == d.Key) && Shows(d)).ToList();

        /// <summary>Whether [key] is switched on: neither it nor its page is in [hidden] (whether it exists is <see cref="Available(Destination, Config)"/>'s).</summary>
        public static bool Shown(string key, ICollection<string> hidden)
        {
            var parent = Get(key)?.Parent;
            return !hidden.Contains(key) && (parent == null || !hidden.Contains(parent));
        }

        /// <summary>
        /// `ui.navHide` after switching [key] on or off. On also brings back the page it belongs to (an API client may have
        /// hidden all of Ansehen); Start and Einstellungen stay as they are.
        /// </summary>
        public static List<string> WithHidden(IReadOnlyList<string> hidden, string key, bool on)
        {
            var list = hidden.ToList();
            if (Fixed.Contains(key)) return list;
            var parent = Get(key)?.Parent;
            if (on) return list.Where(k => k != key && k != parent).ToList();
            if (!list.Contains(key)) list.Add(key);
            return list;
        }

        /// <summary>The sections of [parent] that exist now.</summary>
        public static List<Destination> Sections(string parent, Config cfg) => All.Where(d => d.Parent == parent && Available(d, cfg)).ToList();

        /// <summary>
        /// Ansehen's sections Start may show as cards of their own (owner 2026-11-29: Filme and Serien beside the Ansehen
        /// card, chosen by the person; off by default; Android's Nav.START_SECTIONS, f542272).
        /// </summary>
        public static readonly IReadOnlyCollection<string> StartSections = new[] { "movies", "series" };

        /// <summary>
        /// What config `start` may list: the top-level pages but Start, and <see cref="StartSections"/> (a `PATCH` with
        /// anything else is refused).
        /// </summary>
        public static List<string> StartKeys => All.Where(d => d.Parent == null && d.Key != Start || StartSections.Contains(d.Key)).Select(d => d.Key).ToList();

        /// <summary>Start's entries (art cards or live cards, config `ui.startStyle`): config `start`, top-level pages and <see cref="StartSections"/> only.</summary>
        public static List<StartEntry> StartEntries(Config cfg)
        {
            var keys = StartKeys;
            return cfg.StartPages.Select(Get).Where(d => d != null && keys.Contains(d.Key) && Available(d, cfg))
                .Select(d => new StartEntry(d.Key, d.Title(), d.StartSubtitle())).ToList();
        }
    }
}
