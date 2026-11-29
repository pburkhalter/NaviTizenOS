using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Util;
using static Check;

/// <summary>
/// The bench of the repository and summary checks (P05): a main thread the check pumps itself (<see cref="Bg.SetMain"/>),
/// <see cref="MainTimer"/> and <see cref="Idle"/> on a hand-moved clock, and fake plugins that the registry hands out
/// through its demo hook (config ui.demo with every real plugin of the area not ready; services.home/music name a direct
/// plugin that is not set up, box.source "" keeps the box's live TV and routing away). Requests still run on the real io
/// threads: a check pumps until what it waits for arrived. Disposing it puts everything back.
/// </summary>
sealed class ContentBench : IDisposable
{
    public long Now = 50_000_000;
    readonly ConcurrentQueue<Action> main = new ConcurrentQueue<Action>();
    readonly List<Pending> timers = new List<Pending>();
    readonly Func<long> oldClock = Idle.Clock;
    readonly Func<long, Action, IDisposable> oldSchedule = MainTimer.Schedule;
    readonly IDemoProvider oldDemo = PluginRegistry.Demo;
    readonly Func<IReadOnlyList<IGameService>> oldAccounts = GamesRepo.Accounts;
    readonly Dictionary<string, object> oldHome, oldSources;

    public readonly List<string> Events = new List<string>();
    public readonly FakeDemo Demo = new FakeDemo();
    public readonly FakeGames Games = new FakeGames();

    public bool Ready { get; }

    sealed class Pending : IDisposable
    {
        public long Due;
        public Action Action;
        public bool Dropped;
        public void Dispose() => Dropped = true;
    }

    public ContentBench()
    {
        var cfg = PluginRegistry.Config;
        if (cfg == null) { Fail("content bench: the registry is not initialised (RegistryChecks first)"); return; }
        Ready = true;
        oldSources = new Dictionary<string, object> { ["sources"] = cfg.Sources().Select(s => (object)s.ToJson()).ToList() };
        oldHome = new Dictionary<string, object>
        {
            ["weather"] = cfg.HomeWeather,
            ["scenes"] = cfg.HomeScenes().Select(s => (object)s.ToJson()).ToList(),
            ["favorites"] = cfg.HomeFavorites.Select(f => (object)f).ToList(),
        };
        Idle.Clock = () => Interlocked.Read(ref Now);
        MainTimer.Schedule = Schedule;
        Bg.SetMain(a => main.Enqueue(a));
        Demo.Home = new FakeHome(Events);
        Demo.Sources = new FakeSource(Events);
        PluginRegistry.Demo = Demo;
        GamesRepo.Accounts = () => new IGameService[] { Games };
        cfg.Patch(new Dictionary<string, object>
        {
            ["ui"] = new Dictionary<string, object> { ["demo"] = true },
            ["location"] = new Dictionary<string, object> { ["name"] = "" },
            ["sources"] = new List<object>
            {
                new Dictionary<string, object> { ["id"] = "ps5", ["category"] = "console", ["name"] = "PlayStation 5", ["short"] = "PS5",
                    ["source"] = "fakesrc:HDMI3", ["wake"] = "button.wake" },
                new Dictionary<string, object> { ["id"] = "switch", ["category"] = "console", ["name"] = "Nintendo Switch", ["short"] = "Switch",
                    ["source"] = "", ["hint"] = "Eingang unbekannt" },
            },
            ["home"] = new Dictionary<string, object>
            {
                // Start's weather "" = the home's first weather entity (FakeHome.Entities: weather.home).
                ["weather"] = "",
                ["scenes"] = new List<object>(),
                ["favorites"] = new List<object> { "light.a", "scene.movie" },
            },
        });
        Idle.Touch();
        MediaRepo.Trim();
        MusicRepo.Trim();
        LiveTvRepo.Trim();
    }

