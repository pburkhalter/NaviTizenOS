using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Net;
using Navi.Core.Plugins.Jellyfin;
using static Check;
using static JfTest;

/// <summary>
/// Android's LiveServerTest (tools/jellyfin_check.sh), read-only: the plugin's real calls against a real server with
/// `JELLYFIN_TOKEN_FILE=~/.config/navi/jellyfin_token dotnet run -c Release -- live jellyfin` (the file Android's
/// `tools/jellyfin_check.sh login` writes; named because scripts/env.sh gives dotnet another HOME). The token stays in
/// memory (a host without files) and is never printed. JELLYFIN_URL (the server, e.g. http://192.168.1.20:8096; skipped without),
/// JELLYFIN_DEVICE_ID (default navicheck, the Mac's own Jellyfin device, as Android's tool).
///
/// Reads only: browsing and PlaybackInfo (no stream, no subtitle, no report, no favourite). Prints counts and codec facts,
/// never a title, an id or a URL: what the library is made of and what the server decides per kind of file for the Q60R's
/// profile (docs/research/player-tizen.md §3).
/// </summary>
static class JellyfinLiveChecks
{
    static async Task RunAsync()
    {
        if (!Args.Contains("live") || !Args.Contains("jellyfin")) return;
        var tokenFile = Environment.GetEnvironmentVariable("JELLYFIN_TOKEN_FILE") is string f && f.Length > 0 ? f
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config/navi/jellyfin_token");
        if (!File.Exists(tokenFile))
        {
            Console.WriteLine("live jellyfin: no token file " + tokenFile + " (JELLYFIN_TOKEN_FILE; Android's tools/jellyfin_check.sh login writes it); skipped");
            return;
        }
        var url = (Environment.GetEnvironmentVariable("JELLYFIN_URL") ?? "").TrimEnd('/');
        if (url.Length == 0)
        {
            Console.WriteLine("live jellyfin: no server address (JELLYFIN_URL); skipped");
            return;
        }
        var device = Environment.GetEnvironmentVariable("JELLYFIN_DEVICE_ID") is string d && d.Length > 0 ? d : "navicheck";
        var token = File.ReadAllText(tokenFile).Trim();
        try { await Live(url, token, device); }
        catch (Exception e) { Fail("live jellyfin: " + Scrub(e.GetBaseException().Message, token)); }
    }

    static string Scrub(string s, string token) => token.Length > 0 ? (s ?? "").Replace(token, "***") : s;

    static async Task<T> Timed<T>(string what, Func<Task<T>> block, Func<T, string> describe)
    {
        var sw = Stopwatch.StartNew();
        var r = await block();
        Console.WriteLine($"  {what,-34} {sw.ElapsedMilliseconds,5} ms  {describe(r)}");
        return r;
    }

    static string Counts<T>(IEnumerable<T> values) =>
        string.Join(", ", values.GroupBy(v => v).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}"));

