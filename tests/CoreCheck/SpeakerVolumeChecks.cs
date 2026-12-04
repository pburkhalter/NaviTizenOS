using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Content;
using static Check;

/// <summary>
/// Android's SpeakerVolumeTest (37f2404): volume steps of 5, a group's quietest member, who plays; then Tizen's checks of
/// <see cref="ActiveOutputs"/> (Android tests it through its pages) and the demo's speakers and Für dich (nothing makes a
/// sound: the demo home only changes its own state).
/// </summary>
static class SpeakerVolumeChecks
{
    /// <summary>After every check that reads the demo's music as it starts (DemoChecks, the repositories', Start's cards).</summary>
    const int Order = 3;

    static EntityState St(string id, int? level, bool playing = false, params string[] grouped) =>
        new EntityState(id, "", active: playing, available: true, level: level, kind: DeviceKind.Media, media: new SpeakerMedia(playing, grouped: grouped));

    static readonly Speaker Living = new Speaker("media_player.a", "Wohnzimmer");
    static readonly Speaker Office = new Speaker("media_player.b", "Büro");
    static readonly Speaker Bedroom = new Speaker("media_player.c", "Schlafzimmer");
    static readonly Speaker Flat = new Speaker("media_player.flat", "Wohnung", group: true, members: new[] { Living.Id, Office.Id, Bedroom.Id });

    static Dictionary<string, EntityState> Map(params EntityState[] s) => s.ToDictionary(x => x.Id);

    static async Task RunAsync()
    {
        StepsSnapToMultiplesOfFive();
        AGroupShowsItsQuietestMemberAndPlaysWhenAnyDoes();
        ASpeakerAloneOrTogether();
        TheActiveOutput();
        await TheDemoSpeakers();
        await TheDemoForYou();
    }

    static void StepsSnapToMultiplesOfFive()
    {
        // From an odd value to the next multiple of 5 that way; from a multiple of 5 by 5; the ends stay.
        foreach (var (from, up, to) in new[] { (1, true, 5), (1, false, 0), (7, true, 10), (7, false, 5), (10, true, 15), (10, false, 5),
            (0, true, 5), (0, false, 0), (100, true, 100), (98, true, 100), (98, false, 95) })
            Eq(to, SpeakerVolume.Step(from, up), "speaker volume: " + from + (up ? " up" : " down"));
    }

    static void AGroupShowsItsQuietestMemberAndPlaysWhenAnyDoes()
    {
        var states = Map(St(Living.Id, 5), St(Office.Id, 1, playing: true), St(Bedroom.Id, 5), St(Flat.Id, 30));
        var ids = SpeakerVolume.Members(Flat, states);
        Eq(string.Join(",", Flat.Members), string.Join(",", ids), "speaker volume: a group stands for its members");
        Eq(1, SpeakerVolume.Of(ids, states), "speaker volume: a group shows its quietest member");
        True(SpeakerVolume.Playing(Flat, states), "speaker volume: a group plays when any member does");
        Eq(Office.Id, SpeakerVolume.State(Flat, states)?.Id, "speaker volume: the member that plays stands for the group");
        // Its next step: every member to 5 (1 → 5), then 10.
        Eq(5, SpeakerVolume.Step(SpeakerVolume.Of(ids, states).Value, true), "speaker volume: the group's next step");
        True(!SpeakerVolume.Playing(Flat, Map(St(Living.Id, 5))), "speaker volume: a group without a playing member");
        Eq(null, SpeakerVolume.Of(new[] { "media_player.x" }, states), "speaker volume: none known");
    }

    static void ASpeakerAloneOrTogether()
    {
        var states = Map(St(Living.Id, 20, true, Living.Id, Bedroom.Id), St(Bedroom.Id, 10));
        Eq(Living.Id, string.Join(",", SpeakerVolume.Members(Living, states)), "speaker volume: alone");
        Eq(Living.Id + "," + Bedroom.Id, string.Join(",", SpeakerVolume.Members(Living, states, together: true)), "speaker volume: together");
        Eq(10, SpeakerVolume.Of(SpeakerVolume.Members(Living, states, together: true), states), "speaker volume: together the quietest");
        Eq(Office.Id, string.Join(",", SpeakerVolume.Members(Office, states, together: true)), "speaker volume: unknown alone");
    }

