using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Content;
using static Check;
using static Navi.Core.Strings;

/// <summary>
/// The search (P25, Android's content/SearchRepo.kt; Android has no JVM test of it) on the bench's hand-moved clock: the
/// 300 ms debounce (only the last query is asked), answers to an older query dropped, partial answers in the order media,
/// music, home with <c>Done</c> once all three answered, "" at once, the home's rooms and devices by name with the
/// unknown ids asked once per session, and the recent searches (first, no duplicates, five, kept in the data folder).
/// </summary>
static class SearchRepoChecks
{
    /// <summary>After RegistryChecks: the registry and its config must be there.</summary>
    const int Order = 1;

    static void Run()
    {
        using (var b = new ContentBench())
        {
            if (!b.Ready) return;
            var demo = b.Demo;
            IMediaLibrary oldLib = demo.Library;
            IMusicService oldMusic = demo.Music;
            IHomeControl oldHome = demo.Home;
            var lib = new SearchLibrary();
            var music = new SearchMusic();
            var home = new RoomsHome(b.Events);
            demo.Library = lib;
            demo.Music = music;
            demo.Home = home;
            try
            {
                Debounce(b, lib);
                Partials(b, lib, music);
                Older(b, lib);
                Home(b, demo);
            }
            finally
            {
                lib.Release();
                b.Settle();
                demo.Library = oldLib;
                demo.Music = oldMusic;
                demo.Home = oldHome;
            }
        }
        Recent();
    }

    static void Debounce(ContentBench b, SearchLibrary lib)
    {
        var got = new List<SearchRepo.Results>();
        var s = new SearchRepo.Session(got.Add);
        // "" clears at once, without the timer.
        s.Query("  ");
        Eq(1, got.Count, "debounce: an empty query answers at once");
        True(got.Count == 1 && got[0].Query == "" && got[0].Hits.Count == 0 && got[0].Done, "debounce: the empty answer is done and has no hits");
        got.Clear();
        // Typed "A", "Au", "Aur" 100 ms apart: nothing asked until 300 ms after the last key, then only "Aur".
        s.Query("A");
        b.Advance(100);
        s.Query("Au");
        b.Advance(100);
        s.Query("Aur");
        b.Advance(299);
        b.Settle();
        Eq("", lib.AskedList(), "debounce: nothing asked before 300 ms after the last key");
        Eq(0, got.Count, "debounce: no answer before then");
        b.Advance(1);
        b.Pump(() => got.Any(r => r.Done), "debounce: the answer");
        Eq("Aur", lib.AskedList(), "debounce: only the last query is asked, once");
        True(got.All(r => r.Query == "Aur"), "debounce: every answer is the last query's");
        // The page closed: a query typed before Cancel is never asked.
        lib.Clear();
        got.Clear();
        s.Query("Echo");
        b.Advance(100);
        s.Cancel();
        b.Advance(1000);
        b.Settle();
        Eq("", lib.AskedList(), "cancel: the pending query is dropped");
        Eq(0, got.Count, "cancel: nothing arrives");
    }

    static void Partials(ContentBench b, SearchLibrary lib, SearchMusic music)
    {
        lib.Clear();
        var got = new List<SearchRepo.Results>();
        var s = new SearchRepo.Session(got.Add);
        // The library waits: the music and the home answer first, not done yet.
        lib.Hold("Aur");
        s.Query("Aur");
        b.Advance(SearchRepo.DebounceMs);
        b.Pump(() => got.Count >= 2, "partials: music and home");
        b.Settle();
        Eq(2, got.Count, "partials: two partial answers while the library waits");
        True(got.All(r => !r.Done), "partials: not done while a source has not answered");
        var last = got.Last();
        Eq("Laura Masotto", last.Hits.FirstOrDefault()?.Title, "partials: the music's hit");
        Eq(T("search.kind.artist"), last.Hits.FirstOrDefault()?.What, "partials: an artist's kind word");
        True(last.Hits.FirstOrDefault()?.Music?.Item.Id == "a1", "partials: the hit carries its music entry");
        lib.Release();
        b.Pump(() => got.Any(r => r.Done), "partials: the library's answer");
        var done = got.Last();
        True(done.Done, "partials: done once every source answered");
        Eq("Aurora|Laura Masotto", string.Join("|", done.Hits.Select(h => h.Title)), "partials: media first, then music, then the home");
        Eq(T("search.kind.series"), done.Hits[0].What, "partials: a series' kind word");
        Eq("https://img.invalid/s1/Card/320", done.Hits[0].Image, "partials: the media hit's card picture");
        True(done.Hits[0].Media?.Id == "s1", "partials: the hit carries its media item");
        // An episode reads "Series · Name"; a source that fails answers no hits (the others still come).
        got.Clear();
        lib.Clear();
        music.Fail = true;
        s.Query("Folge");
        b.Advance(SearchRepo.DebounceMs);
        b.Pump(() => got.Any(r => r.Done), "partials: the episode");
        music.Fail = false;
        Eq("Aurora · Die Folge", got.Last().Hits.FirstOrDefault()?.Title, "partials: an episode with its series");
        Eq(T("search.kind.episode"), got.Last().Hits.FirstOrDefault()?.What, "partials: an episode's kind word");
        Eq(1, got.Last().Hits.Count, "partials: a failing source answers no hits");
        // Why a source could not be asked comes with the answer (Android 4029bd8: not „Keine Treffer“ while the library is
        // down), each reason once; a source that answered adds none.
        Eq("the service does not answer", string.Join("|", got.Last().Failures), "partials: the failing music service's reason");
        True(done.Failures.Count == 0, "partials: no failure while every source answered");
        got.Clear();
        lib.Clear();
        s.Query("Kaputt");
        b.Advance(SearchRepo.DebounceMs);
        b.Pump(() => got.Any(r => r.Done), "partials: the library's failure");
        var broken = got.Last();
        Eq(0, broken.Hits.Count, "partials: a library that fails finds nothing");
        Eq("the library does not answer", string.Join("|", broken.Failures), "partials: and says why");
    }

