using System;
using System.Collections.Generic;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// Musik in the design (Android's ui/pages/Music.kt; docs/design.md; design views 03 Alben, 04 Interpreten,
    /// 25 Playlists, 26 Radio, 27/28 all, 13 album, 52 playlist, 14 artist, 08/38/44/53 player): the library (tabs for what
    /// some service offers, a service switch when more than one is ready), grids, track lists, the artist page and the
    /// full-screen player (<see cref="MusicPlayerPage"/>). Data only through <see cref="MusicRepo"/>; ▷ plays on the
    /// service's device and opens the player.
    /// </summary>
    sealed class MusicScreen : StackScreen
    {
        readonly MusicLibraryPage library;

        public MusicScreen(IPageHost host, Theme th) : base(host, th)
        {
            library = new MusicLibraryPage(this);
            Begin(library);
            Likely(() => new TrackListPage(this), near: true);
            Likely(() => new MusicPlayerPage(this), near: true);
            Likely(() => new ArtistMusicPage(this), near: false);
            Likely(() => new MusicGridPage(this), near: false);
        }

        public override string Key => "music";

        /// <summary>The tabs and the service switch a step before the data (on the Q60R both were one step of 200 ms).</summary>
        public override bool PrepareViews()
        {
            MusicRepo.CheckAccounts();
            library.LoadHeader();
            return true;
        }

        public override void Prepare()
        {
            MusicRepo.CheckAccounts();
            library.Load();
        }

        public override void OnShow()
        {
            // Another music account (a new Spotify login): its lists, not the old ones. The services get their players
            // ready now, so the first ▷ does not wait.
            MusicRepo.CheckAccounts();
            MusicRepo.WarmUp();
            base.OnShow();
            library.Load();
        }

        public override void ShowSection(string section) => PopToFirst();
    }

    /// <summary>Android's top-level functions of Music.kt: playing, opening and binding music items.</summary>
    static class MusicPages
    {
        internal static readonly IReadOnlyList<MusicEntry> None = new MusicEntry[0];

        /// <summary>„1 Titel“ / „1 track“, „12 Titel“ (Android's trackCount).</summary>
        internal static string TrackCount(int n) => n == 1 ? T("music.track_count_one", n) : T("music.track_count", n);

        /// <summary>Plays [e] and shows the player (the design: a track, an album, a playlist or a station opens 08 / 53).</summary>
        internal static void PlayAndShow(IStackHost host, MusicEntry e)
        {
            Routed(host, cb => MusicRepo.Play(e, cb));
            ShowPlayer(host, e.Item);
        }

        /// <summary>
        /// Runs a play request ([play] gets the callback for its error text); a play without a device goes through the
        /// service's routing (Tizen: this TV's Spotify app). An error is said.
        /// </summary>
        internal static void Routed(IStackHost host, Action<Action<string>> play) =>
            play(err => { if (!string.IsNullOrEmpty(err)) host.Main.Say(err, 5); });

        internal static void ShowPlayer(IStackHost host, MusicItem hint = null)
        {
            var p = host.Page(() => new MusicPlayerPage(host));
            p.Expect(hint);
            host.Push(p);
        }

        /// <summary>An album, playlist, station or artist opens its view.</summary>
        internal static void OpenMusic(IStackHost host, MusicEntry e)
        {
            switch (e.Item.Kind)
            {
                case MusicKind.Artist:
                    var artist = host.Page(() => new ArtistMusicPage(host));
                    artist.Bind(e);
                    host.Push(artist);
                    break;
                case MusicKind.Station:
                case MusicKind.Track:
                    PlayAndShow(host, e);
                    break;
                default:
                    var tracks = host.Page(() => new TrackListPage(host));
                    tracks.Bind(e);
                    host.Push(tracks);
                    break;
            }
        }

        /// <summary>A card for a music item: a 16:10 cover with title and second line, or round for artists.</summary>
        internal static void BindMusicCard(MediaCard c, MusicEntry e, int w, int h)
        {
            c.Payload = e;
            if (e == null) { c.Hide(); return; }
            c.Show();
            c.Title = e.Item.Title;
            c.Subtitle = e.Item.Kind == MusicKind.Artist ? "" : e.Item.Subtitle;
            c.LoadPicture(e.Item.ImageUrl, w, h, f => c.Image = f);
        }

        /// <summary>A row title with the library's count: "Deine Alben · 42" (the title names what is counted).</summary>
        internal static string WithCount(string title, int n) => title + " · " + n.ToString("N0", Navi.Core.I18n.Locale);

        /// <summary>The library kind a grid or tab counts.</summary>
        internal static MusicKind? KindOf(MusicFeature f)
        {
            switch (f)
            {
                case MusicFeature.Albums: return MusicKind.Album;
                case MusicFeature.Artists: return MusicKind.Artist;
                case MusicFeature.Playlists: return MusicKind.Playlist;
                default: return null;
            }
        }

        /// <summary>Whether [a] and [b] show the same items (Tizen's rule: an answer that changes nothing rebinds nothing).</summary>
        internal static bool SameItems(IReadOnlyList<MusicEntry> a, IReadOnlyList<MusicEntry> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                MusicItem x = a[i].Item, y = b[i].Item;
                if (a[i].Service != b[i].Service || x.Uri != y.Uri || x.Title != y.Title || x.Subtitle != y.Subtitle || x.ImageUrl != y.ImageUrl)
                    return false;
            }
            return true;
        }
    }
}