    static async Task Live(string url, string token, string device)
    {
        var header = new Dictionary<string, string> { ["Authorization"] = $"MediaBrowser Client=\"Navi\", Device=\"Samsung TV\", DeviceId=\"{device}\", Version=\"1\", Token=\"{token}\"" };
        async Task<Dictionary<string, object>> Get(string path) =>
            (Dictionary<string, object>)Http.RequireOk(await Http.Request("GET", url + path, header, timeoutMs: 60_000), path.Split('?')[0]).Json();
        var info = (Dictionary<string, object>)Http.RequireOk(await Http.Get(url + "/System/Info/Public", null, 10_000), "public info").Json();
        var me = await Get("/Users/Me");
        var userId = me.Str("Id");
        Console.WriteLine($"live jellyfin: Jellyfin {info.Str("Version")}, signed in");
        var host = new Host(new Dictionary<string, string> { ["jellyfin.token"] = token });
        host.Settings["url"] = url;
        host.Settings["userId"] = userId;
        host.Settings["deviceId"] = device;
        host.Settings.Remove("tokenInUrl");
        var p = new JellyfinPlugin();
        p.Init(host);
        True(p.Status().Ready, "live jellyfin: ready");

        var movies = await Timed("items movies (added)", () => p.Items(new MediaQuery(MediaKind.Movie, MediaSort.Added, limit: 5)), m => $"{m.Total} total, {m.Items.Count} on the page");
        True(movies.Total > 0 && movies.Items.Count > 0, "live jellyfin: movies");
        // The last watched first: a series' own user data has no last played date; asked for, its episodes give it.
        var series = await Timed("items series (played)", () => p.Items(new MediaQuery(MediaKind.Series, MediaSort.Played, limit: 5)),
            s => $"{s.Total} total, {s.Items.Count(i => i.LastPlayedAt > 0)} of {s.Items.Count} with an own last played date");
        await Timed("items series (played, dates)", () => p.Items(new MediaQuery(MediaKind.Series, MediaSort.Played, limit: 10, facts: new[] { MediaFact.LastPlayed })), s =>
        {
            var dated = s.Items.Where(i => i.LastPlayedAt > 0).ToList();
            return $"{dated.Count} of {s.Items.Count} with a date from their episodes, newest first: {dated.Zip(dated.Skip(1), (a, b) => a.LastPlayedAt >= b.LastPlayedAt).All(x => x)}";
        });
        await Timed("items movies (played)", () => p.Items(new MediaQuery(MediaKind.Movie, MediaSort.Played, limit: 5)), m =>
            $"{m.Items.Count(i => i.LastPlayedAt > 0)} of {m.Items.Count} with a date, newest first: {m.Items.Zip(m.Items.Skip(1), (a, b) => a.LastPlayedAt >= b.LastPlayedAt).All(x => x)}");
        var term = new string(movies.Items[0].Title.Take(4).ToArray());
        await Timed("items search (movies+series)", () => p.Items(new MediaQuery(MediaKind.Other, search: term, limit: 5)), s => $"{s.Total} hits for a title's first letters");
        await Timed("items unplayed (movies+series)", () => p.Items(new MediaQuery(MediaKind.Other, unplayed: true, limit: 5,
            facts: new[] { MediaFact.Overview, MediaFact.Genres }, image: ImageKind.Poster)), s =>
            $"{s.Total} titles ({Counts(s.Items.Select(i => i.Kind))}), genres on {s.Items.Count(i => i.Genres.Count > 0)} of {s.Items.Count}, none played: {s.Items.All(i => !i.Played)}");
        await Timed("items favourites", () => p.Items(new MediaQuery(MediaKind.Movie, favorites: true, limit: 3)), m => $"{m.Total} movies");
        await Timed("items rating, page 2", () => p.Items(new MediaQuery(MediaKind.Movie, MediaSort.Rating, start: 5, limit: 5)), m => $"{m.Items.Count} items");
        await Timed("items name Z–A", () => p.Items(new MediaQuery(MediaKind.Movie, reversed: true, limit: 3)), m => $"{m.Total} total");
        await Timed("items unplayed", () => p.Items(new MediaQuery(MediaKind.Movie, unplayed: true, limit: 1)), m => $"{m.Total} movies");
        await Timed("items started (series via next up)", () => p.Items(new MediaQuery(MediaKind.Series, resumable: true, limit: 3)), m => $"{m.Total} series");
        var dated = movies.Items.FirstOrDefault(i => i.Year > 0);
        if (dated != null) await Timed("items of a year", () => p.Items(new MediaQuery(MediaKind.Movie, year: dated.Year, limit: 1)), m => $"{m.Total} movies");
        await Timed("items before M (A–Z jump)", () => p.Items(new MediaQuery(MediaKind.Movie, nameLessThan: "M", limit: 1)), m => $"{m.Total} titles before M");
        await Timed("posters (Kompakt)", () => p.Items(new MediaQuery(MediaKind.Series, image: ImageKind.Poster, limit: 2)),
            m => $"{m.Items.Count(i => i.Image(ImageKind.Poster, 300) != null)} of {m.Items.Count} with a poster");
        // The year filter's choices: per library (12.4's filters answer none without one).
        foreach (var kind in new[] { MediaKind.Movie, MediaKind.Series })
        {
            var years = await Timed("years " + kind.ToString().ToLowerInvariant(), () => p.Years(kind),
                y => $"{y.Count} years{(y.Count > 0 ? $", {y[y.Count - 1]}–{y[0]}" : "")}, newest first: {y.Zip(y.Skip(1), (a, b) => a > b).All(x => x)}");
            if (kind == MediaKind.Movie) True(years.Count > 0, "live jellyfin: movies have years of release");
        }
        var genres = await Timed("genres movies", () => p.Genres(MediaKind.Movie), g =>
            $"{g.Count} genres, {g.Count(x => x.Image != null)} with a picture, {g.Where(x => x.Image != null).Select(x => x.Image).Distinct().Count()} distinct");
        if (genres.Count > 0) await Timed("items by genre", () => p.Items(new MediaQuery(MediaKind.Movie, genre: genres[0].Id, limit: 3)), m => $"{m.Total} movies");
        var seriesGenres = await Timed("genres series", () => p.Genres(MediaKind.Series), g => $"{g.Count} genres");
        var shared = seriesGenres.FirstOrDefault(s => genres.Any(g => g.Name == s.Name));
        Console.WriteLine($"  genres of both kinds: {genres.Concat(seriesGenres).Select(g => g.Name).Distinct().Count()}; the same id in both: " +
            (shared != null ? (genres.First(g => g.Name == shared.Name).Id == shared.Id).ToString() : "no shared genre"));

        var movie = movies.Items[0];
        await Timed("details movie", () => p.Details(movie.Id), x => x == null ? "none" : $"{x.Genres.Count} genres, similar {x.Similar.Count}");
        var show = series.Items.FirstOrDefault();
        if (show != null)
        {
            await Timed("details series", () => p.Details(show.Id), x => x == null ? "none" : $"{x.Seasons.Count} seasons, similar {x.Similar.Count}");
            var seasons = await Timed("seasons", () => p.Seasons(show.Id), s => $"{s.Count} seasons");
            var all = await Timed("episodes of the series", () => p.Episodes(show.Id, null), e => $"{e.Count} episodes, {e.Count(i => !i.Played)} unwatched");
            int off = seasons.Count(s => all.Count(e => e.SeasonNumber == s.Number) != s.EpisodeCount || all.Count(e => e.SeasonNumber == s.Number && !e.Played) != s.UnplayedCount);
            Console.WriteLine($"  seasons whose counts differ from the episode list: {off} of {seasons.Count}");
            if (seasons.Count > 0) await Timed("episodes first season", () => p.Episodes(show.Id, seasons[0].Id), e => $"{e.Count} episodes, numbered: {e.All(i => i.EpisodeNumber > 0)}");
            await Timed("next up", () => p.NextUp(show.Id), n => n == null ? "none" : $"{n.Kind}, S{n.SeasonNumber}E{n.EpisodeNumber}");
        }
        var resume = (await Timed("continue watching", () => p.ContinueWatching(3), c => $"{c.Count(i => i.LastPlayedAt > 0)} of {c.Count} with a last played date")).FirstOrDefault();
        await Timed("search", () => p.Search(term, 5), s => $"{s.Count} hits");

        await Library(url, userId, header, Get);

        // The plugin's playback for the TV (PlaybackInfo, the item, its segments; no stream is opened).
        foreach (var target in new[] { movie, resume }.Where(x => x != null).GroupBy(x => x.Id).Select(g => g.First()))
        {
            var src = await Timed("playback (Q60R profile)", () => p.Playback(target.Id, Q60R), s => s?.Method.ToString() ?? "no stream for the TV's profile");
            if (src == null) continue;
            Console.WriteLine($"    {src.Kind}: audio {src.AudioTracks.Count} (chosen {src.AudioIndex}), subtitles {src.SubtitleTracks.Count} (text {src.Subtitles.Count}, " +
                $"chosen {src.SubtitleIndex}), segments {Counts(src.Segments.Select(x => x.Kind))}, chapters {src.Chapters.Count} ({src.Chapters.Count(c => c.Image != null)} stills), " +
                $"next {(src.Next != null ? "yes" : "no")}; video {src.Width}x{src.Height} {src.FrameRate:0.###} fps, hdr {src.Hdr ?? "none"}; " +
                $"facts {src.Facts?.Container}/{src.Facts?.VideoCodec}, reasons [{Join(src.Facts?.Reasons ?? new TranscodeReason[0])}]");
            Console.WriteLine($"    the token in the stream's URL (Tizen's player has no headers): {src.Url.Contains(token)}; in a subtitle URL: {src.Subtitles.Values.Any(s => s.Contains(token))}");
            True(src.Url.Contains(token), "live jellyfin: the TV's stream carries the token");
            True(!src.Subtitles.Values.Any(s => s.Contains(token)), "live jellyfin: no token in subtitle URLs");
        }
        True(host.Logs.All(l => !l.Contains(token)), "live jellyfin: no token in the plugin's log lines");
    }