    static void TheActiveOutput()
    {
        var speakers = new[] { Living, Office, Bedroom, Flat };
        var src = MusicRepo.Entry(DemoMusic.Instance, new MusicItem("x", "x", "", null, "x")).Service;
        MusicNow Now(bool playing) => new MusicNow(src, new NowPlaying("Lied", "Jemand", null, playing, 0, 1000, null, null, 30), 0);
        // The service plays: it wins.
        var states = Map(St(Living.Id, 20, true), St(Office.Id, 10));
        True(ActiveOutputs.Pick(Now(true), speakers, states, null) is ActiveOutput.ServiceOutput, "active output: the service that plays");
        Eq("Navi", ActiveOutputs.Name(ActiveOutputs.Pick(Now(true), speakers, states, null), speakers), "active output: Navi without a device");
        Eq(30, ActiveOutputs.Volume(ActiveOutputs.Pick(Now(true), speakers, states, null), states), "active output: the device's volume");
        // Paused: a speaker that plays, alone before its group.
        var o = ActiveOutputs.Pick(Now(false), speakers, states, null) as ActiveOutput.HomeOutput;
        Eq(Living.Id, o?.Speaker.Id, "active output: a speaker that plays, before the group");
        Eq("Wohnzimmer", ActiveOutputs.Name(o, speakers), "active output: its name");
        // Where Navi sent music comes first.
        var both = Map(St(Living.Id, 20, true), St(Office.Id, 10, true));
        Eq(Office.Id, (ActiveOutputs.Pick(null, speakers, both, Office.Id) as ActiveOutput.HomeOutput)?.Speaker.Id, "active output: sent to first");
        // Sonos playing together: the home's group of exactly them, else „Wohnzimmer + 1“.
        var together = Map(St(Living.Id, 20, true, Living.Id, Bedroom.Id), St(Bedroom.Id, 15, true, Living.Id, Bedroom.Id));
        var t = ActiveOutputs.Pick(null, speakers, together, null);
        Eq(T2("music.speaker_and", "Wohnzimmer", 1), ActiveOutputs.Name(t, speakers), "active output: two together");
        Eq(15, ActiveOutputs.Volume(t, together), "active output: together the quietest");
        Eq(T2("music.output.speakers", T2("music.speaker_and", "Wohnzimmer", 1), 2), ActiveOutputs.RoomLine(t, speakers), "active output: the room line");
        var all = Map(St(Living.Id, 20, true, Living.Id, Office.Id, Bedroom.Id), St(Office.Id, 25, true), St(Bedroom.Id, 15, true));
        Eq("Wohnung", ActiveOutputs.Name(ActiveOutputs.Pick(null, speakers, all, null), speakers), "active output: the home's group of exactly them");
        // Nothing plays and no service: nothing.
        Eq(null, ActiveOutputs.Pick(null, speakers, Map(St(Living.Id, 20)), null), "active output: nothing");
        // A speaker's position runs on with the clock while it plays, within its length.
        var md = new EntityState(Living.Id, "", true, true, kind: DeviceKind.Media, media: new SpeakerMedia(true, positionMs: 10_000, durationMs: 20_000, at: 1_000));
        var h = new ActiveOutput.HomeOutput(Living, md, new[] { Living.Id });
        Eq((15_000L, 20_000L), ActiveOutputs.HomePosition(h, 6_000), "active output: position runs on");
        Eq((20_000L, 20_000L), ActiveOutputs.HomePosition(h, 60_000), "active output: within its length");
    }

    static string T2(string key, params object[] args) => Strings.T(key, args);

