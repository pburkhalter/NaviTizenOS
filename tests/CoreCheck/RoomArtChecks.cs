using System.Collections.Generic;
using Navi.Core;
using Navi.Core.Theming;
using static Check;

/// <summary>Zuhause (P22): Android's ThemeTest.roomArtMatchesWholeWords (the art of a room's views, RoomArt).</summary>
static class RoomArtChecks
{
    // Android's ThemeTest fixture.
    const string DesignJson = @"{
        ""tokens"": { ""margin"": 112, ""ink"": ""#1b2848"", ""canvas_width"": 1920,
                    ""colors"": { ""calm"": ""#ffffff55"", ""panel_dark"": ""#101d39cc"" }, ""radii"": { ""row"": 16 } },
        ""art"": { ""landscape"": ""designs/clear/landscape.jpg"", ""kitchen"": ""designs/clear/kitchen.jpg"",
                 ""bedroom"": ""designs/clear/bedroom.jpg"" },
        ""tile_art"": [ ""landscape"" ], ""pages"": { ""home"": ""living-room"" } }";

    public static void Run()
    {
        RoomArtMatchesWholeWords();
    }

    // ThemeTest.roomArtMatchesWholeWords
    static void RoomArtMatchesWholeWords()
    {
        var th = new Theme(O(DesignJson), 1920);
        Eq("bedroom", RoomArt.Of(th, "Schlafzimmer"), "Schlafzimmer");
        Eq("bedroom", RoomArt.Of(th, "Elternschlafzimmer"), "Elternschlafzimmer");
        Eq("kitchen", RoomArt.Of(th, "Esszimmer"), "Esszimmer");
        Eq("kitchen", RoomArt.Of(th, "Wohnküche"), "Wohnküche");
        Eq("kitchen", RoomArt.Of(th, "Kitchen"), "Kitchen");
        // Not inside a word.
        Eq("living-room", RoomArt.Of(th, "Fitness"), "Fitness");
        Eq("living-room", RoomArt.Of(th, "Büro Tessa"), "Büro Tessa");
        Eq("living-room", RoomArt.Of(th, null), "null");
        // Tizen: a room word without its art in the design falls back to the page's.
        var noKitchen = new Theme(O(DesignJson.Replace(@"""kitchen"": ""designs/clear/kitchen.jpg"",", "")), 1920);
        Eq("living-room", RoomArt.Of(noKitchen, "Küche"), "Küche without kitchen art");
    }
}
