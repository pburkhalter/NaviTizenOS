using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Navi.Core.Content
{
    /// <summary>How a console stands: the TV can switch to it (Ready), it is online (Online), off, or its input is not known.</summary>
    public enum ConsoleState { Ready, Online, Off, Unknown }

    /// <summary>
    /// A console as the pages show it: config sources[] (name, input, colour, caption), the state from the source plugin
    /// and the game account (<see cref="IGameService"/>: online, what was played). [Input] "HDMI 3" or "" (not detected);
    /// [Color] its configured colour (the pages draw their own); [Hint] what to do when its input is not known; [Online]
    /// the account is online (also without a game); [Account] the name of its game account while that is not set up yet;
    /// [Error] why its account's games could not be read; [Wake] the Home device that wakes it before the TV switches
    /// (config sources[].wake), "" = none.
    ///
    /// The name is Android's; a file that also imports System names it with an alias
    /// (<c>using Console = Navi.Core.Content.Console;</c>).
    /// </summary>
    public sealed class Console
    {
        static readonly IReadOnlyList<PlayedTitle> NoTitles = new PlayedTitle[0];

        public string Id { get; }
        public string Name { get; }
        public string Short { get; }
        public string Input { get; }
        public int Color { get; }
        public ConsoleState State { get; }
        public PlayedTitle Playing { get; }
        public IReadOnlyList<PlayedTitle> Recent { get; }
        public string Hint { get; }
        public string SourceRef { get; }
        public string Caption { get; }
        public bool Online { get; }
        public string Account { get; }
        public string Error { get; }
        public string Wake { get; }

        /// <param name="caption">null = [shortName] (Android's default).</param>
        /// <param name="online">null = [playing] is set (Android's default).</param>
        public Console(string id, string name, string shortName, string input, int color, ConsoleState state, PlayedTitle playing = null,
            IReadOnlyList<PlayedTitle> recent = null, string hint = "", string sourceRef = "", string caption = null, bool? online = null,
            string account = null, string error = null, string wake = "")
        {
            Id = id ?? ""; Name = name ?? ""; Short = shortName ?? ""; Input = input ?? ""; Color = color; State = state; Playing = playing;
            Recent = recent ?? NoTitles; Hint = hint ?? ""; SourceRef = sourceRef ?? ""; Caption = caption ?? Short;
            Online = online ?? playing != null; Account = account; Error = error; Wake = wake ?? "";
        }
    }

    /// <summary>
    /// What one game account played, for the API (<see cref="GamesRepo.PlayedBlocking"/>): [Ready] false = not set up
    /// (nothing else known); [Playing] what runs now; [Recent] newest first, without what runs now; [Error] why its games
    /// could not be read.
    /// </summary>
    public sealed class AccountGames
    {
        public string Name { get; }
        public bool Ready { get; }
        public PlayedTitle Playing { get; }
        public IReadOnlyList<PlayedTitle> Recent { get; }
        public string Error { get; }
        public AccountGames(string name, bool ready, PlayedTitle playing, IReadOnlyList<PlayedTitle> recent, string error)
        { Name = name ?? ""; Ready = ready; Playing = playing; Recent = recent ?? new PlayedTitle[0]; Error = error; }
    }

    /// <summary>
    /// The made-up consoles of the demo (Android's DemoGames.consoles): the demo provider (<see cref="PluginRegistry.Demo"/>,
    /// P06) implements it next to <see cref="IDemoProvider"/>.
    /// </summary>
    public interface IDemoGames
    {
        IReadOnlyList<Console> Consoles { get; }
    }

    /// <summary>
    /// The consoles for the pages and Start's Spielen card (Android's content/GamesRepo.kt; docs/design.md → layers):
    /// UI-free, built from config sources[] (enabled consoles), the source plugins (can the TV switch to it?) and the game
    /// accounts (online, recently played; asked on a worker thread, at most every 5 minutes for every page, card and API
    /// call together: Sony asks to keep requests low). With ui.demo and neither a source nor a game plugin ready
    /// (<see cref="PluginRegistry.DemoConsoles"/>), the demo's consoles stand in (<see cref="IDemoGames"/>). "Zuletzt
    /// gespielt" is information only; starting a console puts it on the TV.
    ///
    /// Tizen: the live sources (category live, Ansehen's Live-TV: the TV box on an input) are entries of the same kind
    /// without games (<see cref="LiveSources"/>), started the same way (<see cref="Start"/>).
    /// </summary>
    public static class GamesRepo
    {
        const string Tag = "NaviGames";
        const long TtlMs = 5 * 60_000L;
        /// <summary>Titles asked per account (the API's list); the pages show the newest <see cref="PageRecent"/>.</summary>
        const int RecentCount = 14;
        const int PageRecent = 10;

        /// <summary>"HDMI3", "hdmi 3" in a source id (made once: <see cref="Build"/> runs per console on the main thread).</summary>
        static readonly Regex Hdmi = new Regex("(?i)hdmi\\s*(\\d+)");

        static readonly IReadOnlyList<PlayedTitle> NoTitles = new PlayedTitle[0];
        static readonly IReadOnlyList<Console> NoConsoles = new Console[0];

        /// <summary>What a game account says (by account id).</summary>
        sealed class Played
        {
            public readonly bool Online;
            public readonly PlayedTitle Playing;
            public readonly IReadOnlyList<PlayedTitle> Recent;
            public readonly string Error;
            public Played(bool online, PlayedTitle playing, IReadOnlyList<PlayedTitle> recent, string error)
            { Online = online; Playing = playing; Recent = recent; Error = error; }
        }

        static readonly AsyncCache cache = new AsyncCache(Tag, TtlMs, 4);

        /// <summary>
        /// The consoles: at once from the config (and the last game data), then again when fresh game data arrived (at most
        /// every <see cref="TtlMs"/>).
        /// </summary>
        public static void Consoles(Action<IReadOnlyList<Console>> cb)
        {
            if (PluginRegistry.DemoConsoles()) { cb(DemoConsoles()); return; }
            cb(Build());
            AskPlayed(cb);
        }

        static void AskPlayed(Action<IReadOnlyList<Console>> cb)
        {
            var gs = ReadyGames();
            var ids = ConsoleIds();
            var key = Key;
            if (gs.Count == 0 || cache.Fresh(key)) return;
            cache.Get<Dictionary<string, Played>>(key, _ => cb(Build()), () => Ask(gs, ids));
        }

        /// <summary>The game accounts in use (<see cref="PluginRegistry.Games"/>); a check replaces it with fakes.</summary>
        public static Func<IReadOnlyList<IGameService>> Accounts { get; set; } = PluginRegistry.Games;

        static IReadOnlyList<IGameService> ReadyGames() => Accounts().Where(g => g.Status().Ready).ToList();

        /// <summary>The games' cache key: one answer for every account (Android's KEY).</summary>
        const string Key = "games";

        /// <summary>Whether account [g] reads console [consoleId]'s games.</summary>
        static bool Reads(IGameService g, string consoleId) => g.SourceIds.Contains(consoleId);

        /// <summary>What the ready accounts [gs] say (by account id). Network.</summary>
        static async Task<Dictionary<string, Played>> Ask(IReadOnlyList<IGameService> gs, IReadOnlyList<string> ids)
        {
            // Tizen: every account at once (Android asks one after the other), so an unreachable service costs one wait.
            var answers = await Task.WhenAll(gs.Select(AskOne)).ConfigureAwait(false);
            var output = new Dictionary<string, Played>();
            for (int i = 0; i < gs.Count; i++) output[gs[i].Id] = answers[i];
            return output;
        }

        /// <summary>One account's presence and recent titles, side by side (they share its token renewal); a failure is worded.</summary>
        static async Task<Played> AskOne(IGameService g)
        {
            async Task<GamePresence> Presence()
            {
                try { return await g.Presence().ConfigureAwait(false); }
                catch (Exception e) { PluginRegistry.Log(Tag + ": " + g.Id + " presence: " + e.Message); return null; }
            }
            async Task<(IReadOnlyList<PlayedTitle>, string)> Recent()
            {
                try { return (await g.Recent(RecentCount).ConfigureAwait(false), null); }
                catch (Exception e)
                {
                    PluginRegistry.Log(Tag + ": " + g.Id + " recent: " + e.Message);
                    return (NoTitles, g.Name + ": " + Net.Errors.Text(e));
                }
            }
            var presenceT = Presence();
            var recentT = Recent();
            var p = await presenceT.ConfigureAwait(false);
            var (recent, error) = await recentT.ConfigureAwait(false);
            return new Played(p?.Online == true, p?.Playing, recent.Where(t => t.Name != p?.Playing?.Name).ToList(), error);
        }

        /// <summary>
        /// What the game accounts of console [source] (every account when null) played, for the API (awaited off the main
        /// thread), through the same cache as the pages (a fresh answer is not asked again). Real accounts only, never the
        /// demo.
        /// </summary>
        public static async Task<IReadOnlyList<AccountGames>> PlayedBlocking(string source)
        {
            var accounts = Accounts().Where(g => source == null || Reads(g, source)).ToList();
            Dictionary<string, Played> played = null;
            if (accounts.Any(g => g.Status().Ready))
            {
                var done = new TaskCompletionSource<Dictionary<string, Played>>(TaskCreationOptions.RunContinuationsAsynchronously);
                Bg.Post(() =>
                {
                    var gs = ReadyGames();
                    var ids = ConsoleIds();
                    if (source != null && !ids.Contains(source)) ids = ids.Concat(new[] { source }).ToList();
                    cache.Get<Dictionary<string, Played>>(Key, v => done.TrySetResult(v), () => Ask(gs, ids));
                });
                if (await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(BlockingWaitS))).ConfigureAwait(false) == done.Task) played = done.Task.Result;
                else PluginRegistry.Log(Tag + ": game accounts did not answer in " + BlockingWaitS + " s");
            }
            played = played ?? new Dictionary<string, Played>();
            return accounts.Select(g =>
            {
                var p = played.TryGetValue(g.Id, out var x) ? x : null;
                return new AccountGames(g.Name, g.Status().Ready, p?.Playing, p?.Recent ?? NoTitles, p?.Error);
            }).ToList();
        }

        const int BlockingWaitS = 30;

        /// <summary>The consoles' entries: this TV's config sources[] of category console.</summary>
        static IReadOnlyList<ExternalSource> ConsoleSources() => PluginRegistry.Config?.Consoles() ?? (IReadOnlyList<ExternalSource>)new ExternalSource[0];

        static IReadOnlyList<string> ConsoleIds() => ConsoleSources().Select(c => c.Id).ToList();

        static IReadOnlyList<Console> DemoConsoles() => (PluginRegistry.Demo as IDemoGames)?.Consoles ?? NoConsoles;

        static IReadOnlyList<Console> Build()
        {
            var sources = ConsoleSources();
            var games = Accounts();
            var played = cache.Last<Dictionary<string, Played>>(Key);
            return sources.Select(c =>
            {
                var src = PluginRegistry.Source(c.Source);
                var accounts = games.Where(g => Reads(g, c.Id)).ToList();
                Played pl = null;
                if (played != null)
                    foreach (var a in accounts)
                        if (played.TryGetValue(a.Id, out var p)) { pl = p; break; }
                var presence = accounts.FirstOrDefault(a => a.Status().Ready);
                bool routable = src?.plugin.Status().Ready == true;
                var state = pl?.Playing != null ? ConsoleState.Online
                    : routable ? ConsoleState.Ready
                    : presence != null && pl != null ? ConsoleState.Off
                    : ConsoleState.Unknown;
                return new Console(c.Id, c.Name, c.Short, InputOf(c), c.Color, state, pl?.Playing, (pl?.Recent ?? NoTitles).Take(PageRecent).ToList(), c.Hint,
                    c.Source, caption: c.Caption, online: pl?.Online == true || pl?.Playing != null,
                    account: presence == null ? accounts.FirstOrDefault()?.Name : null, error: pl?.Error, wake: c.Wake);
            }).ToList();
        }

        /// <summary>"HDMI 3" from a source's ref ("samsungtv:HDMI3") or its configured number, "" while unknown.</summary>
        static string InputOf(ExternalSource c)
        {
            int colon = c.Source.IndexOf(':');
            var m = Hdmi.Match(colon >= 0 ? c.Source.Substring(colon + 1) : "");
            return m.Success ? "HDMI " + m.Groups[1].Value : c.Hdmi > 0 ? "HDMI " + c.Hdmi : "";
        }

        /// <summary>
        /// Tizen's live TV (owner 2026-11-27): the enabled sources of category live (the TV box on an input; Samsung's
        /// Anynet+/HDMI-CEC wakes it when the TV switches) as entries like the consoles' (Ready when its source plugin can
        /// switch the TV, else Unknown with its hint), no games. With ui.demo and the demo's consoles standing in, the demo's
        /// TV box. No network; main thread or any.
        /// </summary>
        public static IReadOnlyList<Console> LiveSources()
        {
            if (PluginRegistry.DemoConsoles()) return DemoLive;
            var cfg = PluginRegistry.Config;
            if (cfg == null) return NoConsoles;
            return cfg.LiveSources().Select(c =>
            {
                bool routable = PluginRegistry.Source(c.Source)?.plugin.Status().Ready == true;
                return new Console(c.Id, c.Name, c.Short, InputOf(c), c.Color, routable ? ConsoleState.Ready : ConsoleState.Unknown,
                    hint: c.Hint, sourceRef: c.Source, caption: c.Caption, wake: c.Wake);
            }).ToList();
        }

        /// <summary>The demo's TV box on its stand-in TV's HDMI 4 (Tizen's own: Android's demo has its live TV plugin).</summary>
        static readonly IReadOnlyList<Console> DemoLive = new[]
        {
            new Console("live", "TV-Box", "TV-Box", "HDMI 4", unchecked((int)0xFF2E4A78), ConsoleState.Ready, sourceRef: DemoSources.Instance.Id + ":HDMI4"),
        };

        /// <summary>
        /// The app's resource folder (the UI app sets it at start; Android: the APK's assets), where the console pictures
        /// are shipped (sources/&lt;id&gt;_card.jpg, sources/&lt;id&gt;_shot.png); null = none (the service, the checks).
        /// </summary>
        public static string AssetDir { get; set; }

        /// <summary>Android's Images.ASSET: a picture shipped with the app (<see cref="AssetDir"/>), "asset:&lt;path&gt;".</summary>
        public const string Asset = "asset:";

        /// <summary>
        /// The card picture shipped for console [id] (sources/&lt;id&gt;_card.jpg, 640 × 344, made by Android's
        /// tools/consolecards), or null: for cards, tiles and colour fields. Cheap after the first call.
        /// </summary>
        public static string ArtUrl(string id) => Cards().Contains(id + "_card.jpg") ? Asset + "sources/" + id + "_card.jpg" : null;

        /// <summary>
        /// The same picture whole at 1920 × 1080 (sources/&lt;id&gt;_wall.jpg, Android 6dd827b) for a console that fills the
        /// screen (the full-screen Start's Spielen slide; owner 2026-12-05: the card stretched over the screen was
        /// pixelated); without one the card (<see cref="ArtUrl"/>). Loaded at the display size like every picture.
        /// </summary>
        public static string WallUrl(string id) => Cards().Contains(id + "_wall.jpg") ? Asset + "sources/" + id + "_wall.jpg" : ArtUrl(id);

        /// <summary>The product picture staged for Spielen page (sources/&lt;id&gt;_shot.png, Android's tools/consoleshot), or null.</summary>
        public static string ShotUrl(string id) => Cards().Contains(id + "_shot.png") ? Asset + "sources/" + id + "_shot.png" : null;

        /// <summary>
        /// The game account that reads console [c]'s games, as a status for the page (ready, and where it is set up), or
        /// null when no plugin reads this console's games (or the demo stands in). Cheap: no network.
        /// </summary>
        public static AreaStatus Account(Console c) =>
            PluginRegistry.DemoConsoles() ? null : Accounts().FirstOrDefault(g => Reads(g, c.Id)) is IGameService a ? AreaStatus.Of(a) : null;

        static volatile HashSet<string> cardFiles;

        static HashSet<string> Cards()
        {
            var known = cardFiles;
            if (known != null) return known;
            var dir = AssetDir == null ? null : Path.Combine(AssetDir, "sources");
            var files = new HashSet<string>();
            try { if (dir != null && Directory.Exists(dir)) foreach (var f in Directory.GetFiles(dir)) files.Add(Path.GetFileName(f)); }
            catch (Exception e) { PluginRegistry.Log(Tag + ": " + e.Message); }
            // Before the app named its folder: not remembered, asked again.
            if (AssetDir != null) cardFiles = files;
            return files;
        }

        /// <summary>
        /// Wakes [c] through its wake device, if it has one, then puts it on the TV (a console or a live source). The work
        /// starts on <see cref="Bg.Flows"/>, since a TV may take seconds. [cb] runs on the main
        /// thread: null = the TV switched, else what went wrong ("" = nothing to say; <see cref="Console.Hint"/> while its
        /// input is unknown, after the wake).
        /// </summary>
        public static void Start(Console c, Action<string> cb)
        {
            var src = PluginRegistry.Source(c.SourceRef);
            if (src == null && c.Wake.Length == 0) { cb(c.Hint); return; }
            Bg.Flows.StartNew(async () =>
            {
                // The wake comes first: a console needs seconds for a picture, and the TV can switch meanwhile.
                if (c.Wake.Length > 0) await HomeRepo.WakeBlocking(c.Wake).ConfigureAwait(false);
                string err = null;
                if (src == null) err = c.Hint;
                else
                {
                    try { await src.Value.plugin.Activate(src.Value.id).ConfigureAwait(false); }
                    catch (Exception e) { PluginRegistry.Log(Tag + ": start " + c.Id + ": " + e.Message); err = Net.Errors.Text(e); }
                }
                Bg.Post(() => cb(err));
            });
        }

        /// <summary>The consoles as they stand now: the config and the last game data (no network).</summary>
        public static IReadOnlyList<Console> Current() => PluginRegistry.DemoConsoles() ? DemoConsoles() : Build();

        /// <summary>The console or live source [id] as it stands now (no network), or null (Android's console()).</summary>
        public static Console ConsoleOf(string id) => Current().FirstOrDefault(c => c.Id == id) ?? LiveSources().FirstOrDefault(c => c.Id == id);

        /// <summary>
        /// Whether [c] delivers a picture now (<see cref="ISourceControl.Signal"/>, on a worker thread); [cb] on the main
        /// thread: true, false, or null when its source plugin cannot tell.
        /// </summary>
        public static void Signal(Console c, Action<bool?> cb)
        {
            var src = PluginRegistry.Source(c.SourceRef);
            if (src == null) { cb(null); return; }
            Bg.Flows.StartNew(async () =>
            {
                bool? s;
                try { s = await src.Value.plugin.Signal(src.Value.id).ConfigureAwait(false); }
                catch (Exception e) { PluginRegistry.Log(Tag + ": signal " + c.Id + ": " + e.Message); s = null; }
                Bg.Post(() => cb(s));
            });
        }
    }
}
