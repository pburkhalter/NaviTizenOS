using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Player;
using static Check;

/// <summary>
/// The demo stand-ins beyond Android's two tests (package P06): the made-up home as the design draws it (23 devices in four
/// rooms, 7 on, four scenes with their members) and its pushes, the simulated music and the consoles' inputs, the
/// player's streams, and the registry's rule with the real <see cref="DemoProvider"/>: a stand-in only where the area's
/// plugin is not ready. After RegistryChecks (it initialises the registry and leaves its plugins not ready).
/// </summary>
static class DemoChecks
{
    const int Order = 1;

    static async Task RunAsync()
    {
        await Home();
        await Music();
        await Sources();
        Media();
        Registry();
    }

    static async Task Home()
    {
        var home = DemoHome.Instance;
        var rooms = await home.Rooms();
        Eq("living,bedroom,kitchen,bath", string.Join(",", rooms.Select(r => r.Id)), "demo home: the design's rooms");
        var ids = rooms.SelectMany(r => r.EntityIds).ToList();
        Eq(23, ids.Count, "demo home: 23 devices in the rooms");
        var states = await home.States(ids);
        Eq(23, states.Count, "demo home: a state for each");
        Eq(7, states.Values.Count(HomeBoard.IsOn), "demo home: 7 of them on (HomeBoard's rule)");
        Eq(false, states["climate.klimaanlage"].Available, "demo home: the air conditioner is unreachable");
        Eq("75%", states["light.living_room"].Display, "demo home: a light's level");
        Eq("20 °C", states["climate.living_room"].Display, "demo home: the heating's temperature");
        True(rooms.All(r => r.EntityIds.All(i => r.Kind(i) == states[i].Kind)), "demo home: the rooms know their devices' kinds");
        var scenes = await home.Scenes();
        Eq(4, scenes.Count, "demo home: four scenes");
        True(scenes.All(s => s.Kind == DeviceKind.Scene && s.RoomId == "living" && s.Members.Count > 0 && s.Members.All(ids.Contains)),
            "demo home: scenes of the living room with their members");
        Eq(4, scenes.First(s => s.Id == "scene.filmabend").Members.Count, "demo home: Filmabend sets four devices");
        Eq(23 + 2 + 4, (await home.Entities()).Count, "demo home: the picker lists devices (also weather and presence) and scenes");
        Eq(Strings.T("demo.home.dev.ceiling"), home.FallbackName("light.living_room"), "demo home: a name without its state");
        Eq("x.unknown", home.FallbackName("x.unknown"), "demo home: an unknown id keeps its id");

        // Changes are pushed like Home Assistant's: the full states first, then each change a moment later.
        var seen = new List<EntityState>();
        var got = new SemaphoreSlim(0);
        using (home.Watch(new[] { "light.living_room", "cover.jalousie_wohnzimmer" }, s => { lock (seen) seen.Add(s); got.Release(); }))
        {
            for (int i = 0; i < 2; i++) True(await got.WaitAsync(3000), "demo home: first states pushed");
            await home.Turn("light.living_room", false);
            True(await got.WaitAsync(3000), "demo home: a change is pushed");
            lock (seen) Eq("0", seen.Last().Level?.ToString(), "demo home: off sets the level to 0");
            await home.Activate("scene.filmabend");
            for (int i = 0; i < 2; i++) True(await got.WaitAsync(3000), "demo home: a scene pushes its watched members");
            var now = await home.States(new[] { "light.living_room", "light.floor_lamp", "light.mood_light", "cover.jalousie_wohnzimmer" });
            Eq("25,15,30,0", string.Join(",", now.Values.Select(s => s.Level)), "demo home: Filmabend's levels");
            Eq(false, now["cover.jalousie_wohnzimmer"].Active, "demo home: the blinds closed");
        }
        await home.Turn("light.living_room", false);
        await home.Turn("light.living_room", true);
        await Task.Delay(400);
        lock (seen) Eq(5, seen.Count, "demo home: nothing pushed after the watch closed");
        Eq(60, (await home.States(new[] { "light.living_room" }))["light.living_room"].Level, "demo home: a light from 0 comes on at 60");
    }

