using Navi.Core;
using static Check;

/// <summary>The plugin contract: phone setup steps as JSON, the key a step sends, the defaults of the base classes.</summary>
static class PluginChecks
{
    static void Run()
    {
        var step = new PhoneStep.Input("npsso", "Paste", secret: true).ToJson();
        Eq("input", step["type"], "phone step type"); Eq(true, step["secret"], "phone step secret");
        Eq("Hello", new PhoneStep.Text("Hello").ToJson()["text"], "phone text step");
        Eq("go", PhoneStep.KeyOf(new PhoneStep.Action("go", "Go")), "phone action key");
        Eq(null, PhoneStep.KeyOf(new PhoneStep.Link("Open", "https://example.com")), "phone link has no key");
        Eq("play", MusicControl.Play.Id(), "music control id");
        Eq(MusicControl.Previous, MusicControls.Of("previous"), "music control by id");
        Eq(null, MusicControls.Of("rewind"), "unknown music control");
        var q = new MediaQuery(MediaKind.Movie, MediaSort.Added, limit: 16);
        Eq(q, new MediaQuery(MediaKind.Movie, MediaSort.Added, limit: 16, facts: new[] { MediaFact.Overview }), "media query is a value");
        Eq(60, q.With(start: 60).Start, "media query copy");
        Eq("g1", q.With(genre: "g1").Genre, "media query copy of a text");
        Eq(null, q.With(genre: "g1").With(genre: null).Genre, "media query copy back to none");
        True(!q.Equals(q.With(reversed: true)), "media query differs by a field");
        var st = new EntityState("light.a", "an", true, true, level: 40);
        Eq(st, new EntityState("light.a", "an", true, true, level: 40), "entity state is a value");
        Eq(false, st.With(active: false).Active, "entity state copy");
        Eq(40, st.With(active: false).Level, "entity state copy keeps the rest");
        var nn = new NowNext(new TvProgram("A", 1000, 2000), new TvProgram("B", 2000, 3000));
        var dev = new PlaybackDevice("tv", new[] { "h264" }, new[] { "aac" }, new[] { "mp4" }, 1920, 1080, maxStreams: 32);
        Eq(32, dev.WithMaxBitrate(8_000_000).MaxStreams, "playback device copy keeps the Tizen facts");
        Eq(null, dev.HlsVideoCodecs, "playback device: no HLS codecs = the plugin's default");
        Eq("A", nn.At(1500)?.Title, "now next: now"); Eq("B", nn.At(2500)?.Title, "now next: next"); Eq(null, nn.At(3500), "now next: over");
    }
}