    static async Task TheDemoSpeakers()
    {
        var home = DemoHome.Instance;
        var list = await home.Speakers();
        Eq("media_player.speaker_living,media_player.speaker_kitchen,media_player.speaker_bedroom,media_player.speakers_all",
            string.Join(",", list.Select(s => s.Id)), "demo speakers: three rooms and their group");
        True(list.Last().Group && list.Last().Members.Count == 3, "demo speakers: the group of all three");
        var ids = list.Select(s => s.Id).ToList();
        var st = await home.States(ids);
        True(st["media_player.speaker_kitchen"].Media.Playing, "demo speakers: the kitchen plays a guest's song");
        Eq("Sommerwind", st["media_player.speaker_kitchen"].Media.Title, "demo speakers: the guest's song");
        Eq(null, st["media_player.speakers_all"].Media.Title, "demo speakers: a group shows what its first member plays");
        var seen = new List<EntityState>();
        var got = new SemaphoreSlim(0);
        using (home.Watch(ids, s => { lock (seen) seen.Add(s); got.Release(); }))
        {
            for (int i = 0; i < ids.Count; i++) True(await got.WaitAsync(3000), "demo speakers: the first states");
            var link = DemoMusic.Instance.ShareLink("demo:album:1");
            True(link.StartsWith("https://demo.example.com/"), "demo speakers: a made-up link, never a real service");
            await home.PlayLink("media_player.speakers_all", link);
            for (int i = 0; i < ids.Count; i++) True(await got.WaitAsync(3000), "demo speakers: a link plays and is pushed");
            var now = await home.States(ids);
            var title = DemoMusic.Describe(link)?.title;
            True(title != null, "demo speakers: the demo knows its link");
            True(ids.Take(3).All(id => now[id].Media.Playing && now[id].Media.Title == title), "demo speakers: the group's members all play it");
            Eq(3, now["media_player.speaker_living"].Media.Grouped.Count, "demo speakers: together");
            await home.SetLevel("media_player.speakers_all", 25);
            var vol = await home.States(ids);
            Eq("25,25,25", string.Join(",", ids.Take(3).Select(id => vol[id].Level)), "demo speakers: a group's volume sets every member");
            await home.SpeakerControl("media_player.speakers_all", MusicControl.Pause);
            True(!(await home.States(ids))["media_player.speaker_living"].Media.Playing, "demo speakers: paused");
            await home.Ungroup("media_player.speaker_bedroom");
            var after = await home.States(ids);
            Eq(0, after["media_player.speaker_bedroom"].Media.Grouped.Count, "demo speakers: the bedroom alone");
            Eq(2, after["media_player.speaker_living"].Media.Grouped.Count, "demo speakers: the others stay together");
            await home.Group("media_player.speaker_living", new[] { "media_player.speaker_bedroom" });
            Eq(3, (await home.States(ids))["media_player.speaker_bedroom"].Media.Grouped.Count, "demo speakers: joined again");
        }
        Eq(null, DemoMusic.Describe("https://open.spotify.com/album/x"), "demo speakers: a real link is nothing to the demo");
    }

    static async Task TheDemoForYou()
    {
        var m = DemoMusic.Instance;
        var recent = await m.RecentContexts(20);
        Eq(10, recent.Count, "demo für dich: ten containers");
        Eq("Waldlicht", recent[0].Title, "demo für dich: Waldlicht first");
        Eq(Strings.T("demo.music.album_line", "Lena Merten"), recent[0].Subtitle, "demo für dich: an album's line");
        Eq(MusicKind.Artist, recent[2].Kind, "demo für dich: an artist among them");
        Eq(3, (await m.RecentContexts(3)).Count, "demo für dich: limit");
        Eq(5, (await m.TopArtists(5)).Count, "demo für dich: top artists");
        var last = await m.LastPlayed();
        Eq(134_000L, last.PositionMs, "demo für dich: stopped at 2:14");
        Eq("demo:album:1", last.Context.Uri, "demo für dich: Waldlicht");
        await m.Resume(last, null);
        var np = await m.NowPlaying();
        True(np.Playing && np.ProgressMs >= 134_000 && np.ContextUri == "demo:album:1", "demo für dich: resumed where it stopped");
        Eq("demo-navi,demo-phone", string.Join(",", (await m.Devices()).Select(d => d.Id)), "demo für dich: devices Navi and a phone");
        await m.SetVolume(55);
        Eq(55, (await m.NowPlaying()).Volume, "demo für dich: the volume is kept");
        await m.Transfer("demo-phone");
        Eq("demo-phone", (await m.NowPlaying()).DeviceId, "demo für dich: moved to the phone");
        await m.Transfer("demo-navi");
        await m.SetVolume(40);
    }
}