    static async Task Music()
    {
        var m = DemoMusic.Instance;
        Eq(16, await m.Count(MusicKind.Album), "demo music: albums");
        Eq(-1, await m.Count(MusicKind.Track), "demo music: tracks are not counted");
        var np = await m.NowPlaying();
        Eq("Good Company", np?.Title, "demo music: design 08 plays Good Company");
        True(np.Playing && np.ProgressMs >= 134_000, "demo music: playing from 2:14");
        Eq("demo-room", np.DeviceId, "demo music: on the demo room");
        await m.Control(MusicControl.Next);
        Eq("Abend", (await m.NowPlaying()).Title, "demo music: next track");
        Eq(1, (await m.Queue()).Count, "demo music: one track left in the album");
        var playlist = (await m.Playlists()).First();
        var tracks = await m.Tracks(playlist);
        Eq(string.Join(",", (await m.Albums(0, 5)).Select(a => a.Title)), string.Join(",", tracks.Select(t => t.Title)),
            "demo music: Ruhige Momente is the first five albums' titles (design 52)");
        await m.Play(tracks[1]);
        var played = await m.NowPlaying();
        Eq(tracks[1].Title, played.Title, "demo music: a track of a playlist plays");
        Eq(playlist.Uri, played.ContextUri, "demo music: in its playlist");
        await m.Play((await m.Stations()).First());
        var radio = await m.NowPlaying();
        Eq(0L, radio.DurationMs, "demo music: a station is live");
        Eq(0, (await m.Queue()).Count, "demo music: no queue on a station");
        var artist = await m.Artist((await m.Albums(0, 1)).First());
        Eq("Balmorhea", artist?.Artist.Title, "demo music: an album's artist page");
        True(artist.Albums.All(a => a.Subtitle == "Balmorhea") && artist.TopTracks.Count > 0, "demo music: the artist's own albums and tracks");
    }

    static async Task Sources()
    {
        var src = DemoSources.Instance;
        Eq("HDMI1,HDMI2,HDMI3", string.Join(",", src.Sources().Select(s => s.Id)), "demo sources: the consoles' inputs");
        Eq("ps5,switch,xbox", string.Join(",", DemoGames.Consoles.Select(c => c.Id)), "demo consoles: the design's three");
        True(DemoGames.Consoles.All(c => c.SourceRef.StartsWith(src.Id + ":")), "demo consoles: on the demo inputs");
        Eq(true, await src.Signal("HDMI1"), "demo sources: the PS5 sends a picture");
        Eq(false, await src.Signal("HDMI3"), "demo sources: the Xbox is off (Kein Signal)");
        True(DemoGames.Consoles.SelectMany(c => c.Recent.Concat(c.Playing == null ? new PlayedTitle[0] : new[] { c.Playing }))
            .All(t => t.ImageUrl.StartsWith("art:")), "demo consoles: their games have pictures");
    }

    static void Media()
    {
        var device = new PlaybackDevice("check", new[] { "h264" }, new[] { "aac" }, new[] { "mp4" }, 1920, 1080);
        var movie = DemoMedia.Playback("demo:movie", device, -1, null, null, PlaybackFallback.None);
        Eq("http://127.0.0.1:8642/movie.mp4", movie.Url, "demo media: the Mac's loopback by default");
        Eq(95_000L, movie.StartMs, "demo media: the movie resumes at 1:35");
        Eq(PlayMethod.DirectPlay, movie.Method, "demo media: direct play");
        Eq(5, movie.Chapters.Count, "demo media: five chapters");
        Eq(PlayMethod.Transcode, DemoMedia.Playback("demo:movie", device, 0, 2, null, PlaybackFallback.None).Method, "demo media: the second audio track transcodes");
        Eq(PlayMethod.Transcode, DemoMedia.Playback("demo:movie", device.WithMaxBitrate(4_000_000), 0, null, null, PlaybackFallback.None).Method,
            "demo media: a lower quality transcodes");
        var e1 = DemoMedia.Playback("demo:s1e1", device, -1, null, null, PlaybackFallback.None);
        Eq("demo:s1e2", e1.Next?.Id, "demo media: the next episode");
        Eq(DemoMedia.Series, e1.SeriesId, "demo media: the episodes' series");
        Eq("demo:s1e1,demo:s1e2,demo:s1e3", string.Join(",", DemoMedia.Episodes().Select(e => e.Id)), "demo media: the season's episodes");
        Eq(1, DemoMedia.Playback("demo:fallback", device, 0, null, null, PlaybackFallback.None).AudioTracks.Count, "demo media: direct play claims a sound track");
        var remux = DemoMedia.Playback("demo:fallback", device, 0, null, null, PlaybackFallback.Remux);
        Eq(PlayMethod.DirectStream, remux.Method, "demo media: the fallback streams");
        Eq(0, remux.AudioTracks.Count, "demo media: without the claimed track");
        DemoMedia.Report(new PlaybackReport(PlaybackEvent.Stop, movie, 120_000, false));
        Eq(120_000L, DemoMedia.Playback("demo:movie", device, -1, null, null, PlaybackFallback.None).StartMs, "demo media: a stop keeps the position");
        DemoMedia.Report(new PlaybackReport(PlaybackEvent.Stop, movie, movie.DurationMs - 5_000, false));
        Eq(0L, DemoMedia.Playback("demo:movie", device, -1, null, null, PlaybackFallback.None).StartMs, "demo media: near the end counts as watched");
    }

