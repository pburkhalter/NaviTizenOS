using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Navi.Core;
using static Check;

/// <summary>
/// The contracts' additions of Android f542272 and the working tree's Discoverable / lastChannel: their models and the
/// "none" defaults of the *Base classes (no plugin implements them yet; wave 2).
/// </summary>
static class CapabilityDefaultsChecks
{
    sealed class Lib : MediaLibraryBase
    {
        public override string Id => "lib";
        public override string Name => "Lib";
        public override PluginStatus Status() => new PluginStatus(true, "");
        public override Task<IReadOnlyList<MediaItem>> Search(string query, int limit = 5) => Task.FromResult<IReadOnlyList<MediaItem>>(new MediaItem[0]);
    }

    static async Task RunAsync()
    {
        // The library: no login approved, no TMDB number.
        Eq(false, await new Lib().ApproveLogin("1"), "library: approves nothing by default");
        // „Profil hinzufügen“ (2026-12-05): no tile, no code way by default.
        Eq(false, new Lib().AddsAccounts, "library: adds no accounts by default");
        Eq(null, await new Lib().BeginAccountLogin(), "library: no code way by default");
        Eq(0, new FakeItem("m1", "Film").TmdbId, "library: TMDB number unknown");
        Eq("displayName,movies.view,movies.size,series.view,series.size", string.Join(",", LibraryProfilePreferences.Keys),
            "profile preferences: Android's keys");
        Eq("displayName", LibraryProfilePreferences.Name, "profile preferences: the name's key");

        // The home: no speakers, the controls do nothing.
        var home = new FakeHome(new List<string>());
        Eq(0, (await home.Speakers()).Count, "home: no speakers by default");
        await home.PlayLink("media_player.k", "https://open.spotify.com/album/x");
        await home.SpeakerControl("media_player.k", MusicControl.Pause);
        await home.Group("media_player.k", new[] { "media_player.b" });
        await home.Ungroup("media_player.b");
        var sp = new Speaker("media_player.k", null);
        Eq("|False|0", sp.Name + "|" + sp.Group + "|" + sp.Members.Count, "speaker: name never null, alone");

        // A speaker's media is a value: equal fields are equal, the state compares it, With keeps it.
        var m1 = new SpeakerMedia(true, "Song", "Artist", grouped: new[] { "a", "b" });
        var m2 = new SpeakerMedia(true, "Song", "Artist", grouped: new[] { "a", "b" });
        True(m1.Equals(m2) && m1.GetHashCode() == m2.GetHashCode(), "speaker media: a value");
        True(!m1.Equals(new SpeakerMedia(true, "Song", "Artist", grouped: new[] { "b", "a" })), "speaker media: the group's order counts");
        Eq(null, new SpeakerMedia(false).Title, "speaker media: none is null");
        var s1 = new EntityState("media_player.k", "Spielt", true, true, media: m1);
        True(s1.Equals(new EntityState("media_player.k", "Spielt", true, true, media: m2)), "state: equal with equal media");
        True(!s1.Equals(new EntityState("media_player.k", "Spielt", true, true)), "state: media counts");
        True(ReferenceEquals(m1, s1.With(level: 30).Media), "state: With keeps the media");
        Eq(null, new EntityState("light.a", "Aus", false, true).Media, "state: no media by default");

        // Live TV: the last channel unknown.
        Eq(null, await new FakeLiveTv().LastChannel(), "live tv: last channel unknown by default");

        // Music: Für dich's lists empty, nothing played last, no share link; resume plays the last track (Android's default).
        var music = new FakeMusic();
        Eq(0, (await music.RecentContexts()).Count, "music: no recent contexts by default");
        Eq(0, (await music.TopArtists()).Count, "music: no top artists by default");
        Eq(null, await music.LastPlayed(), "music: nothing played last by default");
        Eq(null, music.ShareLink("spotify:album:x"), "music: no share link by default");
        var album = new MusicItem("al", "Album", "", null, "spotify:album:al", kind: MusicKind.Album);
        var track = new MusicItem("t7", "Track", "", null, "spotify:track:t7", contextUri: "spotify:album:al");
        var last = new LastPlayed(album, track, 1700000000000L);
        Eq(0L, last.PositionMs, "last played: position unknown by default");
        await music.Resume(last);
        Eq("play t7", music.Controls.Last(), "music: resume plays the last track");

        // Discovery: what a found service carries.
        var f = new Found("Medienserver", "http://192.168.1.20:8096");
        Eq("Medienserver|http://192.168.1.20:8096|", f.Name + "|" + f.Address + "|" + f.Detail, "found: name, address, no detail");
    }
}
