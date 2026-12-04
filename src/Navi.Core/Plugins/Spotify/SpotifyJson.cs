using System.Collections.Generic;
using System.Linq;
using static Navi.Core.Strings;

namespace Navi.Core.Plugins.Spotify
{
    /// <summary>
    /// Web API objects → <see cref="MusicItem"/> (Android's SpotifyJson.kt). Fields Spotify removed for Development Mode
    /// apps in 2026 (popularity, followers, label, genres …) are never read; every other field is optional, a missing one
    /// gives a shorter line.
    /// </summary>
    public static class SpotifyJson
    {
        /// <summary>Contexts a track can be started in with an offset (the Web API allows offsets only in albums and playlists).</summary>
        public static string OffsetContext(string uri) =>
            uri != null && (uri.StartsWith("spotify:playlist:") || uri.StartsWith("spotify:album:")) ? uri : null;

        /// <summary>
        /// A full or simplified track object; [image], [large] and [album] stand in when the object has no album (the
        /// tracks of an album). A local file has no id (JSON null): "".
        /// </summary>
        public static MusicItem Track(Dictionary<string, object> t, string context, string image = null, string album = null, string large = null)
        {
            var covers = t.Obj("album").Arr("images");
            return new MusicItem(t.Str("id"), t.Str("name"), Artists(t), Images(covers) ?? image, t.Str("uri"), OffsetContext(context),
                MusicKind.Track, t.Long("duration_ms"), t.Obj("album").StrOrNull("name") ?? album,
                artistUri: FirstArtist(t), largeImageUrl: LargeImage(covers) ?? large);
        }

        /// <summary>Whether a track of a list can be played: not a local file, not an episode, not blocked in the account's market.</summary>
        public static bool Playable(Dictionary<string, object> t, bool isLocal = false) =>
            t != null && !isLocal && !t.Bool("is_local") && t.Str("type", "track") == "track" && t.Str("uri").StartsWith("spotify:track:") &&
            t.Bool("is_playable", true);

        /// <summary>Detail "2021 · 12 tracks".</summary>
        public static MusicItem Album(Dictionary<string, object> al)
        {
            var date = al.StrOrNull("release_date");
            var year = date != null && date.Length >= 4 && date.Take(4).All(char.IsDigit) ? date.Substring(0, 4) : null;
            int n = al.Int("total_tracks", -1);
            var parts = new[] { year, n >= 0 ? TracksText(n) : null }.Where(x => x != null).ToList();
            var covers = al.Arr("images");
            return new MusicItem(al.Str("id"), al.Str("name"), Artists(al), Images(covers), al.Str("uri"),
                kind: MusicKind.Album, detail: parts.Count > 0 ? string.Join(" · ", parts) : null,
                artistUri: FirstArtist(al), largeImageUrl: LargeImage(covers));
        }

        public static MusicItem Artist(Dictionary<string, object> a) =>
            new MusicItem(a.Str("id"), a.Str("name"), T("spotify.artist"), Images(a.Arr("images")), a.Str("uri"),
                kind: MusicKind.Artist, largeImageUrl: LargeImage(a.Arr("images")));

        /// <summary>
        /// Subtitle "12 tracks" when Spotify tells (own playlists), else "Playlist"; detail the owner's name. [hidden]: someone
        /// else's playlist, whose tracks Spotify does not show this app (it plays as a whole).
        /// </summary>
        public static MusicItem Playlist(Dictionary<string, object> p, bool hidden = false)
        {
            int n = (p.Obj("items") ?? p.Obj("tracks")).Int("total", -1);
            return new MusicItem(p.Str("id"), p.Str("name"), n >= 0 ? TracksText(n) : T("spotify.playlist"),
                Images(p.Arr("images")), p.Str("uri"), kind: MusicKind.Playlist,
                detail: p.Obj("owner").StrOrNull("display_name"),
                largeImageUrl: LargeImage(p.Arr("images")), tracksHidden: hidden);
        }

        /// <summary>Whether [p] belongs to someone else (not collaborative): only own and collaborative playlists show their tracks.</summary>
        public static bool Foreign(Dictionary<string, object> p, string me)
        {
            var owner = p.Obj("owner").StrOrNull("id");
            return !p.Bool("collaborative") && me != null && owner != null && owner != me;
        }

        static readonly HashSet<string> ShareTypes = new HashSet<string> { "album", "playlist", "artist", "track", "episode", "show" };
        static readonly System.Text.RegularExpressions.Regex ShareId = new System.Text.RegularExpressions.Regex(@"^[A-Za-z0-9]{1,64}\z");

        /// <summary>A Spotify uri as its open.spotify.com link (<c>spotify:user:x:playlist:ID</c> too); null for anything else (Android ccb5757).</summary>
        public static string ShareLinkOf(string uri)
        {
            var parts = (uri ?? "").Split(':');
            if (parts.Length < 3 || parts[0] != "spotify") return null;
            var type = parts[parts.Length - 2];
            var id = parts[parts.Length - 1];
            if (!ShareTypes.Contains(type) || !ShareId.IsMatch(id)) return null;
            return "https://open.spotify.com/" + type + "/" + id;
        }

        public static string TracksText(int n) => n == 1 ? T("spotify.tracks_one") : T("spotify.tracks", n);

        public static string Artists(Dictionary<string, object> o) =>
            string.Join(", ", o.Arr("artists").Objects().Select(a => a.StrOrNull("name")).Where(x => x != null));

        /// <summary>The first artist's uri (to open the artist page without asking for the track first).</summary>
        public static string FirstArtist(Dictionary<string, object> o)
        {
            var a = o.Arr("artists").FirstOrDefault() as Dictionary<string, object>;
            if (a == null) return null;
            var id = a.StrOrNull("id");
            return a.StrOrNull("uri") ?? (id != null ? "spotify:artist:" + id : null);
        }

        /// <summary>The image closest to 300 px (covers are square; Spotify sends 640, 300 and 64).</summary>
        public static string Images(List<object> a)
        {
            Dictionary<string, object> best = null;
            a.ForEachObject(im =>
            {
                int w = im.Int("width");
                if (best == null || (w >= 240 && (best.Int("width") < 240 || w < best.Int("width")))) best = im;
            });
            return best.StrOrNull("url");
        }

        /// <summary>The widest image (640 px from Spotify), null when it is the one <see cref="Images"/> picks anyway (e.g. a single cover).</summary>
        public static string LargeImage(List<object> a)
        {
            Dictionary<string, object> best = null;
            a.ForEachObject(im => { if (best == null || im.Int("width") > best.Int("width")) best = im; });
            var url = best.StrOrNull("url");
            return url != null && url != Images(a) ? url : null;
        }
    }
}
