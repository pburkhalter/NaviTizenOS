using System;
using System.Collections.Generic;
using Navi;
using Navi.Core;
using static Check;

/// <summary>
/// Android's MediaTextTest (the parts phase 2 added): the second lines of „Weil du … geschaut hast“ and „Nochmals
/// ansehen“ (src/Navi/Ui/Pages/MediaText.cs, linked into this project; the checks' texts are English).
/// </summary>
static class MediaTextChecks
{
    sealed class Item : MediaItem
    {
        public MediaKind kind = MediaKind.Series;
        public bool played;
        public int seasonCount, playCount, year;
        public long lastPlayedAt;
        public IReadOnlyList<string> genres = new string[0];
        public override string Id => "x";
        public override string Title => "X";
        public override MediaKind Kind => kind;
        public override bool Played => played;
        public override int SeasonCount => seasonCount;
        public override int PlayCount => playCount;
        public override int Year => year;
        public override long LastPlayedAt => lastPlayedAt;
        public override IReadOnlyList<string> Genres => genres;
        public override string Subtitle => "";
        public override string Overview => null;
        public override float Progress => 0f;
        public override int RemainingMinutes => 0;
        public override string Image(ImageKind k, int maxWidth) => null;
    }

    static long Ms(string iso) => DateTimeOffset.Parse(iso, System.Globalization.CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();

    static void Run()
    {
        // watchedAgainAndAlike
        long now = Ms("2026-11-29T12:00:00Z");
        Eq(Strings.T("media.all_seasons", 2), MediaText.WatchedLine(new Item { played = true, seasonCount = 2 }, now), "media text: a series watched whole");
        Eq(Strings.T("media.all_watched"), MediaText.WatchedLine(new Item { played = true, seasonCount = 1 }, now), "media text: one season watched");
        Eq(Strings.T("media.watched_twice"), MediaText.WatchedLine(new Item { kind = MediaKind.Movie, played = true, playCount = 2 }, now), "media text: twice");
        Eq(Strings.T("media.watched_times", 3), MediaText.WatchedLine(new Item { kind = MediaKind.Movie, played = true, playCount = 3 }, now), "media text: three times");
        var october = MediaText.WatchedLine(new Item { kind = MediaKind.Movie, played = true, playCount = 1, lastPlayedAt = Ms("2026-10-12T20:00:00Z") }, now);
        True(october.StartsWith(Strings.T("media.watched_in", "").Trim(), StringComparison.Ordinal) && october.Length > Strings.T("media.watched_in", "").Length,
            "media text: this year by month (" + october + ")");
        Eq(Strings.T("media.watched_year", 2025), MediaText.WatchedLine(new Item { kind = MediaKind.Movie, played = true, lastPlayedAt = Ms("2025-06-01T20:00:00Z") }, now),
            "media text: an earlier year");
        Eq("", MediaText.WatchedLine(new Item { kind = MediaKind.Movie, played = true }, now), "media text: not known when");
        Eq("Drama · " + Strings.T("seasons", 2), MediaText.LikeLine(new Item { seasonCount = 2, genres = new[] { "Drama" } }), "media text: a series like it");
        Eq("Drama · 2021", MediaText.LikeLine(new Item { kind = MediaKind.Movie, year = 2021, genres = new[] { "Drama" } }), "media text: a movie like it");
    }
}
