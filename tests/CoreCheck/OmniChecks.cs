using Navi.Core;
using Navi.Core.Content;
using static Check;

/// <summary>
/// Omni's content between the service and the UI (Android 96f3733's OmniContent: here one JSON argument of the UI's
/// command "omni"): a video and a music item come back as they went; anything else is none. The pending one is taken once.
/// </summary>
static class OmniChecks
{
    static void Run()
    {
        var v = OmniContent.Parse(new OmniContent.Video("m1", "e7", "Echoes").ToJson()) as OmniContent.Video;
        True(v != null && v.ItemId == "m1" && v.EpisodeId == "e7" && v.Title == "Echoes", "omni: a video round trip");
        var v2 = OmniContent.Parse(new OmniContent.Video("m1", null, "Echoes").ToJson()) as OmniContent.Video;
        Eq(null, v2?.EpisodeId, "omni: a film has no episode");
        var item = new MusicItem("t1", "Self Control", "Frank Ocean", "https://img.invalid/c.jpg", "spotify:track:1", "spotify:album:2",
            MusicKind.Track, 249_000, detail: "Blonde", artistUri: "spotify:artist:3", largeImageUrl: "https://img.invalid/l.jpg");
        var a = OmniContent.Parse(new OmniContent.Audio("spotify", item, true).ToJson()) as OmniContent.Audio;
        True(a != null && a.ServiceId == "spotify" && a.Play, "omni: music with its service and play");
        var i = a?.Item;
        True(i != null && i.Id == "t1" && i.Title == "Self Control" && i.Subtitle == "Frank Ocean" && i.Uri == "spotify:track:1"
            && i.ContextUri == "spotify:album:2" && i.Kind == MusicKind.Track && i.DurationMs == 249_000 && i.Detail == "Blonde"
            && i.ArtistUri == "spotify:artist:3" && i.LargeImageUrl == "https://img.invalid/l.jpg" && i.ImageUrl == "https://img.invalid/c.jpg",
            "omni: the music item's fields come back");
        var album = OmniContent.Parse(new OmniContent.Audio("spotify", new MusicItem("a1", "Blonde", "", null, "u", kind: MusicKind.Album), false).ToJson())
            as OmniContent.Audio;
        True(album != null && !album.Play && album.Item.Kind == MusicKind.Album && album.Item.ImageUrl == null, "omni: an album without a picture, shown");
        foreach (var bad in new[] { null, "", "x", "[]", "{\"kind\":\"game\"}", "{\"kind\":\"video\"}", "{\"kind\":\"audio\",\"service\":\"s\"}" })
            Eq(null, OmniContent.Parse(bad), "omni: none from " + (bad ?? "null"));
        Omni.Pending = v;
        True(ReferenceEquals(v, Omni.Take()) && Omni.Take() == null, "omni: the pending content is taken once");
    }
}
