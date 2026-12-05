using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// A series' episodes in Fokus (Android's FocusEpisodesPage, FocusWatchEpisodes.kt; mockups `folgen_bilder`,
    /// `folgen_raster`, `folgen_liste`), a view of its own over the whole width: the seasons as text tabs (the chosen one
    /// bright with a line under it), the season's episodes in one of three looks — Bilder: large stills (760 × 428) in a row
    /// with the number and title, the length (or what is left) and two lines of the episode's text, the next ones reading on
    /// beyond the edge; Raster: four a row; Liste: one row each. A watched one carries ✓, a started one its bar. The focus
    /// starts on the episode to continue (or the one asked for); OK plays it, a long OK opens its options. The header's
    /// views tool opens „Darstellung“ (Ansicht, Beschreibung zeigen, Gesehene ausblenden, Neueste zuerst; config
    /// `watch.episodes`). The colour field follows the focused episode.
    ///
    /// Tizen: the tabs and the look shown are made with the view (built ahead); the other looks get their cells when chosen.
    /// </summary>
    sealed class FocusEpisodesPage : StackPage
    {
        const string Pictures = "pictures", GridLook = "grid", ListLook = "list";
        const int MaxTabs = 12;
        const float TabsY = 136f, ContentY = 232f, StillW = 760f, StillH = 428f, CellH = 640f, CellGap = 40f;
        const float GridW = 402f, GridH = 226f, GridCellH = 296f, ListH = 124f, PanelW = 520f;

        string seriesId = "";
        IReadOnlyList<Season> seasons = new Season[0];
        Season season;
        IReadOnlyList<MediaItem> items = new MediaItem[0], shown = new MediaItem[0];
        MediaItem wanted;
        int req;
        /// <summary><see cref="MediaRepo.Changes"/> when the episodes were asked (back from playback: ✓, the bars and the seasons' ✓ again).</summary>
        int askedChanges = -1;
        /// <summary>Counts the seasons asked again (<see cref="Refresh"/>); a bind drops an answer still on the way.</summary>
        int seasonsAsked;
        string art;
        string look = Pictures;
        bool withText = true, hideSeen, newestFirst;
        readonly List<TextTab> tabs = new List<TextTab>();
        readonly RecyclingRow<EpisodeCell> row;
        readonly RecyclingGrid<EpisodeCell> grid;
        readonly RecyclingGrid<EpisodeRow> rows;
        readonly FocusMenu menu;
        readonly int pad;

        public FocusEpisodesPage(IStackHost host) : base(host)
        {
            pad = Basics.RimPad(Th);
            for (int i = 0; i < MaxTabs; i++)
            {
                var tab = Item(new TextTab(Th, ticks: true), M - Px(16f), Px(TabsY), Px(100f), Px(56f));
                int at = i;
                tab.OnSettled = () => { if (at < seasons.Count && season?.Id != seasons[at].Id) LoadSeason(seasons[at], keep: false); };
                tab.Keys = k => k == "Down" && FocusContent();
                tab.Hide();
                tabs.Add(tab);
            }
            float cellW = Px(StillW);
            row = new RecyclingRow<EpisodeCell>(cellW, Px(CellH), Px(CellGap), () => Wire(new EpisodeCell(Th, Px(StillW), Px(StillH), false), top: () => true),
                (c, i) => c.Bind(i < shown.Count ? shown[i] : null, withText));
            // One still wide: the focused episode stands at the margin, the next two (and the one before) draw beyond the
            // row's edge, so the row reads on to the right like the mockup.
            row.Ahead = 2;
            row.ClippingMode = ClippingModeType.Disabled;
            Put(row, M - pad, Px(ContentY) - pad, 0, Px(CellH) + 2 * pad);
            grid = new RecyclingGrid<EpisodeCell>(4, Px(GridW), Px(GridCellH), Px(40f), Px(GridCellH + 34f),
                () => Wire(new EpisodeCell(Th, Px(GridW), Px(GridH), true), top: null), (c, i) => c.Bind(i < shown.Count ? shown[i] : null, false));
            Put(grid, M - pad, Px(ContentY) - pad, ContentW + 2 * pad, 0);
            rows = new RecyclingGrid<EpisodeRow>(1, ContentW, Px(ListH), 0f, Px(ListH + 8f), () =>
            {
                var c = new EpisodeRow(Th);
                Wire(c, top: null);
                return c;
            }, (c, i) => c.Bind(i < shown.Count ? shown[i] : null, withText, ContentW));
            Put(rows, M - pad, Px(ContentY) - pad, ContentW + 2 * pad, 0);
            menu = new FocusMenu(Th, 6, 2);
            Add(menu);
            ReadLooks();
        }

        T Wire<T>(T c, Func<bool> top) where T : FocusItem
        {
            c.Ok = () => { if (c.Payload is MediaItem it) Act.PlayMedia(it.Id, c); };
            c.LongOk = () => { if (c.Payload is MediaItem it) Navi.Pages.WatchPages.Options(Host, c, it, Navi.Pages.WatchPages.Context.None, () => LoadSeason(season, keep: true)); };
            c.Keys = k => k == "Up" && OnTopRow() && FocusTab();
            return c;
        }

        bool OnTopRow() => look == Pictures || look == GridLook && grid.FocusIndex < 4 || look == ListLook && rows.FocusIndex == 0;

        public override string Crumb => T("action.episodes");

        public override string Art => art;

        public override Action Looks => OpenLooks;

        protected override IRecycling Content => look == GridLook ? grid : look == ListLook ? (IRecycling)rows : row;

        public override IFocusItem DefaultFocus()
        {
            if (menu.IsOpen) return menu.First;
            var c = Content;
            if (c.Ready()) return c.CellFor(c.FocusIndex);
            return ChosenTab() ?? (IFocusItem)Act.Kit.SectionPart();
        }

        public override IFocusItem HeaderDown() => ChosenTab();

        protected override IFocusItem Chooser() => ChosenTab();

        TextTab ChosenTab() => tabs.FirstOrDefault(t => t.Chosen && t.Visibility) ?? tabs.FirstOrDefault(t => t.Visibility);

        bool FocusTab() => ChosenTab() is TextTab t && RequestFocus(t);

        bool FocusContent() => Content.FocusCurrent();

        public override void OnHidden() => menu.Close();

        /// <summary>Back from playback or a mark elsewhere (Android fe5a30f; before, Fokus's episodes did not ask again).</summary>
        public override void OnShown()
        {
            if (seriesId.Length > 0 && askedChanges != MediaRepo.Changes) Refresh();
        }

        public override void LibraryChanged() => OnShown();

        public override bool Dismiss()
        {
            if (!menu.IsOpen) return false;
            CloseLooks();
            return true;
        }

        // ---- „Darstellung“ of the episodes (config `watch.episodes`: look, text, hideSeen, newestFirst) -----------------

        void ReadLooks()
        {
            var o = PluginRegistry.Config?.EpisodesView();
            var l = o != null && o.TryGetValue("look", out var x) ? x as string : null;
            look = l == GridLook || l == ListLook ? l : Pictures;
            withText = !(o != null && o.TryGetValue("text", out var t) && t is bool tb && !tb);
            hideSeen = o != null && o.TryGetValue("hideSeen", out var h) && h is bool hb && hb;
            newestFirst = o != null && o.TryGetValue("newestFirst", out var n) && n is bool nb && nb;
            ShowLook();
        }

        void SaveLooks() => PluginRegistry.Config?.SetEpisodesView(new Dictionary<string, object>
        {
            ["look"] = look, ["text"] = withText, ["hideSeen"] = hideSeen, ["newestFirst"] = newestFirst,
        });

        /// <summary>Only the look shown has a size (and its cells); the others none.</summary>
        void ShowLook()
        {
            row.Show(look == Pictures);
            grid.Show(look == GridLook);
            rows.Show(look == ListLook);
            int h = (int)(Px(Basics.ContentBottom) - Px(ContentY) + pad);
            row.SetSize(look == Pictures ? (int)(Px(StillW) + 2 * pad) : 0, (int)(Px(CellH) + 2 * pad));
            grid.SetSize((int)(ContentW + 2 * pad), look == GridLook ? h : 0);
            rows.SetSize((int)(ContentW + 2 * pad), look == ListLook ? h : 0);
        }

        /// <summary>The episodes as shown: without the watched ones when asked, the newest first when asked.</summary>
        IReadOnlyList<MediaItem> Arranged()
        {
            IEnumerable<MediaItem> l = items;
            if (hideSeen) l = l.Where(x => !x.Played);
            if (newestFirst) l = l.Reverse();
            return l.ToList();
        }

        void Arrange(bool keep)
        {
            shown = Arranged();
            var f = Act.Focused;
            bool held = f != null && (row.Owns(f) || grid.Owns(f) || rows.Owns(f));
            row.SetCount(shown.Count, keepFocus: keep);
            grid.SetCount(shown.Count, keepFocus: keep);
            rows.SetCount(shown.Count, keepFocus: keep);
            row.Rebind();
            grid.Rebind();
            rows.Rebind();
            // SetCount deals the cells out anew: a focus an episode held (a mark from its options) goes to the cell that
            // now stands at its place; before, it stayed on a cell without its rim and Right left the row for the header.
            if (keep && held && IsShown) Content.FocusCurrent();
        }

        static string OnOff(bool b) => b ? T("focus.on") : T("focus.off");

        static string LookName(string l) => l == GridLook ? T("focus.episodes.grid") : l == ListLook ? T("view.list") : T("focus.episodes.pictures");

        void OpenLooks()
        {
            if (menu.IsOpen) return;
            var order = new[] { Pictures, GridLook, ListLook };
            var entries = new List<FocusMenu.Entry>
            {
                new FocusMenu.Entry(T("view.look"), LookName(look), d =>
                {
                    look = order[((Array.IndexOf(order, look) + d) % order.Length + order.Length) % order.Length];
                    SaveLooks();
                    ShowLook();
                    Arrange(keep: true);
                    return LookName(look);
                }),
                FocusMenu.Entry.Line(),
                new FocusMenu.Entry(T("focus.episodes.text"), OnOff(withText), _ => { withText = !withText; SaveLooks(); Arrange(keep: true); return OnOff(withText); }),
                new FocusMenu.Entry(T("focus.episodes.hide_seen"), OnOff(hideSeen), _ => { hideSeen = !hideSeen; SaveLooks(); Arrange(keep: false); return OnOff(hideSeen); }),
                new FocusMenu.Entry(T("focus.episodes.newest"), OnOff(newestFirst), _ => { newestFirst = !newestFirst; SaveLooks(); Arrange(keep: false); return OnOff(newestFirst); }),
            };
            menu.Bind(entries, PanelW, CloseLooks);
            Ui.TopLeftPlaced(menu);
            menu.Position2D = new Position2D((int)(Right - Px(PanelW)), (int)Px(112f));
            menu.RaiseToTop();
            menu.Show();
            RequestFocus(menu.First);
        }

        void CloseLooks()
        {
            if (!menu.IsOpen) return;
            menu.Close();
            if (!IsShown) return;
            if (!Content.FocusCurrent()) FocusTab();
        }

        // ---- data ---------------------------------------------------------------------------------------------------

        /// <summary>The episodes of series [id] ([name] for the options); [focus] the episode to start on (null: the one to continue).</summary>
        public void Bind(string id, string name, MediaItem focus)
        {
            int r = ++req;
            seasonsAsked++;
            seriesId = id;
            askedChanges = MediaRepo.Changes;
            wanted = focus;
            items = shown = new MediaItem[0];
            season = null;
            row.SetCount(0, keepFocus: false);
            grid.SetCount(0, keepFocus: false);
            rows.SetCount(0, keepFocus: false);
            foreach (var t in tabs) { t.Hide(); t.Chosen = false; }
            MediaRepo.Seasons(id, ss =>
            {
                if (r != req || !HasBody()) return;
                seasons = ss ?? new Season[0];
                BuildTabs();
                var start = (focus != null ? seasons.FirstOrDefault(s => s.Number == focus.SeasonNumber) : null)
                    ?? seasons.FirstOrDefault(s => s.UnplayedCount > 0) ?? seasons.FirstOrDefault();
                LoadSeason(start, keep: false);
            });
        }

        /// <summary>
        /// The seasons and the shown season's episodes again, in place (Android fe5a30f): the tabs are laid out again only
        /// when the seasons or their ✓ changed, the focus stays where it is and the colour field with it.
        /// </summary>
        void Refresh()
        {
            // Its own count: a season loaded meanwhile (a mark's own callback, a tab) must not drop the seasons' answer.
            int r = ++seasonsAsked;
            var id = seriesId;
            askedChanges = MediaRepo.Changes;
            MediaRepo.Seasons(id, ss =>
            {
                if (r != seasonsAsked || id != seriesId || ss == null || !HasBody()) return;
                if (!ss.Select(s => (s.Id, s.Played)).SequenceEqual(seasons.Select(s => (s.Id, s.Played))))
                {
                    int tabbed = tabs.FindIndex(t => t.Focused);
                    seasons = ss;
                    BuildTabs();
                    if (tabbed >= 0 && tabbed < seasons.Count && !tabs[tabbed].Focused) RequestFocus(tabs[tabbed]);
                }
                LoadSeason(ss.FirstOrDefault(s => s.Id == season?.Id) ?? season, keep: true);
            });
        }

        void BuildTabs()
        {
            float x = M - Px(16f);
            for (int i = 0; i < tabs.Count; i++)
            {
                var tab = tabs[i];
                if (i >= seasons.Count) { tab.Hide(); continue; }
                var s = seasons[i];
                var label = string.IsNullOrEmpty(s.Title) ? T("media.season", s.Number) : s.Title;
                tab.Seen = s.Played;
                float w = tab.WantedWidth(label);
                tab.Label = label;
                Move(tab, x, Px(TabsY));
                Resize(tab, w);
                tab.Show();
                x += w + Px(12f);
            }
        }

        void LoadSeason(Season s, bool keep)
        {
            if (s == null) return;
            int r = ++req;
            season = s;
            for (int i = 0; i < tabs.Count; i++) tabs[i].Chosen = i < seasons.Count && seasons[i].Id == s.Id;
            MediaRepo.Episodes(seriesId, s.Id, eps =>
            {
                if (r != req || !HasBody()) return;
                items = eps ?? new MediaItem[0];
                shown = Arranged();
                var w = wanted;
                int at = w != null ? IndexOf(w.Id) : -1;
                if (at < 0) at = Math.Max(0, IndexFirst(x => !x.Played));
                wanted = null;
                Arrange(keep);
                // From a season's tab the episodes show from the first (the focus stays on the tab); otherwise the
                // episode to continue takes the focus.
                if (!keep)
                {
                    var c = Content;
                    if (tabs.Any(t => t.Focused) || menu.IsOpen) c.ToStart();
                    else if (IsShown) c.FocusCurrent(at);
                    else if (c is RecyclingRow<EpisodeCell> rr) rr.FocusCurrent(at);
                    else if (c is RecyclingGrid<EpisodeCell> gg) gg.MoveTo(at);
                    else if (c is RecyclingGrid<EpisodeRow> lr) lr.MoveTo(at);
                }
                // A refresh in place keeps the colour field where the focus is.
                if (!keep && at < shown.Count) SetArt(shown[at]);
            });
        }

        int IndexOf(string id)
        {
            for (int i = 0; i < shown.Count; i++) if (shown[i].Id == id) return i;
            return -1;
        }

        int IndexFirst(Func<MediaItem, bool> p)
        {
            for (int i = 0; i < shown.Count; i++) if (p(shown[i])) return i;
            return -1;
        }

        public override void FocusMoved(IFocusItem item)
        {
            if (item is FocusItem f && f.Payload is MediaItem it) SetArt(it);
        }

        void SetArt(MediaItem it)
        {
            var a = ThemeArt.ArtOf(Th, it.Image(ImageKind.Backdrop, 1280));
            if (a == null || a == art) return;
            art = a;
            Host.ArtChanged(this);
        }

        /// <summary>
        /// One episode (Bilder, Raster): its still (the focus rim goes round the still only) and under it the number and title,
        /// the length or what is left and two lines of its text (not in the compact cell of Raster).
        /// </summary>
        sealed class EpisodeCell : FocusItem, IHasPictures
        {
            readonly float stillW, stillH;
            readonly bool compact;
            readonly RoundImage still;
            readonly ImageView track, bar, check;
            readonly BaselineText num, title, sub, desc;
            string image;
            float progress = -1f;

            public EpisodeCell(Theme th, float stillW, float stillH, bool compact) : base(th)
            {
                this.stillW = stillW;
                this.stillH = stillH;
                this.compact = compact;
                Radius = th.Px(10f);
                FairyX = 0.95f;
                FairyY = 0.03f;
                still = AddUnder(new RoundImage());
                track = AddOver(Basics.NinePatch(Basics.Bar(5)));
                Basics.Tint(track, th.Track);
                bar = AddOver(Basics.NinePatch(Basics.Bar(5)));
                Basics.Tint(bar, th.Light);
                track.Hide();
                bar.Hide();
                check = AddOver(Basics.Picture("design_disc_check_30.png", 30, 30));
                check.Hide();
                num = AddOver(new BaselineText(th.Px(21f), th.Muted, 400));
                title = AddOver(new BaselineText(th.Px(compact ? 23f : 28f), th.Ink, 500));
                sub = AddOver(new BaselineText(th.Px(compact ? 19f : 21f), th.Muted, 400));
                desc = AddOver(new BaselineText(th.Px(22f), Colors.Alpha(th.Ink, 0xD2), 300, maxLines: 2, lineHeight: th.Px(31f)));
                if (compact) desc.Hide();
            }

            public string Image
            {
                get => image;
                set { image = value; still.Set(value); }
            }

            public void DropPictures() => Image = null;

            protected override (float x, float y, float w, float h, float r) RimShape => (BoxX, BoxY, stillW, stillH, Radius);

            protected override void Sized()
            {
                Basics.Frame(still, BoxX, BoxY, stillW, stillH);
                still.Shape((int)stillW, (int)stillH, Radius, Th.PlaceholderTop, Th.PlaceholderBottom);
                Basics.Frame(check, BoxX + stillW - Th.Px(45f), BoxY + Th.Px(15f), Th.Px(30f), Th.Px(30f));
                PlaceProgress();
                PlaceTexts();
            }

            void PlaceProgress()
            {
                if (progress < 0f || BoxW <= 0) { track.Hide(); bar.Hide(); return; }
                float x = BoxX + Th.Px(20f), w = stillW - Th.Px(40f), y = BoxY + stillH - Th.Px(23f), h = Th.Px(5f);
                Basics.Frame(track, x, y, w, h);
                Basics.Frame(bar, x, y, Math.Max(h, w * progress), h);
                track.Show();
                bar.Show();
            }

            void PlaceTexts()
            {
                float y = BoxY + stillH + Th.Px(compact ? 36f : 48f), x = BoxX;
                num.Place(x, y, Th.Px(60f));
                if (num.Shown.Length > 0) x += Basics.Measure(num.Shown, Th.Px(21f)) + Th.Px(10f);
                title.Place(x, y, Math.Max(1f, BoxX + stillW - Th.Px(20f) - x));
                sub.Place(BoxX, y + Th.Px(compact ? 28f : 34f), stillW);
                desc.Place(BoxX, y + Th.Px(77f), stillW - Th.Px(40f));
            }

            public void Bind(MediaItem it, bool withText)
            {
                bool same = it != null && ReferenceEquals(Payload, it);
                Payload = it;
                Name = it?.Name ?? "";
                num.Set(it != null && it.EpisodeNumber > 0 ? it.EpisodeNumber.ToString(System.Globalization.CultureInfo.InvariantCulture) : "");
                title.Set(it?.Name ?? "");
                var left = it == null ? "" : Navi.Pages.MediaText.Left(it);
                sub.Set(it == null ? "" : left.Length > 0 ? left : Navi.Pages.MediaText.Runtime(it.RuntimeMinutes));
                if (!compact)
                {
                    desc.Set(withText ? it?.Overview ?? "" : "");
                    desc.Show(withText);
                }
                progress = FocusWatchViews.Progress(it);
                PlaceProgress();
                PlaceTexts();
                check.Show(it?.Played == true);
                if (same && image != null) return;
                int w = (int)stillW;
                LoadPicture(it?.Image(ImageKind.Backdrop, w), w, (int)stillH, f => Image = f);
            }
        }

        /// <summary>
        /// One episode as a row of Liste (mockup `folgen_liste`): its number, a small still (with the bar of a started one),
        /// the title and one line of its text, the length or what is left at the right, ✓ when watched; focused the row
        /// shows the rim over a light veil.
        /// </summary>
        sealed class EpisodeRow : FocusItem, IHasPictures
        {
            readonly RoundImage still;
            readonly ImageView lit, track, bar, check;
            readonly BaselineText num, title, line, len;
            string image;
            float progress = -1f;
            bool seen;

            public EpisodeRow(Theme th) : base(th)
            {
                Radius = th.Px(14f);
                FairyX = 0.96f;
                FairyY = 0.1f;
                FairyScale = 0.45f;
                lit = AddUnder(Basics.NinePatch(Basics.Fill(th.Px(14f))));
                Basics.Tint(lit, th.Veil);
                lit.Hide();
                still = AddUnder(new RoundImage());
                track = AddOver(Basics.NinePatch(Basics.Bar(4)));
                Basics.Tint(track, th.Track);
                bar = AddOver(Basics.NinePatch(Basics.Bar(4)));
                Basics.Tint(bar, th.Light);
                track.Hide();
                bar.Hide();
                check = AddOver(Basics.Picture("icon_check.png", 96, 96));
                Basics.Tint(check, th.Ink);
                check.Hide();
                num = AddOver(new BaselineText(th.Px(26f), th.Muted, 400, HorizontalAlignment.End));
                title = AddOver(new BaselineText(th.Px(26f), th.Ink, 500));
                line = AddOver(new BaselineText(th.Px(21f), th.Muted, 400));
                len = AddOver(new BaselineText(th.Px(21f), th.Muted, 400, HorizontalAlignment.End));
            }

            public string Image
            {
                get => image;
                set { image = value; still.Set(value); }
            }

            public void DropPictures() => Image = null;

            protected override void OnFocus(bool on) { if (on) lit.Show(); else lit.Hide(); }

            protected override void Sized()
            {
                Basics.Frame(lit, BoxX, BoxY, BoxW, BoxH);
                float cy = BoxY + BoxH / 2;
                Basics.Frame(still, BoxX + Th.Px(74f), cy - Th.Px(54f), Th.Px(192f), Th.Px(108f));
                still.Shape((int)Th.Px(192f), (int)Th.Px(108f), Th.Px(8f), Th.PlaceholderTop, Th.PlaceholderBottom);
                Basics.Frame(check, BoxX + BoxW - Th.Px(50f), cy - Th.Px(14f), Th.Px(28f), Th.Px(28f));
                Place();
            }

            void Place()
            {
                if (BoxW <= 0) return;
                float cy = BoxY + BoxH / 2, tx = BoxX + Th.Px(74f + 192f + 28f), avail = BoxW - Th.Px(74f + 192f + 28f + 220f);
                num.Place(BoxX + Th.Px(50f), cy + Th.Px(26f) * 0.36f, Th.Px(50f));
                bool two = line.Shown.Length > 0;
                title.Place(tx, two ? cy - Th.Px(6f) : cy + Th.Px(26f) * 0.36f, avail);
                line.Place(tx, cy + Th.Px(28f), avail);
                len.Place(BoxX + BoxW - Th.Px(seen ? 70f : 24f), cy + Th.Px(21f) * 0.36f, Th.Px(200f));
                if (progress < 0f) { track.Hide(); bar.Hide(); return; }
                float x = BoxX + Th.Px(84f), w = Th.Px(172f), y = cy + Th.Px(54f) - Th.Px(13f), h = Th.Px(4f);
                Basics.Frame(track, x, y, w, h);
                Basics.Frame(bar, x, y, Math.Max(h, w * progress), h);
                track.Show();
                bar.Show();
            }

            public void Bind(MediaItem it, bool withText, float width)
            {
                bool same = it != null && ReferenceEquals(Payload, it);
                Payload = it;
                Name = it?.Name ?? "";
                num.Set(it != null && it.EpisodeNumber > 0 ? it.EpisodeNumber.ToString(System.Globalization.CultureInfo.InvariantCulture) : "");
                title.Set(it?.Name ?? "");
                line.Set(withText ? (it?.Overview ?? "").Replace('\n', ' ') : "");
                var left = it == null ? "" : Navi.Pages.MediaText.Left(it);
                len.Set(it == null ? "" : left.Length > 0 ? left : Navi.Pages.MediaText.Runtime(it.RuntimeMinutes));
                progress = FocusWatchViews.Progress(it);
                seen = it?.Played == true;
                check.Show(seen);
                Place();
                if (same && image != null) return;
                int w = (int)Th.Px(192f);
                LoadPicture(it?.Image(ImageKind.Backdrop, w), w, (int)Th.Px(108f), f => Image = f);
            }
        }
    }
}