    public void Dispose()
    {
        if (!Ready) return;
        Settle();
        var cfg = PluginRegistry.Config;
        cfg.Patch(new Dictionary<string, object> { ["ui"] = new Dictionary<string, object> { ["demo"] = false }, ["home"] = oldHome });
        cfg.Patch(oldSources);
        PluginRegistry.Demo = oldDemo;
        GamesRepo.Accounts = oldAccounts;
        Bg.SetMain(null);
        MainTimer.Schedule = oldSchedule;
        Idle.Clock = oldClock;
        Idle.Touch();
    }

    IDisposable Schedule(long ms, Action a)
    {
        var p = new Pending { Due = Interlocked.Read(ref Now) + ms, Action = a };
        lock (timers) timers.Add(p);
        return p;
    }

    /// <summary>Runs what waits in the main queue (no waiting).</summary>
    public void Drain() { while (main.TryDequeue(out var a)) a(); }

    /// <summary>Runs the main queue until [until] holds (the io threads answer meanwhile), at most [ms] of real time.</summary>
    public bool Pump(Func<bool> until, string what, int ms = 3000)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            Drain();
            if (until()) return true;
            if (sw.ElapsedMilliseconds > ms) { Fail(what + ": nothing arrived in " + ms + " ms"); return false; }
            Thread.Sleep(1);
        }
    }

    /// <summary>Runs the main queue until nothing arrived for [quietMs] (requests under way have answered).</summary>
    public void Settle(int quietMs = 60)
    {
        var quiet = Stopwatch.StartNew();
        while (quiet.ElapsedMilliseconds < quietMs)
        {
            if (main.TryDequeue(out var a)) { a(); quiet.Restart(); }
            else Thread.Sleep(1);
        }
    }

    /// <summary>Moves the clock by [ms]: the timers due meanwhile run in order, each at its time, the main queue after each.</summary>
    public void Advance(long ms)
    {
        long end = Interlocked.Read(ref Now) + ms;
        while (true)
        {
            Drain();
            Pending next;
            lock (timers)
            {
                timers.RemoveAll(p => p.Dropped);
                next = timers.Where(p => p.Due <= end).OrderBy(p => p.Due).FirstOrDefault();
                if (next != null) timers.Remove(next);
            }
            if (next == null) break;
            Interlocked.Exchange(ref Now, Math.Max(Interlocked.Read(ref Now), next.Due));
            next.Action();
        }
        Interlocked.Exchange(ref Now, end);
        Drain();
    }

    /// <summary>Whether a fake recorded [e] (the fakes write from the io threads).</summary>
    public bool Saw(string e) { lock (Events) return Events.Contains(e); }

    /// <summary>What the fakes recorded, in order.</summary>
    public string Seen() { lock (Events) return string.Join(",", Events); }

    public void ClearEvents() { lock (Events) Events.Clear(); }

    /// <summary>A key now (Idle.Touch on the bench's clock).</summary>
    public void Key() => Idle.Touch();
}

sealed class FakeDemo : IDemoProvider
{
    public IMediaLibrary Library { get; set; } = new FakeLibrary();
    public IHomeControl Home { get; set; }
    public ILiveTv LiveTv { get; set; } = new FakeLiveTv();
    public IMusicService Music { get; set; } = new FakeMusic();
    public ISourceControl Sources { get; set; }
}

sealed class FakeItem : MediaItem
{
    readonly string id, title;
    readonly MediaKind kind;
    readonly string seriesId;
    public FakeItem(string id, string title, MediaKind kind = MediaKind.Movie, string seriesId = null) { this.id = id; this.title = title; this.kind = kind; this.seriesId = seriesId; }
    public override string Id => id;
    public override string Title => title;
    public override string Subtitle => kind == MediaKind.Episode ? "S1 · E2" : "2024";
    public override string Overview => null;
    public override float Progress => 0.4f;
    public override int RemainingMinutes => 30;
    public override string Image(ImageKind k, int maxWidth) => "https://img.invalid/" + id + "/" + k + "/" + maxWidth;
    public override MediaKind Kind => kind;
    public override string SeriesId => seriesId;
}

