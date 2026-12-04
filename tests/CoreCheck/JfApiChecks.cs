using Navi.Core;
using Navi.Core.Plugins.Jellyfin;
using static Check;
using static JfTest;

/// <summary>Android's JfApiTest: the request paths, every parameter.</summary>
static class JfApiChecks
{
    static readonly JfApi api = new JfApi(USER);

    static Req R(string path) => new Req("GET", BASE + path);

    static void Run()
    {
        // itemsPage
        {
            var r = R(api.Items(new MediaQuery(MediaKind.Movie, MediaSort.Added, genre: "e01", favorites: true, start: 60, limit: 30)));
            Eq("/Items", r.Path, "jfapi items: path");
            var p = r.Params;
            Eq(USER, p["userId"], "jfapi items: user");
            Eq("Movie", p["includeItemTypes"], "jfapi items: type");
            Eq("true", p["recursive"], "jfapi items: recursive");
            Eq("DateCreated,SortName", p["sortBy"], "jfapi items: sortBy");
            Eq("Descending,Ascending", p["sortOrder"], "jfapi items: sortOrder");
            Eq("e01", p["genreIds"], "jfapi items: genre");
            Eq("IsFavorite", p["filters"], "jfapi items: favourites");
            Eq("false", p["collapseBoxSetItems"], "jfapi items: no collections");
            Eq("60", p["startIndex"], "jfapi items: start");
            Eq("30", p["limit"], "jfapi items: limit");
            Eq("true", p["enableTotalRecordCount"], "jfapi items: total");
            Eq("Overview", p["fields"], "jfapi items: fields");
            Eq("Primary,Backdrop,Thumb,Logo", p["enableImageTypes"], "jfapi items: images");
            Eq("1", p["imageTypeLimit"], "jfapi items: one image per type");
            Eq("true", p["enableUserData"], "jfapi items: user data");
            True(!r.Url.Contains("%2C"), "jfapi items: commas stay readable");
        }
        // itemsLeaveOutUnsetFilters
        {
            var r = R(api.Items(new MediaQuery(MediaKind.Series)));
            Eq("Series", r.Param("includeItemTypes"), "jfapi unset: type");
            Eq("SortName", r.Param("sortBy"), "jfapi unset: by name");
            foreach (var k in new[] { "genreIds", "filters", "years", "nameLessThan", "searchTerm", "ids", "isMissing" })
                Eq(null, r.Param(k), "jfapi unset: no " + k);
        }
        // sortOrders
        Eq(("SeriesDatePlayed,SortName", "Descending,Ascending"), JfApi.Sort(MediaSort.Played, MediaKind.Series), "jfapi sort: series played");
        Eq(("DatePlayed,SortName", "Descending,Ascending"), JfApi.Sort(MediaSort.Played, MediaKind.Movie), "jfapi sort: movies played");
        Eq(("CommunityRating,SortName", "Descending,Ascending"), JfApi.Sort(MediaSort.Rating, MediaKind.Movie), "jfapi sort: rating");
        Eq("PremiereDate,ProductionYear,SortName", JfApi.Sort(MediaSort.Released, MediaKind.Movie).By, "jfapi sort: released");
        // reversedOrdersKeepTheNameAsAnAscendingTieBreaker
        Eq(("SortName", "Descending"), JfApi.Sort(MediaSort.Name, MediaKind.Movie, reversed: true), "jfapi reversed: name");
        Eq(("DateCreated,SortName", "Ascending,Ascending"), JfApi.Sort(MediaSort.Added, MediaKind.Movie, reversed: true), "jfapi reversed: added");
        Eq("Ascending,Ascending,Ascending", JfApi.Sort(MediaSort.Released, MediaKind.Series, reversed: true).Order, "jfapi reversed: released");
        Eq(("CommunityRating,SortName", "Ascending,Ascending"), JfApi.Sort(MediaSort.Rating, MediaKind.Series, reversed: true), "jfapi reversed: rating");
        // overviewQueryFiltersSortsAndAsksOnlyWhatTheViewShows: the poster view of the series, Z–A, unwatched favourites of 2021.
        {
            var q = new MediaQuery(MediaKind.Series, MediaSort.Name, reversed: true, unplayed: true, favorites: true, year: 2021,
                facts: new[] { MediaFact.Seasons, MediaFact.Added }, image: ImageKind.Poster);
            var p = R(api.Items(q)).Params;
            Eq("SortName", p["sortBy"], "jfapi overview: by name");
            Eq("Descending", p["sortOrder"], "jfapi overview: Z–A");
            Eq("IsUnplayed,IsFavorite", p["filters"], "jfapi overview: filters");
            Eq("2021", p["years"], "jfapi overview: year");
            Eq("ChildCount,DateCreated", p["fields"], "jfapi overview: seasons and added");
            Eq("Primary", p["enableImageTypes"], "jfapi overview: the poster only");
            // The list view: genres for its column, the landscape picture.
            var l = R(api.Items(new MediaQuery(MediaKind.Movie, facts: new[] { MediaFact.Genres, MediaFact.Added }, image: ImageKind.Card, resumable: true))).Params;
            Eq("DateCreated,Genres", l["fields"], "jfapi list: fields");
            Eq("Primary,Backdrop,Thumb", l["enableImageTypes"], "jfapi list: card pictures");
            Eq("IsResumable", l["filters"], "jfapi list: started");
            // Nothing beyond the title: no fields at all.
            Eq(null, R(api.Items(new MediaQuery(MediaKind.Movie, facts: new MediaFact[0]))).Param("fields"), "jfapi: no fields");
        }
        // theLetterJumpCountsWhatComesBefore
        {
            var p = R(api.Items(new MediaQuery(MediaKind.Movie, nameLessThan: "h", limit: 0))).Params;
            Eq("h", p["nameLessThan"], "jfapi letter: before");
            Eq("0", p["limit"], "jfapi letter: count only");
            Eq("true", p["enableTotalRecordCount"], "jfapi letter: total");
        }
        // watchedSeriesByIdsAndTheYears
        {
            var n = R(api.WatchingSeries());
            Eq("/Shows/NextUp", n.Path, "jfapi watching: path");
            Eq("true", n.Param("enableResumable"), "jfapi watching: resumable");
            Eq("false", n.Param("enableRewatching"), "jfapi watching: no rewatching");
            Eq("100", n.Param("limit"), "jfapi watching: limit");
            // The series being watched by id; Jellyfin's own IsResumable (which no series passes) is left out.
            var p = R(api.Items(new MediaQuery(MediaKind.Series, resumable: true, unplayed: true), new[] { "b01", "b02" })).Params;
            Eq("b01,b02", p["ids"], "jfapi watching: ids");
            Eq("IsUnplayed", p["filters"], "jfapi watching: filters");
            var f = R(api.Filters(MediaKind.Series, "f02"));
            Eq("/Items/Filters", f.Path, "jfapi filters: path");
            Eq("Series", f.Param("includeItemTypes"), "jfapi filters: type");
            Eq("f02", f.Param("parentId"), "jfapi filters: library");
            Eq(USER, f.Param("userId"), "jfapi filters: user");
            Eq(null, R(api.Filters(MediaKind.Series)).Param("parentId"), "jfapi filters: the whole server");
            var v = R(api.Views());
            Eq("/UserViews", v.Path, "jfapi views: path");
            Eq(USER, v.Param("userId"), "jfapi views: user");
            Eq("false", v.Param("includeExternalContent"), "jfapi views: no external content");
            Eq("movies", Join(JfApi.CollectionTypes(MediaKind.Movie)), "jfapi collection types: movies");
            Eq("tvshows", Join(JfApi.CollectionTypes(MediaKind.Series)), "jfapi collection types: series");
            Eq("movies,tvshows", Join(JfApi.CollectionTypes(MediaKind.Other)), "jfapi collection types: both");
        }
        // genresAndTheirSample
        {
            var g = R(api.Genres(MediaKind.Series));
            Eq("/Genres", g.Path, "jfapi genres: path");
            Eq("Series", g.Param("includeItemTypes"), "jfapi genres: type");
            Eq("false", g.Param("enableImages"), "jfapi genres: no images");
            var s = R(api.GenreSample(MediaKind.Movie));
            Eq("/Items", s.Path, "jfapi sample: path");
            Eq("Backdrop", s.Param("imageTypes"), "jfapi sample: with a backdrop");
            Eq("Genres", s.Param("fields"), "jfapi sample: genres");
            Eq("Backdrop", s.Param("enableImageTypes"), "jfapi sample: backdrops only");
            Eq("false", s.Param("enableUserData"), "jfapi sample: no user data");
            Eq("200", s.Param("limit"), "jfapi sample: limit");
        }
        // detailsSeasonsEpisodes
        {
            var i = R(api.Item("a01"));
            Eq("/Items", i.Path, "jfapi item: path");
            Eq("a01", i.Param("ids"), "jfapi item: id");
            Eq("Overview,Genres,LocalTrailerCount,People,RemoteTrailers,SpecialFeatureCount,ProviderIds", i.Param("fields"), "jfapi item: fields (H2: the TMDB number)");
            Eq(null, R(api.Item("a01", fields: null)).Param("fields"), "jfapi item: no fields");
            Eq("/Items/a01/Similar", R(api.Similar("a01")).Path, "jfapi similar");
            var se = R(api.Seasons("b01"));
            Eq("/Shows/b01/Seasons", se.Path, "jfapi seasons: path");
            Eq("RecursiveItemCount", se.Param("fields"), "jfapi seasons: counts");
            Eq("true", se.Param("enableUserData"), "jfapi seasons: user data");
            Eq("Primary,Thumb,Backdrop", se.Param("enableImageTypes"), "jfapi seasons: card pictures");
            Eq("1", se.Param("imageTypeLimit"), "jfapi seasons: one of each");
            var ep = R(api.Episodes("b01", "c01"));
            Eq("/Shows/b01/Episodes", ep.Path, "jfapi episodes: path");
            Eq("c01", ep.Param("seasonId"), "jfapi episodes: season");
            Eq("false", ep.Param("isMissing"), "jfapi episodes: no missing");
            Eq(null, R(api.Episodes("b01", null)).Param("seasonId"), "jfapi episodes: whole series");
            var nx = R(api.NextEpisode("b01", "d02"));
            Eq("d02", nx.Param("startItemId"), "jfapi next episode: from");
            Eq("2", nx.Param("limit"), "jfapi next episode: two");
            var nu = R(api.NextUp("b01"));
            Eq("/Shows/NextUp", nu.Path, "jfapi next up: path");
            Eq("b01", nu.Param("seriesId"), "jfapi next up: series");
            Eq("1", nu.Param("limit"), "jfapi next up: one");
        }
        // userDataAndPlayback
        Eq($"/UserFavoriteItems/a01?userId={USER}", api.Favorite("a01"), "jfapi favourite");
        Eq($"/UserPlayedItems/a01?userId={USER}", api.Played("a01"), "jfapi played");
        Eq($"/UserItems/a01/UserData?userId={USER}", api.UserData("a01"), "jfapi user data");
        Eq($"/Items/a01/LocalTrailers?userId={USER}", api.LocalTrailers("a01"), "jfapi local trailers");
        Eq($"/Items/a01/PlaybackInfo?userId={USER}", api.PlaybackInfo("a01"), "jfapi playback info");
        Eq("/MediaSegments/a01", api.Segments("a01"), "jfapi segments");
        // itemsSearchWithTheFilters: the agents' library search, a text over movies and series, unwatched, a genre.
        {
            var p = R(api.Items(new MediaQuery(MediaKind.Other, search: "Ärger & Co", unplayed: true, genre: "e01", limit: 10))).Params;
            Eq("Ärger & Co", p["searchTerm"], "jfapi search filters: term");
            Eq("Movie,Series", p["includeItemTypes"], "jfapi search filters: both kinds");
            Eq("IsUnplayed", p["filters"], "jfapi search filters: unwatched");
            Eq("e01", p["genreIds"], "jfapi search filters: genre");
            Eq("10", p["limit"], "jfapi search filters: limit");
        }
        // playedEpisodesTheLatestFirstWithoutPictures
        {
            var r = R(api.PlayedEpisodes());
            Eq("/Items", r.Path, "jfapi played: path");
            Eq("Episode", r.Param("includeItemTypes"), "jfapi played: episodes");
            Eq("DatePlayed", r.Param("sortBy"), "jfapi played: by date");
            Eq("Descending", r.Param("sortOrder"), "jfapi played: latest first");
            Eq("200", r.Param("limit"), "jfapi played: limit");
            Eq("false", r.Param("enableImages"), "jfapi played: no images");
            Eq("true", r.Param("enableUserData"), "jfapi played: user data");
            // The fact is no field of the server's.
            Eq(null, JfApi.Fields(new[] { MediaFact.LastPlayed }), "jfapi: last played is no field");
        }
        // searchEncodesTheTerm
        {
            var r = R(api.Search("Ärger & Co", 5));
            Eq("Ärger & Co", r.Param("searchTerm"), "jfapi search: term");
            Eq("Movie,Series,Episode", r.Param("includeItemTypes"), "jfapi search: kinds");
            // Java's URLEncoder: a space is '+', the rest upper-case %XX.
            True(r.Url.Contains("searchTerm=%C3%84rger+%26+Co&"), "jfapi search: encoded as on Android");
        }
        // nextUpOfEverySeriesWithCards
        {
            var r = R(api.NextUpList(100));
            Eq("/Shows/NextUp", r.Path, "jfapi next up list: path");
            Eq("100", r.Param("limit"), "jfapi next up list: limit");
            Eq("true", r.Param("enableResumable"), "jfapi next up list: resumable");
            Eq("false", r.Param("enableRewatching"), "jfapi next up list: no rewatching");
            Eq(null, r.Param("seriesId"), "jfapi next up list: every series");
            Eq("true", r.Param("enableUserData"), "jfapi next up list: user data");
            Eq("Primary,Backdrop,Thumb,Logo", r.Param("enableImageTypes"), "jfapi next up list: card pictures");
        }
        // theNextUnairedEpisodeOfASeries
        {
            var r = R(api.Upcoming("b01"));
            Eq("/Items", r.Path, "jfapi upcoming: path");
            Eq("b01", r.Param("parentId"), "jfapi upcoming: series");
            Eq("true", r.Param("recursive"), "jfapi upcoming: recursive");
            Eq("Episode", r.Param("includeItemTypes"), "jfapi upcoming: episodes");
            Eq("true", r.Param("isUnaired"), "jfapi upcoming: unaired");
            Eq("PremiereDate,SortName", r.Param("sortBy"), "jfapi upcoming: sortBy");
            Eq("Ascending,Ascending", r.Param("sortOrder"), "jfapi upcoming: sortOrder");
            Eq("1", r.Param("limit"), "jfapi upcoming: one");
            Eq("false", r.Param("enableImages"), "jfapi upcoming: no pictures");
        }
        // newSeriesAreThoseWithNewEpisodes
        Eq(("DateLastContentAdded,SortName", "Descending,Ascending"), JfApi.Sort(MediaSort.Added, MediaKind.Series), "jfapi: new series by new episodes");
        Eq(("DateCreated,SortName", "Descending,Ascending"), JfApi.Sort(MediaSort.Added, MediaKind.Movie), "jfapi: new movies by date added");
        // phaseTwoFilters
        {
            var p = R(api.Items(new MediaQuery(MediaKind.Movie, played: true, studio: "f01", uhd: true, subtitles: true,
                audioLanguage: "ger", ageRatings: new[] { "CH-12", "CH-6" })));
            Eq("IsPlayed", p.Param("filters"), "jfapi phase 2: played");
            Eq("f01", p.Param("studioIds"), "jfapi phase 2: studio");
            Eq("true", p.Param("is4K"), "jfapi phase 2: 4K");
            Eq("true", p.Param("hasSubtitles"), "jfapi phase 2: subtitles");
            Eq("ger,deu", p.Param("audioLanguages"), "jfapi phase 2: sound language and its twin");
            Eq("eng", R(api.Items(new MediaQuery(MediaKind.Movie, audioLanguage: "eng"))).Param("audioLanguages"), "jfapi phase 2: a language without a twin");
            Eq("CH-12|CH-6", p.Param("officialRatings"), "jfapi phase 2: age ratings");
            var none = R(api.Items(new MediaQuery(MediaKind.Movie)));
            foreach (var k in new[] { "studioIds", "is4K", "hasSubtitles", "audioLanguages", "officialRatings" })
                Eq(null, none.Param(k), "jfapi phase 2: no " + k);
        }
        // phaseTwoPaths
        {
            var last = R(api.LastFinished("Episode"));
            Eq("/Items", last.Path, "jfapi last finished: path");
            Eq("IsPlayed", last.Param("filters"), "jfapi last finished: played");
            Eq("DatePlayed", last.Param("sortBy"), "jfapi last finished: sortBy");
            Eq("Descending", last.Param("sortOrder"), "jfapi last finished: sortOrder");
            Eq("1", last.Param("limit"), "jfapi last finished: one");
            var sim = R(api.SimilarCards("a01", 20));
            Eq("/Items/a01/Similar", sim.Path, "jfapi similar cards: path");
            Eq("ChildCount,Genres", sim.Param("fields"), "jfapi similar cards: fields");
            Eq(USER, sim.Param("userId"), "jfapi similar cards: user");
            Eq("/Items/p01", R(api.Person("p01")).Path, "jfapi person: path");
            var titles = R(api.PersonTitles("p01"));
            Eq("p01", titles.Param("personIds"), "jfapi person titles: person");
            Eq("Movie,Series", titles.Param("includeItemTypes"), "jfapi person titles: kinds");
            Eq("People", titles.Param("fields"), "jfapi person titles: their people");
            var c = R(api.CollectionItems("b01"));
            Eq("b01", c.Param("parentId"), "jfapi collection: parent");
            Eq("PremiereDate,ProductionYear,SortName", c.Param("sortBy"), "jfapi collection: release order");
            Eq("BoxSet", R(api.BoxSets()).Param("includeItemTypes"), "jfapi box sets: kind");
            Eq("/Items/a01/SpecialFeatures", R(api.SpecialFeatures("a01")).Path, "jfapi extras: path");
            var st = R(api.Studios(MediaKind.Series));
            Eq("/Studios", st.Path, "jfapi studios: path");
            Eq("Series", st.Param("includeItemTypes"), "jfapi studios: kind");
            Eq("ItemCounts", st.Param("fields"), "jfapi studios: counts");
            Eq("Studios", R(api.StudioSample(MediaKind.Movie)).Param("fields"), "jfapi studio sample: studios");
        }
    }
}
