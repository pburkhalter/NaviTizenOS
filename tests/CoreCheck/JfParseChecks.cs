using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Plugins.Jellyfin;
using static Check;
using static JfTest;

/// <summary>Android's JfParseTest: Jellyfin's answers into the contracts' models.</summary>
static class JfParseChecks
{
    static void Run()
    {
        // moviePageWithFactsAndTotal
        {
            var page = JfParse.Page(FixtureJson("items_movies.json"), BASE);
            Eq(142, page.Total, "jfparse page: total");
            Eq(2, page.Items.Count, "jfparse page: items");
            var m = (JfItem)page.Items[0];
            Eq("a0000000000000000000000000000001", m.Id, "jfparse movie: id");
            Eq("Das Leuchtfeuer", m.Title, "jfparse movie: title");
            Eq(MediaKind.Movie, m.Kind, "jfparse movie: kind");
            Eq(2021, m.Year, "jfparse movie: year");
            Eq(156, m.RuntimeMinutes, "jfparse movie: runtime");
            Eq(117, m.RemainingMinutes, "jfparse movie: remaining");
            Near(0.25, m.Progress, 0.0001, "jfparse movie: progress");
            True(m.Favorite, "jfparse movie: favourite");
            True(!m.Played, "jfparse movie: not played");
            Eq("2021", m.Subtitle, "jfparse movie: subtitle");
            Eq(23_400_000_000L, m.PositionTicks, "jfparse movie: position");
            Eq(Ms("2026-11-23T20:15:00.123Z"), m.LastPlayedAt, "jfparse movie: last played");
            var n = page.Items[1];
            True(n.Played, "jfparse second: played");
            Eq(0L, n.LastPlayedAt, "jfparse second: never played date");
            Eq(null, n.Overview, "jfparse second: no overview");
            Eq(0f, n.Progress, "jfparse second: no progress");
        }
        // imagesAskTheServerToScale
        {
            var m = JfParse.Page(FixtureJson("items_movies.json"), BASE).Items[0];
            Eq($"{BASE}/Items/a0000000000000000000000000000001/Images/Backdrop?maxWidth=1280&quality=85&tag=b0001", m.Image(ImageKind.Backdrop, 1280), "jfparse image: backdrop");
            Eq($"{BASE}/Items/a0000000000000000000000000000001/Images/Thumb?maxWidth=400&quality=85&tag=t0001", m.Image(ImageKind.Card, 400), "jfparse image: card");
            Eq($"{BASE}/Items/a0000000000000000000000000000001/Images/Logo?maxWidth=500&quality=90&tag=l0001", m.Image(ImageKind.Logo, 500), "jfparse image: logo");
            Eq($"{BASE}/Items/a0000000000000000000000000000001/Images/Primary?maxWidth=300&quality=85&tag=p0001", m.Image(ImageKind.Poster, 300), "jfparse image: poster");
            // No backdrop: the primary image stands in; no logo: none.
            var n = JfParse.Page(FixtureJson("items_movies.json"), BASE).Items[1];
            Eq($"{BASE}/Items/a0000000000000000000000000000002/Images/Primary?maxWidth=800&quality=85&tag=p0002", n.Image(ImageKind.Backdrop, 800), "jfparse image: primary as backdrop");
            Eq(null, n.Image(ImageKind.Logo, 500), "jfparse image: no logo");
        }
        // episodesCarrySeriesFactsAndParentImages
        {
            var eps = JfParse.Items(Fixture("episodes.json"), BASE);
            Eq(3, eps.Count, "jfparse episodes: count");
            var e = eps[1];
            Eq(MediaKind.Episode, e.Kind, "jfparse episode: kind");
            Eq("Hafenstadt", e.Title, "jfparse episode: title is the series");
            Eq("Nebelhorn", e.Name, "jfparse episode: name");
            Eq("b0000000000000000000000000000001", e.SeriesId, "jfparse episode: series id");
            Eq("Hafenstadt", e.SeriesName, "jfparse episode: series name");
            Eq("c0000000000000000000000000000001", e.SeasonId, "jfparse episode: season id");
            Eq(1, e.SeasonNumber, "jfparse episode: season");
            Eq(2, e.EpisodeNumber, "jfparse episode: episode");
            Eq(51, e.RuntimeMinutes, "jfparse episode: runtime");
            Eq(30, e.RemainingMinutes, "jfparse episode: remaining");
            Eq("S1 · E2 · Nebelhorn", e.Subtitle, "jfparse episode: subtitle");
            Eq($"{BASE}/Items/d0000000000000000000000000000102/Images/Primary?maxWidth=400&quality=85&tag=ep102", e.Image(ImageKind.Card, 400), "jfparse episode: still");
            Eq($"{BASE}/Items/b0000000000000000000000000000001/Images/Backdrop?maxWidth=1920&quality=85&tag=sb1", e.Image(ImageKind.Backdrop, 1920), "jfparse episode: series backdrop");
            Eq($"{BASE}/Items/b0000000000000000000000000000001/Images/Primary?maxWidth=300&quality=85&tag=sp1", e.Image(ImageKind.Poster, 300), "jfparse episode: series poster");
            Eq($"{BASE}/Items/b0000000000000000000000000000001/Images/Logo?maxWidth=500&quality=90&tag=sl1", e.Image(ImageKind.Logo, 500), "jfparse episode: series logo");
            // An episode without a still: the series' thumb.
            Eq($"{BASE}/Items/b0000000000000000000000000000001/Images/Thumb?maxWidth=400&quality=85&tag=st1", eps[2].Image(ImageKind.Card, 400), "jfparse episode: series thumb");
            True(eps[0].Played, "jfparse episode: played");
        }
        // bareArrayFromLatest
        Eq(2, JfParse.Items(Navi.Core.Json.Write(FixtureJson("items_movies.json")["Items"]), BASE).Count, "jfparse: a bare array");
        // genresGetDistinctPictures
        {
            var g = JfParse.Genres(FixtureJson("genres.json"), FixtureJson("genre_sample.json"), BASE, 640);
            Eq("Abenteuer,Drama,Komödie,Western", Join(g.Select(x => x.Name)), "jfparse genres: names");
            Eq("e0000000000000000000000000000003", g[0].Id, "jfparse genres: id");
            Eq($"{BASE}/Items/a0000000000000000000000000000001/Images/Backdrop?maxWidth=640&quality=85&tag=b0001", g[0].Image, "jfparse genres: first picture");
            // Drama's best item is already Abenteuer's picture: the next one.
            Eq($"{BASE}/Items/a0000000000000000000000000000003/Images/Backdrop?maxWidth=640&quality=85&tag=b0003", g[1].Image, "jfparse genres: distinct picture");
            True(g[2].Image.Contains("a0000000000000000000000000000004"), "jfparse genres: third picture");
            Eq(null, g[3].Image, "jfparse genres: none");
        }
        // movieDetails
        {
            var o = FixtureJson("details_movie.json").Objs("Items")[0];
            var similar = JfParse.Items(Fixture("similar.json"), BASE);
            var d = JfParse.Details(o, similar, new Season[0], BASE);
            Eq("Das Leuchtfeuer", d.Item.Title, "jfparse details: title");
            Eq("Drama,Abenteuer", Join(d.Genres), "jfparse details: genres");
            Eq(2, d.Similar.Count, "jfparse details: similar");
            Eq(0, d.Seasons.Count, "jfparse details: no seasons");
            True(d.Item.Favorite, "jfparse details: favourite");
        }
        // seasons
        {
            var s = JfParse.Seasons(FixtureJson("seasons.json"), "b0000000000000000000000000000001", BASE);
            Eq(3, s.Count, "jfparse seasons: count");
            Eq(1, s[0].Number, "jfparse seasons: number");
            Eq("Staffel 1", s[0].Title, "jfparse seasons: title");
            Eq("b0000000000000000000000000000001", s[1].SeriesId, "jfparse seasons: series");
            // The episodes without the missing ones and the unwatched; without RecursiveItemCount the children stand in.
            Eq(8, s[0].EpisodeCount, "jfparse seasons: episodes");
            Eq(3, s[0].UnplayedCount, "jfparse seasons: unwatched");
            Eq(6, s[1].EpisodeCount, "jfparse seasons: children stand in");
            Eq(0, s[1].UnplayedCount, "jfparse seasons: none unwatched");
            True(s[1].Played, "jfparse seasons: all watched");
            // Card pictures: the season's thumb, else its poster, else the series' backdrop.
            Eq($"{BASE}/Items/c0000000000000000000000000000001/Images/Thumb?maxWidth=640&quality=85&tag=t1", s[0].Image, "jfparse seasons: thumb");
            Eq($"{BASE}/Items/c0000000000000000000000000000002/Images/Primary?maxWidth=640&quality=85&tag=p2", s[1].Image, "jfparse seasons: poster");
            Eq($"{BASE}/Items/b0000000000000000000000000000001/Images/Backdrop?maxWidth=640&quality=85&tag=sb1", s[2].Image, "jfparse seasons: series backdrop");
        }
        // seriesFacts
        {
            var o = FixtureJson("details_series.json").Objs("Items")[0];
            var i = JfItem.From(o, BASE);
            Eq("FSK-16", i.AgeRating, "jfparse series: age rating");
            Eq(SeriesStatus.Continuing, i.Status, "jfparse series: status");
            // A running series has no last year, even with an EndDate (Jellyfin keeps its latest episode there).
            Eq(0, i.EndYear, "jfparse series: no end year while running");
            Eq(0, i.TrailerCount, "jfparse series: no trailers");
            var ended = Rt(o);
            ended["Status"] = "Ended";
            ended["EndDate"] = "2024-05-02T00:00:00.0000000Z";
            ended["LocalTrailerCount"] = 2;
            var e = JfItem.From(Rt(ended), BASE);
            Eq(SeriesStatus.Ended, e.Status, "jfparse series: ended");
            Eq(2024, e.EndYear, "jfparse series: end year");
            Eq(2, e.TrailerCount, "jfparse series: trailers");
        }
        // resumePositionAndPremiere
        {
            var o = Rt(new Dictionary<string, object>
            {
                ["Id"] = "a01", ["Name"] = "Film", ["Type"] = "Movie", ["RunTimeTicks"] = 60L * 60_000 * 10_000,
                ["PremiereDate"] = "2026-12-02T23:00:00.0000000Z",
                ["UserData"] = new Dictionary<string, object> { ["PlaybackPositionTicks"] = 2_350_000_000L * 10 },
            });
            var i = JfItem.From(o, BASE);
            Eq(2_350_000L, i.PositionMs, "jfparse: resume position");
            Eq(Ms("2026-12-02T23:00:00Z"), i.PremiereAt, "jfparse: premiere");
        }
        // overviewCardsCarryCountsRatingAddedAndGenres
        {
            var page = JfParse.Page(FixtureJson("items_series_cards.json"), BASE);
            Eq(22, page.Total, "jfparse cards: total");
            var a = page.Items[0];
            Eq(MediaKind.Series, a.Kind, "jfparse cards: kind");
            Eq(3, a.SeasonCount, "jfparse cards: seasons");
            Eq(6, a.UnplayedCount, "jfparse cards: unwatched");
            Near(8.1, a.Rating, 0.0001, "jfparse cards: rating");
            Near(0.4, a.Progress, 0.0001, "jfparse cards: progress");
            Eq(Ms("2026-11-20T14:33:12.1234567Z"), a.AddedAt, "jfparse cards: added");
            Eq("Drama,Krimi", Join(a.Genres), "jfparse cards: genres");
            // No rating, a date that does not parse, no genres: unknown.
            var b = page.Items[1];
            Eq(0f, b.Rating, "jfparse cards: no rating");
            Eq(0L, b.AddedAt, "jfparse cards: no date");
            Eq(0, b.Genres.Count, "jfparse cards: no genres");
            True(b.Played, "jfparse cards: played");
            True(b.Favorite, "jfparse cards: favourite");
            Eq(1, b.SeasonCount, "jfparse cards: one season");
        }
        // yearsNewestFirstWithoutDuplicates
        Eq("2024,2021,2019", Join(JfParse.Years(FixtureJson("filters_legacy.json"))), "jfparse years");
        Eq(0, JfParse.Years(O("{}")).Count, "jfparse years: none");
        // Several libraries' answers merged.
        Eq("2025,2024,2021,2019", Join(JfParse.Years(FixtureJson("filters_legacy.json"), O(@"{""Years"":[2025,2021]}"))), "jfparse years: merged");
        // librariesOfAKind
        {
            var views = FixtureJson("views.json");
            Eq("f0000000000000000000000000000001,f0000000000000000000000000000004", Join(JfParse.Libraries(views, new[] { "movies" })), "jfparse libraries: movies");
            Eq("f0000000000000000000000000000002", Join(JfParse.Libraries(views, new[] { "tvshows" })), "jfparse libraries: shows");
            Eq(3, JfParse.Libraries(views, new[] { "movies", "tvshows" }).Count, "jfparse libraries: both");
            Eq(0, JfParse.Libraries(FixtureJson("empty.json"), new[] { "movies" }).Count, "jfparse libraries: none");
        }
        // segmentsSortedWithoutUnknown
        {
            var s = JfParse.Segments(FixtureJson("segments.json"));
            Eq("intro,outro", Join(s.Select(x => x.Kind)), "jfparse segments: kinds");
            Eq(1_200L, s[0].StartMs, "jfparse segments: intro start");
            Eq(91_200L, s[0].EndMs, "jfparse segments: intro end");
            Eq(2_900_000L, s[1].StartMs, "jfparse segments: outro start");
            Eq(3_060_000L, s[1].EndMs, "jfparse segments: outro end");
        }
        // Tizen: ISO times as Java's Instant reads them (fractions beyond ms cut, an offset applied, anything else 0).
        Eq(Ms("2026-11-20T14:33:12.123Z"), JfItem.Instant("2026-11-20T14:33:12.1234567Z"), "jfparse instant: 7 digits");
        Eq(Ms("2026-11-20T13:33:12Z"), JfItem.Instant("2026-11-20T14:33:12+01:00"), "jfparse instant: offset");
        Eq(0L, JfItem.Instant("2026-11-20"), "jfparse instant: a date alone");
        Eq(0L, JfItem.Instant("2026-13-40T00:00:00Z"), "jfparse instant: no such day");
        // peopleTrailersAndPlayCount
        {
            var o = O(@"{""Id"":""a01"",""Name"":""Film"",""Type"":""Movie"",""UserData"":{""PlayCount"":2,""Played"":true},
                ""People"":[{""Id"":""p01"",""Name"":""Lena Varga"",""Role"":""Mara Venn"",""Type"":""Actor"",""PrimaryImageTag"":""pt""},
                    {""Id"":""p02"",""Name"":""Ida Kessler"",""Type"":""Director""},{""Name"":""Ohne Id"",""Type"":""Actor""}],
                ""RemoteTrailers"":[{""Url"":""https://www.youtube.com/watch?v=x""},{""Url"":""http://insecure.test/t""}]}");
            var d = JfParse.Details(o, new MediaItem[0], new Season[0], BASE);
            Eq(2, d.Item.PlayCount, "jfparse: play count");
            Eq("Lena Varga,Ida Kessler", Join(d.People.Select(x => x.Name)), "jfparse people: with an id");
            Eq("Mara Venn", d.People[0].Role, "jfparse people: role");
            Eq(PersonKind.Actor, d.People[0].Kind, "jfparse people: actor");
            Eq(PersonKind.Director, d.People[1].Kind, "jfparse people: director");
            Eq(BASE + "/Items/p01/Images/Primary?maxWidth=320&quality=85&tag=pt", d.People[0].Image, "jfparse people: portrait");
            Eq(null, d.People[1].Image, "jfparse people: no portrait");
            Eq("https://www.youtube.com/watch?v=x", Join(d.TrailerUrls), "jfparse: https trailers only");
        }
        // aPersonsPage
        {
            var o = O(@"{""Id"":""p01"",""Name"":""Lena Varga"",""Overview"":""Vom Theater."",""PremiereDate"":""1988-03-02T00:00:00.0000000Z"",
                ""ProductionLocations"":[""Bern""],""ImageTags"":{""Primary"":""pt""}}");
            var title = JfItem.From(O(@"{""Id"":""s01"",""Name"":""Aurora"",""Type"":""Series"",
                ""People"":[{""Id"":""p01"",""Name"":""Lena Varga"",""Role"":""Mara Venn"",""Type"":""Actor""}]}"), BASE);
            var p = JfParse.Person(o, new List<JfItem> { title }, BASE, null);
            Eq("Lena Varga", p.Person.Name, "jfparse person: name");
            Eq("Vom Theater.", p.Overview, "jfparse person: biography");
            Eq(Ms("1988-03-02T00:00:00Z"), p.Born, "jfparse person: born");
            Eq("Bern", p.BirthPlace, "jfparse person: where");
            Eq("s01=Mara Venn", Join(p.Roles.Select(kv => kv.Key + "=" + kv.Value)), "jfparse person: roles per title");
            True(p.Person.Image.Contains("/Items/p01/Images/Primary"), "jfparse person: portrait");
        }
        // studiosByCountWithStills
        {
            var list = O(@"{""Items"":[{""Id"":""f01"",""Name"":""Alpenfilm"",""MovieCount"":2},{""Id"":""f02"",""Name"":""Studio Seeland"",""MovieCount"":5},
                {""Id"":""f03"",""Name"":""Leer"",""MovieCount"":0}]}");
            var sample = O(@"{""Items"":[{""Id"":""a01"",""BackdropImageTags"":[""b1""],""Studios"":[{""Id"":""f02""}]},
                {""Id"":""a02"",""BackdropImageTags"":[],""Studios"":[{""Id"":""f01""}]}]}");
            var s = JfParse.Studios(list, sample, MediaKind.Movie, BASE, 160);
            Eq("Studio Seeland,Alpenfilm", Join(s.Select(x => x.Name)), "jfparse studios: by count, none without titles");
            Eq(5, s[0].Count, "jfparse studios: count");
            Eq(BASE + "/Items/a01/Images/Backdrop?maxWidth=160&quality=80&tag=b1", Join(s[0].Images), "jfparse studios: stills");
            Eq(0, s[1].Images.Count, "jfparse studios: no stills");
        }
        // ratingsMergedPerLibrary
        Eq("CH-12,NR,TV-MA", Join(JfParse.Ratings(O(@"{""OfficialRatings"":[""CH-12"",""NR""]}"), O(@"{""OfficialRatings"":[""CH-12"",""TV-MA""]}"))),
            "jfparse ratings: merged");
    }
}