    static void Registry()
    {
        var cfg = PluginRegistry.Config;
        var before = PluginRegistry.Demo;
        DemoProvider.Install();
        DemoProvider.Install();
        True(PluginRegistry.Demo is DemoProvider, "demo: installed (twice is once)");
        void Demo(bool on) => cfg.Patch(new Dictionary<string, object> { ["ui"] = new Dictionary<string, object> { ["demo"] = on } });
        var keepScenes = cfg.HomeScenes();
        try
        {
            // No Zuhause scenes chosen (a fresh install since 2026-11-27).
            cfg.SetHomeScenes(new List<HomeScene>());
            // ui.demo off: never a stand-in, also where nothing is ready.
            Demo(false);
            Eq("jellyfin", PluginRegistry.Media()?.Id, "demo off: the real library");
            True(PluginRegistry.Home() is IPlugin h && h.Id != "demo-home", "demo off: the real home");
            True(PluginRegistry.MusicServices().All(x => x.Id != "demo-music"), "demo off: the real music");
            Eq(null, PluginRegistry.Source("demo:HDMI1"), "demo off: no demo inputs");
            Eq(false, PluginRegistry.DemoConsoles(), "demo off: no demo consoles");

            // ui.demo on: every area whose plugin is not ready (RegistryChecks leaves none set up).
            Demo(true);
            Eq(false, PluginRegistry.Get("jellyfin").Status().Ready, "jellyfin not ready here");
            Eq("demo", PluginRegistry.Media()?.Id, "demo: the library stands in");
            Eq("demo-home", PluginRegistry.Home()?.Id, "demo: the home stands in");
            Eq(4, HomeRepo.Choice().Scenes.Count, "demo: its scene buttons while none are chosen");
            Eq("demo-tv", PluginRegistry.LiveTv()?.Id, "demo: the made-up lineup while no Swisscom TV app is there");
            Eq("live", string.Join(",", GamesRepo.LiveSources().Select(c => c.Id)), "demo: the TV box as live source");
            Eq("demo:HDMI4", GamesRepo.LiveSources().FirstOrDefault()?.SourceRef, "demo: on the stand-in TV's HDMI 4");
            Eq("demo-music", string.Join(",", PluginRegistry.MusicServices().Select(x => x.Id)), "demo: the music stands in");
            Eq("demo-music", PluginRegistry.Music()?.Id, "demo: Tizen's one music service");
            var s = PluginRegistry.Source("demo:HDMI2");
            Eq("demo", s?.plugin.Id, "demo: the consoles' inputs");
            Eq("HDMI2", s?.id, "demo: input id");
            Eq(true, PluginRegistry.DemoConsoles(), "demo: the consoles stand in");
            Eq("ps5,switch,xbox", string.Join(",", GamesRepo.Current().Select(c => c.Id)), "demo: GamesRepo's consoles (IDemoGames)");


            // A plugin that is ready keeps its area; the others stay demo.
            Eq(null, PluginRegistry.Configure("homeassistant", new Dictionary<string, object> { ["url"] = "http://127.0.0.1:13" },
                new Dictionary<string, object> { ["token"] = "fake-ha-token-demo00" }), "HA set up (closed port)");
            Eq(true, PluginRegistry.Get("homeassistant").Status().Ready, "HA ready");
            Eq("homeassistant", PluginRegistry.Home()?.Id, "demo: a ready home is never replaced");
            Eq(0, HomeRepo.Choice().Scenes.Count, "a real home: no scenes until chosen");
            Eq("demo", PluginRegistry.Media()?.Id, "demo: the library still stands in");
            Eq(null, PluginRegistry.Configure("homeassistant", new Dictionary<string, object> { ["url"] = "http://127.0.0.1:14" }, null),
                "HA token dropped again");
            Eq("demo-home", PluginRegistry.Home()?.Id, "demo: the home stands in again");
        }
        finally
        {
            Demo(false);
            cfg.SetHomeScenes(keepScenes);
            PluginRegistry.Demo = before;
        }
    }
}
