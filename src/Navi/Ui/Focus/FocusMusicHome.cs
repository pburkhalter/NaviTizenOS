using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Kit;
using Navi.Pages;
using Navi.Stack;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// Fokus's Musik start, Für dich (Android's FocusMusicHome.kt; docs/designs.md → Fokus): what plays now (else what
    /// played last) with its cover, „Läuft gerade“ / „Zuletzt gehört“, title, artist · album and ⏮ ⏯ ⏭ „Player öffnen ›“,
    /// directly above the rows Zuletzt gehört, Deine Top-Künstler, Deine Playlists (each row's title a link to all of it).
    /// The library and the guests' sheet are reached through the header's sections (<see cref="FocusMusicScreen"/>). The
    /// colour field is the playing cover's, or the focused card's (<see cref="ThemeArt.Cover"/>). Data through
    /// <see cref="MusicRepo"/>; the guests' sheet (<see cref="FocusGuestSheet"/>, Android's FocusGuestSheet) is a layer of this view
    /// built ahead (<see cref="GrowAhead"/>).
    /// </summary>
    sealed class FocusMusicHomePage : StackPage, IMusicStart
    {
        const float Clip = 120f, PlayY = 166f, PlayCover = 316f, ActionY = 384f, ActionH = 60f;
        const float Row0 = 548f, Row0NoPlayback = 165f, CardsBelow = 22f, Gap = 26f, RoundD = 180f;
        /// <summary>Each row's title below the first one's: a cover row is taller than the artists' round row.</summary>
        static readonly float[] RowAt = { 0f, 372f, 672f };

        /// <summary>One row: its title, its link (the title as a pill: all of it), its recycled cards and its items.</summary>
        sealed class Row
        {
            public int K;
            public bool Round;
            public IReadOnlyList<MusicEntry> Items = MusicPages.None;
            public BaselineText Title, Note;
            public FButton Link;
            public RecyclingRow<MediaCard> Cards;
            public float CellW, CellH;
        }

        readonly ScrollLayer layer;
        readonly MediaCard cover;
        readonly float textX, coverSize;
        readonly BaselineText title, nowLabel, artist;
        readonly FRound previous, toggle, next;
        readonly FButton player;
        readonly FocusItem[] playback;
        readonly Row[] rows = new Row[3];
        readonly StatusBlock status;
        bool hasPlayback;
        string coverUrl;
        MusicNow now;
        MusicRepo.Last last;
        string focusArt;
        int req;
        /// <summary>The guests' sheet (built ahead) and the home's speakers it shows.</summary>
        FocusGuestSheet guestSheet;
        bool guestsOpen, showing;
        IReadOnlyList<Speaker> speakers = new Speaker[0];
        readonly Dictionary<string, EntityState> speakerStates = new Dictionary<string, EntityState>();
        IDisposable speakerWatch;
        int heldVolume = -1;
        long heldAt;

        public FocusMusicHomePage(IStackHost host) : base(host)
        {
            layer = new ScrollLayer(Px(Clip), Px(Basics.ContentBottom));
            Add(layer.Window);
            coverSize = Px(PlayCover);
            textX = M + coverSize + Px(44f);
            cover = layer.Item(new MediaCard(Th, MediaCard.Picture) { CanFocus = false, Radius = Px(9f) }, M, Px(PlayY), coverSize, coverSize);
            nowLabel = layer.Text(Px(22f), Th.Muted, 500, textX, Px(238f), Right - textX);
            title = layer.Text(Px(50f), Th.Ink, 600, textX, Px(306f), Right - textX);
            artist = layer.Text(Px(30f), Th.Muted, 400, textX, Px(353f), Right - textX);
            previous = new FRound(Th, "skip_previous", T("music.previous"));
            toggle = new FRound(Th, "play_fill", T("music.play"));
            next = new FRound(Th, "skip_next", T("music.next"));
            player = new FButton(Th, T("music.open_player") + "  ›", centred: true, flat: true);
            playback = new FocusItem[] { previous, toggle, next, player };
            float d = Px(ActionH);
            foreach (var b in new[] { previous, toggle, next }) layer.Item(b, textX, Px(ActionY), d, d);
            layer.Item(player, textX, Px(ActionY), player.WantedWidth(d), d);
            previous.Ok = () => Skip(MusicControl.Previous);
            toggle.Ok = TogglePlayback;
            next.Ok = () => Skip(MusicControl.Next);
            player.Ok = () => MusicViews.Player(Host, string.IsNullOrEmpty(now?.Np.Title) ? last?.Played.Track : null);
            foreach (var b in playback)
            {
                b.Hide();
                b.Keys = k => k == "Up" && FocusSelector() || k == "Down" && FirstShelf()?.Cards.FocusCurrent() == true;
            }
            for (int k = 0; k < rows.Length; k++) rows[k] = MakeRow(k, round: k == 1);
            rows[0].Title.Set(T("music.recent"));
            rows[1].Title.Set(T("music.top_artists"));
            rows[2].Title.Set(T("music.your_playlists"));
            rows[0].Link.Ok = () => MusicViews.List(Host, T("music.recent"), rows[0].Items);
            rows[1].Link.Ok = () => MusicViews.List(Host, T("music.top_artists"), rows[1].Items);
            rows[2].Link.Ok = () => MusicViews.Grid(Host, MusicFeature.Playlists);
            cover.Hide();
            status = new StatusBlock(Th);
            Add(status);
            status.Hide();
        }

        float RowY(Row r) => Px((hasPlayback ? Row0 : Row0NoPlayback) + RowAt[r.K]);

        Row MakeRow(int k, bool round)
        {
            var r = new Row { K = k, Round = round };
            float y = RowY(r);
            r.Title = layer.Text(Px(22f), Th.Muted, 500, M, y, ContentW * 0.7f);
            r.Note = layer.Text(Px(22f), Th.Muted, 400, M, y + Px(60f), ContentW);
            int n = round ? 8 : 7;
            r.CellW = (ContentW - (n - 1) * Px(Gap)) / n;
            float pic = round ? Px(RoundD) : r.CellW;
            r.CellH = pic + Px(round ? MediaCard.RoundLabel : MediaCard.SquareLabel);
            r.Cards = new RecyclingRow<MediaCard>(r.CellW, r.CellH, Px(Gap), () =>
            {
                var c = new MediaCard(Th, round ? MediaCard.Round : MediaCard.Square, row: true);
                c.Ok = () => { if (c.Payload is MusicEntry e) MusicViews.Open(Host, e); };
                c.Keys = key => key == "Up" && r.Link.Visibility && RequestFocus(r.Link);
                c.FocusChanged += (item, on) => { if (on) Focused(item.Payload as MusicEntry); };
                return c;
            }, (c, i) =>
            {
                var e = i < r.Items.Count ? r.Items[i] : null;
                c.Payload = e;
                if (e == null) { c.Hide(); return; }
                c.Show();
                c.Title = e.Item.Title;
                c.Subtitle = round ? "" : e.Item.Subtitle;
                // An artist among the covers is round: the picture's mask and the rim follow (a bare Radius left the cover square).
                if (!round) c.SetCorner(e.Item.Kind == MusicKind.Artist ? r.CellW / 2 : Px(10f));
                c.LoadPicture(e.Item.ImageUrl, (int)pic, (int)pic, f => c.Image = f);
            });
            int pad = Basics.RimPad(Th);
            layer.Put(r.Cards, M - pad, y + Px(CardsBelow) - pad, ContentW + 2 * pad, r.CellH + 2 * pad);
            r.Link = new FButton(Th, "", flat: true);
            r.Link.Label = (k == 0 ? T("music.recent") : k == 1 ? T("music.top_artists") : T("music.your_playlists")) + "  ›";
            float lh = Px(44f);
            layer.Item(r.Link, M - Px(14f), y - Px(31f), r.Link.WantedWidth(lh), lh);
            r.Link.Hide();
            r.Link.Keys = key => key == "Down" && r.Cards.Count > 0 && r.Cards.FocusCurrent()
                || key == "Up" && r == FirstShelf() && (RequestFocus(PlaybackFocus()) || FocusSelector());
            return r;
        }

        /// <summary>The playing (or focused) cover's colour field.</summary>
        public override string Art
        {
            get
            {
                if (focusArt != null) return focusArt;
                var np = now?.Np;
                var url = np == null ? null : np.LargeImageUrl ?? np.ImageUrl;
                return url == null ? null : ThemeArt.Cover + url;
            }
        }

        public override string Crumb => T("music.title");

        /// <summary>The focused card's cover tints the page.</summary>
        void Focused(MusicEntry e)
        {
            var a = e?.Item.ImageUrl is string u ? ThemeArt.Cover + u : null;
            if (a == focusArt) return;
            focusArt = a;
            Host.ArtChanged(this);
        }

        Row FirstShelf() => rows.FirstOrDefault(r => r.Items.Count > 0);

        bool FocusSelector() => Act.Kit.SectionPart() is IFocusItem s && Act.RequestFocus(Act.Current, s);

        protected override IRecycling Content => status.Visibility || PlaybackFocus() != null ? null : FirstShelf()?.Cards;

        public override IFocusItem DefaultFocus()
        {
            if (status.Visibility) return status.Primary;
            var r = FirstShelf()?.Cards;
            if (r != null && r.Ready()) return r.CellFor(r.FocusIndex);
            return PlaybackFocus();
        }

        public override IFocusItem HeaderDown() => PlaybackFocus() ?? DefaultFocus();

        protected override IFocusItem Chooser() => Act.Kit.SectionPart() ?? HeaderDown();

        IFocusItem PlaybackFocus() => toggle.Visibility ? toggle : player.Visibility ? (IFocusItem)player : null;

        public override void OnShown()
        {
            showing = true;
            MusicRepo.Watch(this, n => { if (!HasBody()) return; now = n; BindNow(); });
            WatchSpeakers();
            guestSheet?.Prepare();
        }

        public override void OnHidden()
        {
            showing = false;
            MusicRepo.Unwatch(this);
            speakerWatch?.Dispose();
            speakerWatch = null;
            CloseGuests(focus: false);
        }

        /// <summary>Built ahead: the guests' sheet (its frame and parts in one step).</summary>
        public override bool GrowAhead()
        {
            if (guestSheet != null) return false;
            guestSheet = new FocusGuestSheet(Th, Act, ChangeVolume, () => CloseGuests(focus: true));
            Add(guestSheet);
            return true;
        }

        public override bool Dismiss()
        {
            if (guestsOpen) { CloseGuests(focus: true); return true; }
            return false;
        }

        public override void FocusMoved(IFocusItem item) => Follow(item);

        /// <summary>The header's sections are the screen's (<see cref="FocusMusicScreen.Sections"/>).</summary>
        public void LoadHeader() { }

        public void Load()
        {
            var svcs = MusicRepo.Sources();
            if (svcs.Count == 0)
            {
                var m0 = MusicRepo.ToConnect();
                if (m0 != null)
                    status.Bind(T("music.none"), m0.Text, T("music.none_text"), T("status.setup", m0.Name), () => Act.Open(m0.SetupRoute));
                else
                    status.Bind(T("music.none"), T("status.no_service"), T("music.none_text"), T("settings.cat.services_access"), () => HomePages.OpenServices(Act));
                layer.Window.Hide();
                status.Show();
                if (IsShown && Unchosen()) RequestFocus(status.Primary);
                return;
            }
            status.Hide();
            layer.Window.Show();
            int r = ++req;
            MusicRepo.LastPlayed(l => { if (r == req && HasBody()) { last = l; BindNow(); } });
            MusicRepo.Recent(l => { if (r == req && HasBody()) BindRow(0, l); });
            MusicRepo.TopArtists(l => { if (r == req && HasBody()) BindRow(1, l); });
            MusicRepo.List(MusicFeature.Playlists, 0, MusicRepo.Page, l => { if (r == req && HasBody()) BindRow(2, l); });
            HomeRepo.Speakers(l =>
            {
                if (r != req || !HasBody()) return;
                speakers = l ?? new Speaker[0];
                foreach (var s in speakers) if (HomeRepo.State(s.Id) is EntityState st) speakerStates[s.Id] = st;
                if (showing) WatchSpeakers();
            });
        }

        void BindRow(int k, IReadOnlyList<MusicEntry> list)
        {
            var row = rows[k];
            var got = list ?? MusicPages.None;
            bool filled = got.Count > 0;
            if (filled == row.Title.Visibility) { if (filled) row.Title.Hide(); else row.Title.Show(); }
            if (filled != row.Link.Visibility) { if (filled) row.Link.Show(); else row.Link.Hide(); }
            row.Note.Set(list != null && list.Count == 0 ? T("music.empty") : "");
            bool focusIn = Act.Focused != null && row.Cards.Owns(Act.Focused);
            // The same answer again (every show asks): nothing to rebind.
            if (row.Cards.Count != got.Count || !MusicPages.SameItems(got, row.Items))
            {
                row.Items = got;
                row.Cards.SetCount(got.Count, keepFocus: focusIn);
            }
            if (IsShown && Unchosen() && filled && rows.Take(k).All(x => x.Items.Count == 0)) row.Cards.FocusCurrent(0);
        }

        void Skip(MusicControl action)
        {
            var source = now?.Service;
            if (source != null) MusicRepo.Control(source, action, e => { if (e != null) Act.Toast(e); });
        }

        void TogglePlayback()
        {
            var live = now != null && !string.IsNullOrEmpty(now.Np.Title) ? now : null;
            if (live != null) MusicRepo.Control(live.Service, MusicControl.Toggle, e => { if (e != null) Act.Toast(e); });
            else if (last != null) MusicRepo.Resume(last.Service, last.Played, e => { if (e != null) Act.Toast(e); });
        }

        /// <summary>What plays now, else what played last: cover, texts, ⏮ ⏯ ⏭ and „Player öffnen ›“; the rows move under it.</summary>
        void BindNow()
        {
            if (!HasBody()) return;
            var live = now?.Np != null && !string.IsNullOrEmpty(now.Np.Title) ? now.Np : null;
            var lastTrack = last?.Played.Track;
            var song = live?.Title ?? lastTrack?.Title ?? "";
            var performer = live?.Artist ?? lastTrack?.Subtitle ?? "";
            var image = live != null ? live.LargeImageUrl ?? live.ImageUrl : lastTrack == null ? null : lastTrack.LargeImageUrl ?? lastTrack.ImageUrl;
            title.Set(song);
            var album = live?.Album ?? lastTrack?.Detail ?? last?.Played.Context.Title ?? "";
            artist.Set(string.Join(" · ", new[] { performer, album }.Where(s => !string.IsNullOrWhiteSpace(s) && s != song).Distinct()));
            nowLabel.Set(song.Length == 0 ? "" : T(live?.Playing == true ? "focus.music.now_playing" : "focus.music.last_played"));
            bool hasTrack = song.Length > 0;
            bool canSkip = hasTrack && (live?.DurationMs ?? 0L) > 0L;
            bool hadFocus = playback.Any(b => b.Focused);
            if (hasPlayback != hasTrack)
            {
                hasPlayback = hasTrack;
                foreach (var r in rows) Position(r);
            }
            Show(toggle, hasTrack);
            Show(player, hasTrack);
            if (!canSkip && hasTrack && (previous.Focused || next.Focused)) RequestFocus(toggle);
            Show(previous, canSkip);
            Show(next, canSkip);
            Show(cover, hasTrack && image != null);
            if (image != coverUrl)
            {
                coverUrl = image;
                LoadCover();
            }
            if (hasTrack)
            {
                bool playing = live?.Playing == true;
                toggle.Name = T(playing ? "music.pause" : "music.play");
                toggle.Icon = playing ? "pause" : "play_fill";
                PositionPlayback(canSkip);
            }
            else if (hadFocus && !(RequestFocus(DefaultFocus()))) FocusSelector();
            if (focusArt == null) Host.ArtChanged(this);
            if (guestsOpen) BindGuests();
        }

        static void Show(Tizen.NUI.BaseComponents.View v, bool on)
        {
            if (on == v.Visibility) return;
            if (on) v.Show(); else v.Hide();
        }

        void Position(Row r)
        {
            float y = RowY(r);
            r.Title.Place(M, y, ContentW * 0.7f);
            r.Note.Place(M, y + Px(60f), ContentW);
            layer.Move(r.Link, M - Px(14f), y - Px(31f));
            r.Cards.PositionY = (int)(y + Px(CardsBelow) - Basics.RimPad(Th));
        }

        void PositionPlayback(bool canSkip)
        {
            float y = Px(ActionY), step = Px(ActionH + 16f);
            layer.Move(previous, textX, y);
            layer.Move(toggle, textX + (canSkip ? step : 0f), y);
            layer.Move(next, textX + 2 * step, y);
            layer.Move(player, textX + step * (canSkip ? 3 : 1), y);
        }

        void LoadCover()
        {
            int s = (int)coverSize;
            cover.Payload = coverUrl;
            cover.LoadPicture(coverUrl, s, s, f => cover.Image = f);
        }

        protected override void ReloadPictures()
        {
            base.ReloadPictures();
            LoadCover();
        }

        /// <summary>A lower row in view: the page scrolls so the row's title sits where the first one's did.</summary>
        void Follow(IFocusItem focused)
        {
            int i = -1;
            for (int k = 0; k < rows.Length; k++)
                if (focused != null && (rows[k].Cards.Owns(focused) || focused == rows[k].Link)) { i = k; break; }
            if (i < 0 && !playback.Contains(focused)) return;
            int y = i <= 0 ? 0 : (int)(RowY(rows[i]) - RowY(rows[0]));
            layer.To(y, animate: IsShown);
            Act.Current?.Moved();
        }

        // ---- the guests' sheet (the header's „Gäste“) ------------------------------------------------------------------

        /// <summary>Opens the guests' sheet over the view; its focus returns to [from] (the header's section) when it closes.</summary>
        public void OpenGuests(IFocusItem from)
        {
            if (guestSheet == null) GrowAhead();
            guestSheet.Open(PluginRegistry.Config?.GuestSsid ?? "", PluginRegistry.SecretStore?.Get(GuestWifi.Secret) ?? "");
            guestsOpen = true;
            BindGuests();
            guestSheet.From = from as FocusItem;
            guestSheet.Show();
            guestSheet.RaiseToTop();
            RequestFocus(guestSheet.First());
        }

        void CloseGuests(bool focus)
        {
            if (!guestsOpen) return;
            guestsOpen = false;
            guestSheet.Hide();
            if (focus && !(guestSheet.From is FocusItem f && f.Visibility && Act.RequestFocus(Act.Current, f))) FocusDefault();
        }

        /// <summary>What the guests' sheet shows: the active output, else the first speaker of the home with a track.</summary>
        void BindGuests()
        {
            var o = ActiveOutputs.Pick(now, speakers, speakerStates, HomeRepo.SentTo);
            if (o == null)
                foreach (var s in speakers.OrderBy(x => x.Group))
                {
                    var st = SpeakerVolume.State(s, speakerStates);
                    if (st == null || string.IsNullOrWhiteSpace(st.Media?.Title)) continue;
                    o = new ActiveOutput.HomeOutput(s, st, SpeakerVolume.Members(s, speakerStates, together: true));
                    break;
                }
            guestSheet.Bind(o, o != null ? ActiveOutputs.Name(o, speakers) : null, o != null ? ShownVolume(o) : null);
        }

        int? ShownVolume(ActiveOutput o)
        {
            var real = ActiveOutputs.Volume(o, speakerStates);
            if (heldVolume >= 0 && ActiveOutputs.Clock() - heldAt < ActiveOutputs.HoldMs && heldVolume != real) return heldVolume;
            heldVolume = -1;
            return real;
        }

        void ChangeVolume(ActiveOutput o, bool up)
        {
            if (ActiveOutputs.Step(o, ShownVolume(o), up, Act.Toast) is int v)
            {
                heldVolume = v;
                heldAt = ActiveOutputs.Clock();
                if (guestsOpen) BindGuests();
            }
        }

        void WatchSpeakers()
        {
            speakerWatch?.Dispose();
            speakerWatch = null;
            if (speakers.Count == 0) return;
            speakerWatch = HomeRepo.Watch(speakers.Select(s => s.Id).ToList(), st =>
            {
                if (!HasBody()) return;
                speakerStates[st.Id] = st;
                if (guestsOpen) BindGuests();
            });
        }
    }
}