    /// <summary>One file of the library as far as playback decisions go (its first media source): codec facts only.</summary>
    sealed class MediaFile
    {
        public string Id, Container, VideoKey, Resolution, Range, DefaultAudio, Bitrate;
        public List<string> Audio, Subtitles;
        public int Streams;
        public string DecisionKey => $"{Container} {VideoKey} {Range} {Resolution} | {DefaultAudio} | audio {Audio.Count}{(Streams > 32 ? " | > 32 streams" : "")}";

        public static MediaFile Of(Dictionary<string, object> item)
        {
            var src = item.Objs("MediaSources").FirstOrDefault();
            if (src == null) return null;
            var streams = src.Objs("MediaStreams");
            var v = streams.FirstOrDefault(s => s.Str("Type") == "Video");
            var audio = streams.Where(s => s.Str("Type") == "Audio").ToList();
            var def = audio.FirstOrDefault(s => s.Bool("IsDefault")) ?? audio.FirstOrDefault();
            string A(Dictionary<string, object> s) => $"{s.Str("Codec")} {s.Int("Channels")}ch";
            int h = v?.Int("Height") ?? 0;
            long mbps = src.Long("Bitrate") / 1_000_000;
            return new MediaFile
            {
                Id = item.Str("Id"),
                Container = src.Str("Container"),
                VideoKey = v == null ? "no video" : $"{v.Str("Codec")} {v.Str("Profile")} L{v.Str("Level")} {v.Int("BitDepth")}bit",
                Resolution = h == 0 ? "?" : h <= 576 ? "SD" : h <= 720 ? "720p" : h <= 1080 ? "1080p" : "2160p",
                Range = v?.StrOrNull("VideoRangeType") ?? "?",
                DefaultAudio = def == null ? "no audio" : A(def),
                Audio = audio.Select(A).ToList(),
                Subtitles = streams.Where(s => s.Str("Type") == "Subtitle").Select(s => s.Str("Codec").ToLowerInvariant() + (s.Bool("IsExternal") ? " (ext)" : "")).ToList(),
                Streams = streams.Count(s => !s.Bool("IsExternal")),
                Bitrate = mbps < 5 ? "<5 Mbit/s" : mbps < 15 ? "5–15" : mbps < 40 ? "15–40" : mbps < 60 ? "40–60" : "≥60",
            };
        }
    }