sealed class FakeLibrary : MediaLibraryBase
{
    public int ContinueAsked, ItemsAsked, DetailsAsked;
    /// <summary>While set, ContinueWatching waits for it (a request under way).</summary>
    public volatile TaskCompletionSource<bool> Gate;
    public Exception ItemsFail;
    public List<MediaItem> Resume = new List<MediaItem> { new FakeItem("m1", "Der Film"), new FakeItem("e1", "Die Serie", MediaKind.Episode, "s1") };

    public override string Id => "fakelib";
    public override string Name => "Bibliothek";
    public override PluginStatus Status() => new PluginStatus(true, "");
    public override Task<IReadOnlyList<MediaItem>> Search(string query, int limit = 5) => Task.FromResult<IReadOnlyList<MediaItem>>(new MediaItem[0]);

    public override async Task<IReadOnlyList<MediaItem>> ContinueWatching(int limit = 1)
    {
        Interlocked.Increment(ref ContinueAsked);
        var gate = Gate;
        if (gate != null) await gate.Task.ConfigureAwait(false);
        return Resume.Take(limit).ToList();
    }

    /// <summary>„Als Nächstes“: the series' next episode.</summary>
    public override Task<IReadOnlyList<MediaItem>> NextUpList(int limit = 100) =>
        Task.FromResult<IReadOnlyList<MediaItem>>(new MediaItem[] { new FakeItem("e1", "Die Serie", MediaKind.Episode, "s1") });

    public override Task<MediaPage> Items(MediaQuery q)
    {
        Interlocked.Increment(ref ItemsAsked);
        if (ItemsFail != null) throw ItemsFail;
        var items = Enumerable.Range(q.Start, q.Limit)
            .Select(i => (MediaItem)new FakeItem((q.Kind == MediaKind.Series ? "s" : "m") + (i + 1), "Titel " + (i + 1), q.Kind)).ToList();
        return Task.FromResult(new MediaPage(items, 100));
    }

    public override Task<MediaDetails> Details(string id)
    {
        Interlocked.Increment(ref DetailsAsked);
        return Task.FromResult(new MediaDetails(new FakeItem(id, "Details " + id)));
    }
}

/// <summary>A home whose states the check sets ([Real]); a watch counts as one subscription, [Push] sends a change to the open ones.</summary>
class FakeHome : HomeControlBase
{
    readonly List<string> events;
    public bool IsReady = true;
    /// <summary>False: Watch is null (the Navi box: the repository polls).</summary>
    public bool Pushes = true;
    public bool FailActivate;
    public int StatesAsked, WatchesOpened, WatchesClosed;
    public readonly ConcurrentDictionary<string, EntityState> Real = new ConcurrentDictionary<string, EntityState>();
    readonly List<Action<EntityState>> open = new List<Action<EntityState>>();

    public FakeHome(List<string> events)
    {
        this.events = events;
        var toggle = new[] { HomeFeature.Toggle };
        // The condition's words come from weatherText, not from the display (structure review 2026-11-28 #42).
        SetState(new EntityState("weather.home", "12 °C · Bedeckt", false, true, value: "12 °C", icon: "cloud", name: "Zuhause", kind: DeviceKind.Weather,
            weatherText: "cloudy"));
        SetState(new EntityState("light.a", "Aus", false, true, name: "Deckenlicht", controls: toggle, kind: DeviceKind.Light));
        SetState(new EntityState("light.dim", "50 %", true, true, name: "Stehlampe", level: 50, controls: new[] { HomeFeature.Toggle, HomeFeature.Level }, kind: DeviceKind.Light));
        SetState(new EntityState("switch.s", "Aus", false, true, name: "Kaffee", controls: toggle, kind: DeviceKind.Switch));
    }

    public void SetState(EntityState s) => Real[s.Id] = s;

    /// <summary>The home reports [s] (on the check's thread, as a socket thread would).</summary>
    public void Push(EntityState s)
    {
        SetState(s);
        List<Action<EntityState>> to;
        lock (open) to = open.ToList();
        foreach (var cb in to) cb(s);
    }

