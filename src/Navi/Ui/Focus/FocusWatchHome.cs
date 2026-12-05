using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// Ansehen in Fokus (Android's FocusAnsehenPage, FocusWatchHome.kt; mockup `ansehen.png`): rows of pictures, each named
    /// by what it holds — „Weiterschauen“ (16:9 with the progress), then a row per library section whose name is a link
    /// („Filme ›“) to the section; the other sections are in the header's switch. Rows are recycled, the page scrolls to the
    /// row in focus and the colour field follows the focused picture once it rests (the kit's 250 ms).
    ///
    /// Tizen: its three rows and their pools are made with the page (built ahead); an answer only sets counts and places.
    /// Keys: Down from a row goes to the next row's cards, Up first to the row's own link, then to the row above, from the
    /// first one to the header's switch.
    /// </summary>
    sealed class FocusAnsehenPage : StackPage
    {
        const string Continue = "continue";
        const float Top = 150f, LabelH = 44f, CardW = 402f, CardH = 226f, PosterW = 212f, PosterH = 318f, Gap = 44f, Clip = 128f, CellGap = 40f;

        sealed class Block
        {
            public string Key;
            public View Label;
            public RowLink Link;
            public RecyclingRow<MediaCard> Row;
            public IReadOnlyList<MediaItem> Items = new MediaItem[0];
            public float TopY, H;
            public bool Wanted;
            public bool Shows => Wanted && Items.Count > 0;
        }

        readonly ScrollLayer list;
        readonly List<Block> blocks = new List<Block>();
        readonly FocusStatus status;
        IReadOnlyList<string> sections = new string[0];
        string art;
        bool statusShown;
        int req;
        int loadedChanges = -1;

        public FocusAnsehenPage(IStackHost host) : base(host)
        {
            list = new ScrollLayer(Px(Clip), Px(Basics.ContentBottom));
            Add(list.Window);
            blocks.Add(MakeBlock(Continue, T("focus.watch.continue"), null, Px(CardW), Px(CardH), wide: true));
            blocks.Add(MakeBlock(FocusWatchScreen.Movies, (Nav.Get(FocusWatchScreen.Movies)?.Title() ?? "") + "  ›", FocusWatchScreen.Movies, Px(PosterW), Px(PosterH), wide: false));
            blocks.Add(MakeBlock(FocusWatchScreen.Series, (Nav.Get(FocusWatchScreen.Series)?.Title() ?? "") + "  ›", FocusWatchScreen.Series, Px(PosterW), Px(PosterH), wide: false));
            status = new FocusStatus(Th);
            Add(status);
            status.Hide();
            SyncSections();
        }

        public override string Art => art;

        protected override IRecycling Content => statusShown ? null : blocks.FirstOrDefault(b => b.Shows)?.Row;

        public override IFocusItem DefaultFocus()
        {
            if (statusShown) return status.Primary.Visibility ? status.Primary : null;
            var c = Content;
            if (c != null && c.Ready()) return c.CellFor(c.FocusIndex);
            return Act.Kit.SectionPart();
        }

        /// <summary>One row of [w] × [h] pictures under its label ([section]: a link to it); wide: 16:9 cards that play.</summary>
        Block MakeBlock(string key, string title, string section, float w, float h, bool wide)
        {
            var b = new Block { Key = key, H = LabelH + (wide ? CardH : PosterH) };
            if (section != null)
            {
                var l = new RowLink(Th, title);
                l.Ok = () => (Host as FocusWatchScreen)?.OpenSection(section);
                l.Keys = k => k == "Up" && Above(b) || k == "Down" && b.Row.FocusCurrent();
                list.Item(l, M - Px(14f), Px(Top), l.WantedWidth, Px(44f));
                b.Link = l;
                b.Label = l;
            }
            else b.Label = list.Text(Px(24f), Th.Ink, 500, M, Px(Top + 24f), ContentW, text: title);
            int pad = Basics.RimPad(Th);
            b.Row = new RecyclingRow<MediaCard>(w, h, Px(CellGap), () =>
            {
                var c = new MediaCard(Th, wide ? MediaCard.Card : MediaCard.Picture, row: true) { Radius = Px(10f), BarRoom = wide };
                c.Ok = () =>
                {
                    if (!(c.Payload is MediaItem it)) return;
                    if (wide) Act.PlayMedia(it.Id, c);
                    else Navi.Pages.WatchPages.OpenItem(Host, it);
                };
                c.LongOk = () =>
                {
                    if (c.Payload is MediaItem it)
                        Navi.Pages.WatchPages.Options(Host, c, it, wide ? Navi.Pages.WatchPages.Context.Continue : Navi.Pages.WatchPages.Context.None, Load);
                };
                c.Keys = k => k == "Up" && (b.Link != null && b.Link.Visibility && RequestFocus(b.Link) || Above(b)) || k == "Down" && Below(b);
                return c;
            }, (c, i) => Bind(c, i < b.Items.Count ? b.Items[i] : null, wide, w, h));
            list.Put(b.Row, M - pad, Px(Top + LabelH) - pad, ContentW + 2 * pad, h + 2 * pad);
            return b;
        }

        void Bind(MediaCard c, MediaItem item, bool wide, float w, float h)
        {
            bool same = item != null && ReferenceEquals(c.Payload, item);
            c.Payload = item;
            c.Title = item == null ? "" : wide ? item.SeriesName ?? item.Title : item.Title;
            if (wide) c.Subtitle = item == null ? "" : item.Kind == MediaKind.Episode ? Navi.Pages.MediaText.EpisodeLine(item) : Navi.Pages.MediaText.Left(item);
            c.Progress = wide ? FocusWatchViews.Progress(item) : -1f;
            if (same && c.Image != null) return;
            var kind = wide ? ImageKind.Card : ImageKind.Poster;
            c.LoadPicture(item?.Image(kind, (int)w), (int)w, (int)h, f => c.Image = f);
        }

        /// <summary>The sections that exist now: the rows of Filme and Serien follow them.</summary>
        public void SyncSections()
        {
            var now = FocusWatchScreen.Destinations().Select(d => d.Key).ToList();
            if (now.SequenceEqual(sections) && blocks.Any(b => b.Wanted)) return;
            sections = now;
            foreach (var b in blocks) b.Wanted = b.Key == Continue ? now.Contains(FocusWatchScreen.Movies) || now.Contains(FocusWatchScreen.Series) : now.Contains(b.Key);
            Arrange();
        }

        /// <summary>The rows that show, one under the other (an empty one takes no room).</summary>
        void Arrange()
        {
            float y = Top;
            int pad = Basics.RimPad(Th);
            foreach (var b in blocks)
            {
                bool on = b.Shows && !statusShown;
                b.Label.Show(on);
                b.Row.Show(on);
                if (!on) continue;
                b.TopY = y;
                if (b.Link != null) list.Move(b.Link, M - Px(14f), Px(y - 6f));
                else ((BaselineText)b.Label).Place(M, Px(y + 24f), ContentW);
                int ry = (int)(Px(y + LabelH) - pad);
                if (b.Row.PositionY != ry) b.Row.PositionY = ry;
                y += b.H + Gap;
            }
            list.Refade();
        }

        /// <summary>Asks every row's titles (the library's cache answers at once when it has them).</summary>
        public void Load()
        {
            int r = ++req;
            loadedChanges = MediaRepo.Changes;
            var lib = MediaRepo.Status();
            if (lib == null)
            {
                ShowStatus(T("watch.none"), T("status.no_service"), T("watch.none_text"), T("settings.cat.services_access"), () => Act.Kit.OpenServices(Act));
                return;
            }
            if (!lib.Ready)
            {
                ShowStatus(T("watch.none"), lib.Text, T("watch.none_text"), T("status.setup", lib.Name), () => Act.Open(lib.SetupRoute));
                return;
            }
            if (statusShown) { statusShown = false; status.Hide(); Arrange(); }
            foreach (var b in blocks)
            {
                var block = b;
                Action<IReadOnlyList<MediaItem>> set = l =>
                {
                    if (r != req || !HasBody()) return;
                    bool had = Content != null;
                    block.Items = l ?? new MediaItem[0];
                    block.Row.SetCount(block.Items.Count);
                    block.Row.Rebind();
                    Arrange();
                    if (art == null && block.Items.Count > 0) SetArt(block.Items[0]);
                    if (!had && Content != null && IsShown && Unchosen()) ClaimFocus(Act.Focused);
                };
                switch (b.Key)
                {
                    case Continue: MediaRepo.ContinueWatching(set); break;
                    case FocusWatchScreen.Movies: MediaRepo.Newest(MediaKind.Movie, set); break;
                    case FocusWatchScreen.Series: MediaRepo.Newest(MediaKind.Series, set); break;
                }
            }
        }

        /// <summary>Back on the page (after playing, a mark): the rows follow.</summary>
        public void Refresh()
        {
            if (loadedChanges != MediaRepo.Changes || statusShown || blocks.All(b => b.Items.Count == 0)) Load();
        }

        /// <summary>Back on this view from one above it (a title played or marked there, Android fe5a30f): the rows follow.</summary>
        public override void OnShown() => Refresh();

        /// <summary>The library changed while the rows are on top (the player's stop came after Navi was back): they follow.</summary>
        public override void LibraryChanged()
        {
            if (loadedChanges != MediaRepo.Changes) Load();
        }

        void ShowStatus(string hero, string meta, string text, string action, Action onAction)
        {
            statusShown = true;
            status.Bind(hero, meta, text, action, onAction);
            status.Show();
            Arrange();
            if (IsShown && Unchosen()) RequestFocus(status.Primary);
        }

        bool Above(Block b)
        {
            var prev = blocks.Take(blocks.IndexOf(b)).LastOrDefault(x => x.Shows);
            if (prev != null) return prev.Row.FocusCurrent();
            list.To(0, animate: true);
            return Basics.FocusShown(Act.Kit.SectionPart());
        }

        bool Below(Block b)
        {
            var next = blocks.Skip(blocks.IndexOf(b) + 1).FirstOrDefault(x => x.Shows);
            return next == null || next.Row.FocusCurrent();
        }

        /// <summary>The focus moved: the list scrolls to its row, the colour field follows its picture.</summary>
        public override void FocusMoved(IFocusItem item)
        {
            foreach (var b in blocks)
            {
                if (!b.Shows || !ReferenceEquals(item, b.Link) && !b.Row.Owns(item)) continue;
                list.To((int)Math.Max(0, Px(b.TopY - Top)), animate: true);
                break;
            }
            if (item is MediaCard c && c.Payload is MediaItem it) SetArt(it);
        }

        void SetArt(MediaItem item)
        {
            var a = FocusWatchViews.ArtOf(Th, item);
            if (a == null || a == art) return;
            art = a;
            Host.ArtChanged(this);
        }
    }

    /// <summary>
    /// A text tab (the seasons', the requests'; Android's TextTab/SeasonTab): muted; chosen in ink with a line under it;
    /// focused a solid pill with dark text. [OnSettled] runs once the focus stayed 120 ms (a season's tab loads it). A
    /// season's tab ([ticks]) carries ✓ after its name while <see cref="Seen"/> (Android fe5a30f's SeasonTab: a watched
    /// season), a small stroked tick in the label's colour; its room is taken only then.
    /// </summary>
    sealed class TextTab : FocusItem
    {
        const float TextPx = 26f;
        const int SettleMs = 120;
        /// <summary>The tick's room after the label (Android's TICK_W) and its gap to the label.</summary>
        const float TickW = 24f, TickGap = 10f;
        readonly ImageView fill;
        readonly View line;
        readonly BaselineText text;
        /// <summary>✓ of a watched season (made with a season's tab only).</summary>
        readonly ImageView tick;
        uint tickTint;
        string label = "";
        float textW;
        bool chosen, seen;
        IDisposable settle;

        public Action OnSettled;

        public TextTab(Theme th, string label = "", bool ticks = false) : base(th, bare: true)
        {
            FairyX = 0.9f;
            FairyY = 0f;
            FairyScale = 0.4f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(th.Px(28f))));
            Basics.Tint(fill, th.FocusSolid ?? th.Ink);
            fill.Hide();
            line = AddOver(Basics.Box(1, 1));
            line.BackgroundColor = Colors.C(th.Ink);
            line.Hide();
            text = AddOver(new BaselineText(th.Px(TextPx), th.Muted, 500));
            if (ticks)
            {
                tickTint = th.Muted;
                tick = AddOver(LineIcons.Picture("check", LineIcons.Chip, tickTint));
                tick.Hide();
            }
            Label = label;
        }

        public string Label
        {
            get => label;
            set
            {
                label = value ?? "";
                Name = label;
                text.Set(label);
                textW = Basics.Measure(label, Th.Px(TextPx), 500);
                PlaceTick();
            }
        }

        /// <summary>A watched season: ✓ after the label (a season's tab only).</summary>
        public bool Seen
        {
            get => seen;
            set { if (tick == null || value == seen) return; seen = value; PlaceTick(); }
        }

        /// <summary>The width it wants for [s] (its label and 16 px each side, and the tick's room while <see cref="Seen"/>).</summary>
        public float WantedWidth(string s = null) =>
            Basics.Measure(s ?? label, Th.Px(TextPx), 500) + Th.Px(32f) + (seen ? Th.Px(TickW) : 0f);

        void PlaceTick()
        {
            if (tick == null) return;
            if (!seen) { tick.Hide(); return; }
            // The tick's middle on the box's middle, TickGap after the label (Android: 14 px wide from there).
            LineIcons.Centre(tick, LineIcons.Chip, BoxX + Th.Px(16f) + textW + Th.Px(TickGap + 7f), BoxY + BoxH / 2);
            tick.Show();
        }

        public bool Chosen
        {
            get => chosen;
            set { if (value == chosen) return; chosen = value; Restyle(); }
        }

        protected override void Sized()
        {
            Radius = BoxH / 2;
            Basics.SetNinePatch(fill, Basics.Fill(Radius));
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            Basics.Frame(line, BoxX + Th.Px(16f), BoxY + BoxH - Th.Px(4f), Math.Max(1f, BoxW - Th.Px(32f)), Th.Px(3f));
            text.Place(BoxX + Th.Px(16f), BoxY + BoxH / 2 + Th.Px(TextPx) * 0.36f, Math.Max(1f, BoxW - Th.Px(16f)));
            PlaceTick();
            Restyle();
        }

        protected override void OnFocus(bool on)
        {
            Restyle();
            settle?.Dispose();
            settle = null;
            if (on && OnSettled != null)
                settle = MainTimer.After(SettleMs, () => Ui.Safe("tab settled", () => { settle = null; if (Focused && HasBody()) OnSettled?.Invoke(); }));
        }

        void Restyle()
        {
            if (Focused) fill.Show(); else fill.Hide();
            if (chosen && !Focused) line.Show(); else line.Hide();
            uint c = Focused ? (Th.FocusSolid.HasValue ? Th.FocusInk : Th.Light) : chosen ? Th.Ink : Th.Muted;
            text.Color = c;
            if (tick != null && c != tickTint) { tickTint = c; Basics.Tint(tick, c); }
        }
    }
}