    /// <summary>
    /// What the library is made of (all movies, a random sample of episodes) and what the server decides for the Q60R's
    /// profile per kind of file: one PlaybackInfo per kind (its first file), weighted by the files of that kind.
    /// </summary>
    static async Task Library(string url, string userId, Dictionary<string, string> header, Func<string, Task<Dictionary<string, object>>> get)
    {
        var movies = await get($"/Items?userId={userId}&includeItemTypes=Movie&recursive=true&fields=MediaSources&enableImages=false&enableUserData=false&limit=2000");
        var episodes = await get($"/Items?userId={userId}&includeItemTypes=Episode&recursive=true&isMissing=false&fields=MediaSources&enableImages=false&enableUserData=false&sortBy=Random&limit=400");
        var files = movies.Objs("Items").Concat(episodes.Objs("Items")).Select(MediaFile.Of).Where(x => x != null).ToList();
        Console.WriteLine($"  library: {movies.Int("TotalRecordCount")} movies (all), {episodes.Objs("Items").Count} of {episodes.Int("TotalRecordCount")} episodes (random sample)");
        void Tally(string name, IEnumerable<string> values) => Console.WriteLine($"    {name,-14} {Counts(values)}");
        Tally("container", files.Select(x => x.Container));
        Tally("video", files.Select(x => x.VideoKey));
        Tally("resolution", files.Select(x => x.Resolution));
        Tally("range", files.Select(x => x.Range));
        Tally("default audio", files.Select(x => x.DefaultAudio));
        Tally("all audio", files.SelectMany(x => x.Audio));
        var subs = files.SelectMany(x => x.Subtitles).ToList();
        Tally("subtitles", subs.Count > 0 ? subs : new List<string> { "none" });
        Tally("bitrate", files.Select(x => x.Bitrate));
        Tally("streams", files.Select(x => x.Streams > 32 ? "> 32" : "≤ 32"));

        var profile = JfPlayback.DeviceProfile(Q60R);
        var groups = files.GroupBy(x => x.DecisionKey).OrderByDescending(g => g.Count()).Take(25).ToList();
        var methods = new Dictionary<string, int>();
        var reasons = new Dictionary<string, int>();
        int weighed = 0;
        Console.WriteLine($"  decisions for the Q60R's profile (HLS h264,hevc in TS; MKV with AC3/E-AC3; ≤ 32 streams), {groups.Count} kinds of file:");
        foreach (var g in groups)
        {
            var file = g.First();
            var body = JfPlayback.PlaybackInfoBody(userId, Q60R, profile, 0, null, null);
            var info = await Post($"{url}/Items/{file.Id}/PlaybackInfo?userId={userId}", header, body);
            var twin = JfPlayback.TextAlternative(info);
            if (twin != null) info = await Post($"{url}/Items/{file.Id}/PlaybackInfo?userId={userId}", header, JfPlayback.PlaybackInfoBody(userId, Q60R, profile, 0, null, twin));
            var src = info.Objs("MediaSources").FirstOrDefault();
            var chosen = src == null ? null : JfPlayback.Choose(src, file.Id, url, "navicheck", info.Str("PlaySessionId"), false);
            string label, why = "";
            if (chosen == null) label = "none (" + (info.StrOrNull("ErrorCode") ?? "no source") + ")";
            else
            {
                var (method, u) = chosen.Value;
                why = Join(JfPlayback.TranscodeReasons(u));
                var video = src.Objs("MediaStreams").FirstOrDefault(s => s.Str("Type") == "Video");
                label = method == PlayMethod.DirectStream && u.Contains("master.m3u8") ? "REMUX"
                    : method == PlayMethod.Transcode ? (video != null && JfPlayback.VideoCopied(video, method, u) ? "AUDIO" : "VIDEO")
                    : method.ToString();
                foreach (var r in JfPlayback.TranscodeReasons(u)) reasons[r] = (reasons.TryGetValue(r, out var n) ? n : 0) + g.Count();
            }
            methods[label] = (methods.TryGetValue(label, out var m) ? m : 0) + g.Count();
            weighed += g.Count();
            Console.WriteLine($"    {g.Count(),4} × {g.Key} → {label}{(why.Length > 0 ? " [" + why + "]" : "")}{(twin != null ? " (text twin)" : "")}");
        }
        Console.WriteLine($"  methods (weighted by files, {weighed} of {files.Count}): " +
            string.Join(", ", methods.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value} ({100.0 * kv.Value / Math.Max(1, weighed):0} %)")));
        Console.WriteLine("  reasons (weighted by files): " + string.Join(", ", reasons.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}")));
        Console.WriteLine("  AUDIO = a transcode of the audio only (video passed through); VIDEO = the video is encoded");
        True(groups.Count == 0 || methods.Keys.Any(k => !k.StartsWith("none", StringComparison.Ordinal)), "live jellyfin: the server takes the Q60R's profile");
    }

    static async Task<Dictionary<string, object>> Post(string url, Dictionary<string, string> header, Dictionary<string, object> body) =>
        (Dictionary<string, object>)Http.RequireOk(await Http.Request("POST", url, header, System.Text.Encoding.UTF8.GetBytes(Json.Write(body)), timeoutMs: 60_000),
            "PlaybackInfo").Json();
}