    static void Older(ContentBench b, SearchLibrary lib)
    {
        lib.Clear();
        var got = new List<SearchRepo.Results>();
        var s = new SearchRepo.Session(got.Add);
        // "Aur" is asked and waits; meanwhile "Aurora" is typed and answered: the late "Aur" answer is dropped.
        lib.Hold("Aur");
        s.Query("Aur");
        b.Advance(SearchRepo.DebounceMs);
        b.Pump(() => lib.AskedList().Contains("Aur"), "older: the first query is asked");
        // The music's and the home's answers to "Aur" arrive meanwhile (the query is still the current one).
        b.Settle();
        got.Clear();
        s.Query("Aurora");
        b.Advance(SearchRepo.DebounceMs);
        b.Pump(() => got.Any(r => r.Done && r.Query == "Aurora"), "older: the newer query's answer");
        int n = got.Count;
        lib.Release();
        b.Settle(120);
        Eq(n, got.Count, "older: the older query's late answer is dropped");
        True(got.All(r => r.Query == "Aurora"), "older: only the newer query's answers arrive");
        Eq("Aur,Aurora", lib.AskedList(), "older: both queries were asked");
    }

    static void Home(ContentBench b, FakeDemo demo)
    {
        // A home of its own: the repository drops the states it cached for the earlier queries' home.
        var home = new RoomsHome(b.Events);
        demo.Home = home;
        var got = new List<SearchRepo.Results>();
        var s = new SearchRepo.Session(got.Add);
        int asked = home.StatesAsked;
        // "licht": the device "Deckenlicht" in its room; the room "Lichthof" by its name. The rooms' devices are asked once,
        // and "light.gone" (the home does not know it) is not asked again at the next key.
        s.Query("licht");
        b.Advance(SearchRepo.DebounceMs);
        b.Pump(() => got.Any(r => r.Done), "home: the answer");
        var hits = got.Last().Hits;
        Eq("Lichthof|Deckenlicht · Wohnzimmer", string.Join("|", hits.Select(h => h.Title)), "home: the room first, then the device with its room");
        Eq(T("search.kind.room") + "|" + HomeText.KindLabel(DeviceKind.Light), string.Join("|", hits.Select(h => h.What)), "home: the kind words");
        True(hits.Count == 2 && hits[0].Room?.Id == "yard" && hits[1].Device == "light.a" && hits[1].Room?.Id == "living",
            "home: a room hit carries its room, a device hit its room and entity");
        Eq(asked + 1, home.StatesAsked, "home: the missing states are asked once");
        Eq("light.a,light.gone", home.LastAsked, "home: only the devices without a known state");
        got.Clear();
        s.Query("lichth");
        b.Advance(SearchRepo.DebounceMs);
        b.Pump(() => got.Any(r => r.Done), "home: the second answer");
        Eq(asked + 1, home.StatesAsked, "home: a device the home did not know is not asked again in the session");
        Eq("Lichthof", string.Join("|", got.Last().Hits.Select(h => h.Title)), "home: the second query's hits");
    }

    static void Recent()
    {
        var dir = Path.Combine(Dir, "search");
        Directory.CreateDirectory(dir);
        Eq(0, SearchRepo.Recent(dir).Count, "recent: none at first");
        SearchRepo.Remember(dir, "  ");
        Eq(0, SearchRepo.Recent(dir).Count, "recent: a blank search is not kept");
        foreach (var q in new[] { "Aur", "Echo", "Licht", "Jazz", "Nord" }) SearchRepo.Remember(dir, q);
        Eq("Nord,Jazz,Licht,Echo,Aur", string.Join(",", SearchRepo.Recent(dir)), "recent: newest first");
        SearchRepo.Remember(dir, " aur ");
        Eq("aur,Nord,Jazz,Licht,Echo", string.Join(",", SearchRepo.Recent(dir)), "recent: again first, once (case ignored), trimmed");
        SearchRepo.Remember(dir, "Wald");
        Eq("Wald,aur,Nord,Jazz,Licht", string.Join(",", SearchRepo.Recent(dir)), "recent: five kept");
        // Written off the main thread; another folder is read from its own file, and the first one from disk again.
        var file = Path.Combine(dir, "navi_search.json");
        for (int i = 0; i < 300 && !(File.Exists(file) && File.ReadAllText(file).Contains("Wald")); i++) Thread.Sleep(10);
        var other = Path.Combine(Dir, "search2");
        Directory.CreateDirectory(other);
        Eq(0, SearchRepo.Recent(other).Count, "recent: another folder has its own list");
        Eq("Wald,aur,Nord,Jazz,Licht", string.Join(",", SearchRepo.Recent(dir)), "recent: read back from the file");
    }