    public override string Id => "fakehome";
    public override string Name => "Zuhause";
    public override PluginStatus Status() => new PluginStatus(IsReady, IsReady ? "" : "Nicht eingerichtet");

    public override Task<IReadOnlyDictionary<string, EntityState>> States(IReadOnlyList<string> ids)
    {
        Interlocked.Increment(ref StatesAsked);
        IReadOnlyDictionary<string, EntityState> r = ids.Where(Real.ContainsKey).Distinct().ToDictionary(i => i, i => Real[i]);
        return Task.FromResult(r);
    }

    public override bool CanActivate(string id) => !id.StartsWith("weather.", StringComparison.Ordinal);

    public override Task Activate(string id)
    {
        lock (events) events.Add("activate " + id);
        if (FailActivate) throw new IOException("Licht antwortet nicht");
        return Task.CompletedTask;
    }

    public override Task RunScene(string action, string target)
    {
        lock (events) events.Add("scene " + action + "|" + target);
        return Task.CompletedTask;
    }

    public override Task SetLevel(string id, int percent)
    {
        lock (events) events.Add("level " + id + " " + percent);
        return Task.CompletedTask;
    }

    /// <summary>The picker's list: the weather first among the home's weather entities (Start's weather when none is chosen).</summary>
    public override Task<IReadOnlyList<EntityInfo>> Entities() => Task.FromResult<IReadOnlyList<EntityInfo>>(new[]
    {
        new EntityInfo("light.a", "Licht", kind: DeviceKind.Light),
        new EntityInfo("weather.home", "Zuhause", kind: DeviceKind.Weather),
        new EntityInfo("switch.s", "Kaffee", kind: DeviceKind.Switch),
        new EntityInfo("weather.other", "Anderswo", kind: DeviceKind.Weather),
    });

    public override IDisposable Watch(IReadOnlyList<string> ids, Action<EntityState> onChange)
    {
        if (!Pushes) return null;
        Interlocked.Increment(ref WatchesOpened);
        lock (open) open.Add(onChange);
        return new Handle(() => { lock (open) open.Remove(onChange); Interlocked.Increment(ref WatchesClosed); });
    }

    sealed class Handle : IDisposable
    {
        Action close;
        public Handle(Action close) { this.close = close; }
        public void Dispose() { Interlocked.Exchange(ref close, null)?.Invoke(); }
    }
}

sealed class FakeMusic : MusicServiceBase
{
    public int NowAsked;
    public readonly List<string> Controls = new List<string>();
    public volatile NowPlaying Np = new NowPlaying("Lied", "Band", "https://img.invalid/cover", true, 1_000, 200_000, "Fernseher", "tv", 30, album: "Album");
    public List<MusicItem> Recent = new List<MusicItem> { new MusicItem("t1", "Altes Lied", "Band", null, "fake:track:1") };
    /// <summary>While set, NowPlaying waits for it and then answers what played when it was asked.</summary>
    public volatile TaskCompletionSource<bool> Gate;

    public override string Id => "fakemusic";
    public override string Name => "Musik";
    public override PluginStatus Status() => new PluginStatus(true, "");
    public override Task<IReadOnlyList<MusicShelf>> Shelves() =>
        Task.FromResult<IReadOnlyList<MusicShelf>>(new[] { new MusicShelf("Zuletzt", Recent) });

    public override async Task<NowPlaying> NowPlaying()
    {
        Interlocked.Increment(ref NowAsked);
        var np = Np;
        var gate = Gate;
        if (gate != null) await gate.Task.ConfigureAwait(false);
        return np;
    }