    // ---- fakes --------------------------------------------------------------------------------------------------------

    sealed class SearchItem : MediaItem
    {
        readonly string id, title, name, series;
        readonly MediaKind kind;
        public SearchItem(string id, string title, MediaKind kind, string name = null, string series = null)
        { this.id = id; this.title = title; this.kind = kind; this.name = name; this.series = series; }
        public override string Id => id;
        public override string Title => title;
        public override string Name => name ?? title;
        public override string SeriesName => series;
        public override string Subtitle => "";
        public override string Overview => null;
        public override float Progress => 0f;
        public override int RemainingMinutes => 0;
        public override MediaKind Kind => kind;
        public override string Image(ImageKind k, int maxWidth) => "https://img.invalid/" + id + "/" + k + "/" + maxWidth;
    }

    /// <summary>A library that records its queries and holds the one named by <see cref="Hold"/> until <see cref="Release"/>.</summary>
    sealed class SearchLibrary : MediaLibraryBase
    {
        readonly ConcurrentQueue<string> asked = new ConcurrentQueue<string>();
        volatile string held;
        volatile TaskCompletionSource<bool> gate;

        public override string Id => "searchlib";
        public override string Name => "Bibliothek";
        public override PluginStatus Status() => new PluginStatus(true, "");

        public string AskedList() => string.Join(",", asked);
        public void Clear() { while (asked.TryDequeue(out _)) { } }
        public void Hold(string q) { held = q; gate = new TaskCompletionSource<bool>(); }
        public void Release() { held = null; gate?.TrySetResult(true); }

        public override async Task<IReadOnlyList<MediaItem>> Search(string query, int limit = 5)
        {
            asked.Enqueue(query);
            var g = gate;
            if (query == held && g != null) await g.Task.ConfigureAwait(false);
            if (query.StartsWith("Aur", StringComparison.Ordinal))
                return new MediaItem[] { new SearchItem("s1", "Aurora", MediaKind.Series) };
            if (query == "Folge")
                return new MediaItem[] { new SearchItem("e1", "Aurora", MediaKind.Episode, "Die Folge", "Aurora") };
            if (query == "Kaputt") throw new IOException("the library does not answer");
            return new MediaItem[0];
        }
    }

    sealed class SearchMusic : MusicServiceBase
    {
        public volatile bool Fail;
        public override string Id => "searchmusic";
        public override string Name => "Musik";
        public override PluginStatus Status() => new PluginStatus(true, "");
        public override Task<IReadOnlyList<MusicItem>> Search(string query)
        {
            if (Fail) throw new IOException("the service does not answer");
            IReadOnlyList<MusicItem> r = query.StartsWith("Aur", StringComparison.Ordinal)
                ? new[] { new MusicItem("a1", "Laura Masotto", "", "https://img.invalid/a1", "fake:artist:1", kind: MusicKind.Artist) }
                : new MusicItem[0];
            return Task.FromResult(r);
        }
        public override Task<IReadOnlyList<MusicShelf>> Shelves() => Task.FromResult<IReadOnlyList<MusicShelf>>(new MusicShelf[0]);
        public override Task<NowPlaying> NowPlaying() => Task.FromResult<NowPlaying>(null);
        public override Task Play(MusicItem item, string deviceId = null) => Task.CompletedTask;
        public override Task Control(MusicControl action) => Task.CompletedTask;
        public override Task SetVolume(int percent) => Task.CompletedTask;
        public override Task<IReadOnlyList<MusicDevice>> Devices() => Task.FromResult<IReadOnlyList<MusicDevice>>(new MusicDevice[0]);
        public override Task Transfer(string deviceId) => Task.CompletedTask;
    }

    /// <summary>The bench's home with two rooms; "light.gone" is in a room but the home has no state for it.</summary>
    sealed class RoomsHome : FakeHome
    {
        public string LastAsked = "";
        public RoomsHome(List<string> events) : base(events) { }

        public override Task<IReadOnlyList<Room>> Rooms() => Task.FromResult<IReadOnlyList<Room>>(new[]
        {
            new Room("living", "Wohnzimmer", new[] { "light.a", "light.gone" }, new Dictionary<string, DeviceKind> { ["light.a"] = DeviceKind.Light }),
            new Room("yard", "Lichthof", new string[0]),
        });

        public override Task<IReadOnlyDictionary<string, EntityState>> States(IReadOnlyList<string> ids)
        {
            LastAsked = string.Join(",", ids);
            return base.States(ids);
        }
    }
}