    public override Task Play(MusicItem item, string deviceId = null) { lock (Controls) Controls.Add("play " + item.Id); return Task.CompletedTask; }
    public override Task Control(MusicControl action) { lock (Controls) Controls.Add(action.Id()); return Task.CompletedTask; }
    public override Task SetVolume(int percent) => Task.CompletedTask;
    public override Task<IReadOnlyList<MusicDevice>> Devices() =>
        Task.FromResult<IReadOnlyList<MusicDevice>>(new[] { new MusicDevice("tv", "Fernseher", "TV", true, 30), new MusicDevice("box", "Box", "TV", false, 20) });
    public override Task Transfer(string deviceId) { lock (Controls) Controls.Add("transfer " + deviceId); return Task.CompletedTask; }
    public override Task<IReadOnlyList<MusicItem>> RecentlyPlayed(int limit = 1) => Task.FromResult<IReadOnlyList<MusicItem>>(Recent.Take(limit).ToList());
}

sealed class FakeLiveTv : LiveTvBase
{
    public int ChannelsAsked, GuideAsked;
    public override string Id => "fakelive";
    public override string Name => "Live";
    public override PluginStatus Status() => new PluginStatus(true, "");

    public override Task<IReadOnlyList<TvChannel>> Channels()
    {
        Interlocked.Increment(ref ChannelsAsked);
        return Task.FromResult<IReadOnlyList<TvChannel>>(new[] { new TvChannel("1", 1, "Eins"), new TvChannel("2", 2, "Zwei") });
    }

    public override string Logo(TvChannel channel) => "https://img.invalid/logo/" + channel.Id;
    public override Task Play(TvChannel channel) => Task.CompletedTask;
    public override Task ResumeLive() => Task.CompletedTask;

    public override Task<IReadOnlyDictionary<string, NowNext>> NowNext(IReadOnlyList<string> ids)
    {
        IReadOnlyDictionary<string, NowNext> r = ids.ToDictionary(i => i, i => new NowNext(new TvProgram("Jetzt " + i, 0, long.MaxValue), null));
        return Task.FromResult(r);
    }

    public override Task<IReadOnlyDictionary<string, IReadOnlyList<TvProgram>>> Guide(IReadOnlyList<string> ids, long from, long to)
    {
        Interlocked.Increment(ref GuideAsked);
        IReadOnlyDictionary<string, IReadOnlyList<TvProgram>> r = ids.ToDictionary(i => i, i => (IReadOnlyList<TvProgram>)new[] { new TvProgram("Sendung " + i, from, to) });
        return Task.FromResult(r);
    }
}

/// <summary>The consoles' TV inputs (the demo hook's source: "fakesrc:HDMI3"); switching is an event.</summary>
sealed class FakeSource : SourceControlBase
{
    readonly List<string> events;
    public FakeSource(List<string> events) { this.events = events; }
    public override string Id => "fakesrc";
    public override string Name => "Fernseher";
    public override PluginStatus Status() => new PluginStatus(true, "");
    public override IReadOnlyList<SourceInfo> Sources() => new[] { new SourceInfo("HDMI3", "HDMI 3") };
    public override Task Activate(string sourceId) { lock (events) events.Add("input " + sourceId); return Task.CompletedTask; }
}

sealed class FakeGames : GameServiceBase
{
    public int RecentAsked, PresenceAsked;
    public PlayedTitle Playing;
    public override string Id => "fakepsn";
    public override string Name => "PlayStation";
    public override PluginStatus Status() => new PluginStatus(true, "");
    public override IReadOnlyList<string> SourceIds => new[] { "ps5" };

    public override Task<IReadOnlyList<PlayedTitle>> Recent(int limit = 12)
    {
        Interlocked.Increment(ref RecentAsked);
        return Task.FromResult<IReadOnlyList<PlayedTitle>>(new[]
        {
            new PlayedTitle("a", "Astro", null, 1_763_000_000_000L, 60), new PlayedTitle("h", "Horizon", null, 1_762_000_000_000L, null),
        });
    }

    public override Task<GamePresence> Presence()
    {
        Interlocked.Increment(ref PresenceAsked);
        return Task.FromResult(new GamePresence(Playing != null, Playing, "PS5"));
    }
}
