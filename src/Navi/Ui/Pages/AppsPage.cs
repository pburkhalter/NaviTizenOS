using System;
using System.Linq;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Summary;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>Klar's Apps (Android's ui/pages/AppsPage.kt, owner 2026-12-04, draft b6): one view, <see cref="AppsPage"/>.</summary>
    sealed class AppsScreen : StackScreen
    {
        readonly AppsPage page;

        public AppsScreen(IPageHost host, Theme th) : base(host, th)
        {
            page = new AppsPage(this);
            Begin(page);
        }

        public override string Key => Nav.Apps;

        public override void Prepare() => page.Load();

        /// <summary>A long OK on a tile opens its options: the sheet is built ahead with the page.</summary>
        protected override bool HasOptions => true;
    }

    /// <summary>
    /// Klar's Apps page (draft `docs/design/apps/b6-klar.jpg`): „‹ Zurück“, „Apps · Wähle eine App.“, the stage as a rounded
    /// picture card (the live TV app: the design's landscape with what runs; any other app: the placeholder gradient with
    /// the app's icon at the right — Tizen's apps bring an icon, no banner), its words and buttons on the card, then „Deine
    /// Apps“ in Klar's rim, the focused app's name under it.
    /// </summary>
    sealed class AppsPage : AppsBase
    {
        /// <summary>pages_apps.py klar(): the stage 400 tall from 262, the row 290 × 163 from 772, 26 apart.</summary>
        const float CardTop = 262f, CardH = 400f, RowTop = 772f, TileW = 290f, TileH = 163f, TileGap = 26f, Room = 40f;

        readonly BackButton backItem;
        readonly StageCard card;
        readonly StageCopy copy;
        readonly TextButton primary, guide;
        readonly RecyclingRow<AppTile> row;
        readonly BaselineText name;
        string shownId;

        public AppsPage(IStackHost host) : base(host)
        {
            backItem = this.Back();
            Heading(T("nav.apps"), T("apps.subtitle"));
            card = Put(new StageCard(Th), M, Px(CardTop), ContentW, Px(CardH));
            copy = Put(new StageCopy(Th, new StageCopy.Style
            {
                Chip = Px(44f), ChipText = Px(22f), ChipGap = Px(14f),
                Kind = Px(22f), KindTop = Px(24f),
                Title = Px(62f), TitleTop = Px(60f), TitleTopAfterKind = Px(96f), TitleLine = Px(74f),
                Meta = Px(23f), MetaGap = Px(8f),
                BarW = Px(380f), BarH = Px(5f), BarGap = Px(18f),
                Next = Px(21f), NextGap = Px(12f),
                ActionsGap = Px(30f),
                Ink = Th.Light, Soft = 0xE6FFFFFF, Muted = 0xB3FFFFFF, Accent = Th.On, Track = 0x59FFFFFF,
                ChipFill = 0x33FFFFFF, ArrangeTitle = Px(58f), Paragraph = Px(24f),
            }), M + Px(56f), Px(CardTop + 46f), ContentW - Px(112f), Px(330f));
            copy.SetWidth(ContentW - Px(112f));
            Text(Px(24f), Th.Ink, 700, M, Px(750f), Px(600f), text: T("apps.yours"));
            row = MakeRow(Px(TileW), Px(TileH), Px(TileGap), 1f, (int)Px(Room));
            int pad = Basics.RimPad(Th), room = (int)Px(Room);
            Put(row, M - pad, Px(RowTop) - pad - room, Th.CanvasW * Th.Scale - M + pad, Px(TileH) + 2 * pad + room);
            name = Text(Px(22f), Th.Ink, 700, M, Px(973f), Px(600f));
            primary = new TextButton(Th, "", primary: false, play: true, inverse: true);
            guide = new TextButton(Th, T("apps.guide"), primary: false, inverse: true);
            foreach (var b in new[] { primary, guide })
            {
                Item(b, M, Px(CardTop), Px(200f), Th.ButtonHeight);
                b.Keys = k => k == "Down" && ToRow();
                b.Hide();
            }
            primary.Ok = () => { if (Current() is AppItem a) Open(a, primary); };
            guide.Ok = OpenGuide;
        }

        protected override RecyclingRow<AppTile> Row => row;

        public override string Crumb => Nav.Get(Nav.Apps)?.Title();

        protected override IFocusItem Fallback => backItem;

        protected override IFocusItem StageFirst() => primary.Visibility ? primary : null;

        protected override void ShowStage(AppItem item)
        {
            if (item == null)
            {
                copy.Bind(new StageCopy.Model { Title = T("apps.none") });
                primary.Hide();
                guide.Hide();
                name.Set("");
                return;
            }
            if (item.Live) AskLive(item);
            var l = item.Live ? Live : null;
            var p = l?.Now;
            long now = Clock.NowMs;
            copy.Bind(l != null ? new StageCopy.Model
            {
                Chip = T("apps.live_chip", item.Label, l.Channel.Name), ChipLive = true,
                Title = p?.Title ?? l.Channel.Name,
                Meta = new[] { string.Join(" · ", new[]
                {
                    string.IsNullOrWhiteSpace(p?.Subtitle) ? null : p.Subtitle,
                    p == null ? null : TimeText.Clock(p.Start) + " – " + TimeText.Clock(p.End),
                    p == null ? null : T("apps.live_left", Math.Max(1, (p.End - now) / 60_000L)),
                }.Where(x => x != null)) },
                Progress = p == null ? -1f : (float)(now - p.Start) / (p.End - p.Start),
            } : new StageCopy.Model { Chip = AppsRepo.Kind(item), Title = item.Label, Meta = new[] { string.Join(" · ", AppsRepo.OpenedParts(item.Id)) } });
            primary.Label = l != null ? T("apps.live_resume", l.Channel.Name) : T("apps.open");
            float top = Px(CardTop + 46f) + copy.ActionsTop, x = M + Px(56f);
            Move(primary, x, top);
            Resize(primary, primary.WidthFor());
            primary.Show();
            if (item.Live)
            {
                Move(guide, x + primary.WidthFor() + Px(16f), top);
                Resize(guide, guide.WidthFor());
                guide.Show();
            }
            else guide.Hide();
            card.Show(item, p?.Image);
            Chip(item);
            name.Set(item.Label);
            PlaceName();
        }

        protected override void ShowArrange(AppItem item, int place, int total)
        {
            copy.Bind(new StageCopy.Model
            {
                Chip = item.Label, Title = T("apps.arrange"), Paragraph = T("apps.place", place, total),
                Keys = new (System.Collections.Generic.IReadOnlyList<string>, string)[]
                {
                    (new[] { "‹", "›" }, T("apps.keys.move")), (new[] { "OK" }, T("apps.keys.drop")),
                    (new[] { T("apps.keys.back") }, T("apps.keys.cancel")),
                },
            });
            primary.Hide();
            guide.Hide();
            name.Set("");
            Chip(item);
            card.Show(item, item.Live ? Live?.Now?.Image : null);
        }

        void Chip(AppItem item)
        {
            if (shownId == item.Id) return;
            shownId = item.Id;
            copy.Icon(item.Live ? null : Apps.Icon(item), item.Live ? "tv" : "apps");
        }

        /// <summary>The focused app's name under its tile (b6: „Live-TV“).</summary>
        void PlaceName()
        {
            if (!(Row.CellFor(Row.FocusIndex) is AppTile c)) return;
            var (cx, _) = Ui.TopLeft(c);
            var (mx, _) = Ui.TopLeft(this);
            name.PositionX = (int)(cx - mx + c.Pad);
        }

        public override void FocusMoved(IFocusItem item)
        {
            if (item is AppTile) PlaceName();
        }

        /// <summary>
        /// The stage card (b6: radius 30): its picture covering it — the live TV app's still of what runs (the guide's,
        /// Android fe5a30f), else its landscape; any other app the placeholder gradient with its icon at the right — under a
        /// shade from the left, so the light words stay readable.
        /// </summary>
        sealed class StageCard : FixedLayer, ISized
        {
            readonly Theme th;
            readonly RoundImage picture;
            readonly ImageView mark, shade;
            int w, h;
            string shown;
            int asked;
            ImageCache.Request stillRequest;

            public StageCard(Theme th)
            {
                this.th = th;
                picture = new RoundImage();
                Add(picture);
                mark = Basics.Placed(new ImageView());
                mark.Hide();
                Add(mark);
                shade = Basics.Placed(new ImageView());
                Add(shade);
            }

            public void SetSize(int w, int h)
            {
                if (w == this.w && h == this.h) return;
                this.w = w;
                this.h = h;
                Size2D = new Size2D(w, h);
                picture.Shape(w, h, th.Px(30f), th.PlaceholderTop, th.PlaceholderBottom);
                Basics.Frame(shade, 0, 0, w, h);
                int ww = w, hh = h, ask = ++asked;
                float r = th.Px(30f);
                // The shade from the left (0xD9 of the design's night blue to clear at 62 %), baked once on a worker.
                Shapes.Get(() => Shapes.Painted("apps_stage_shade", ww, hh, r, (u, v) =>
                    ((uint)(0xD9 * Math.Max(0f, 1f - u / 0.62f)) << 24) | 0x1B1446u), f => { if (ask == asked && HasBody()) shade.ResourceUrl = f; });
                shown = null;
                if (last != null) Show(last, lastStill);
            }

            AppItem last;
            string lastStill;

            /// <summary>[item]'s picture: the live TV app's [still] of what runs (else, or when it fails, the landscape), any other app's icon.</summary>
            public void Show(AppItem item, string still)
            {
                last = item;
                lastStill = still;
                var key = item.Live ? "live|" + still : item.Id + "|" + (item.Icon ?? "");
                if (key == shown || w == 0) return;
                shown = key;
                stillRequest?.Cancel();
                stillRequest = null;
                if (item.Live)
                {
                    mark.Hide();
                    var landscape = ImageCache.LocalFile(AppsSummary.LivePicture);
                    if (still == null) { picture.Set(landscape); return; }
                    // The still shown once fetched (the picture before stays until then).
                    stillRequest = ImageCache.Load(still, w, h, false, f =>
                    {
                        stillRequest = null;
                        if (HasBody() && shown == key) picture.Set(f ?? landscape);
                    });
                    return;
                }
                picture.Set(null);
                var icon = Apps.Icon(item);
                if (icon == null) { mark.Hide(); return; }
                // The icon in the right part (b6's banner box: from 58 % of the width, 56 % of the height, centred).
                float mh = h * 0.56f;
                mark.ResourceUrl = icon;
                Basics.Frame(mark, w * 0.58f + (mh * 16 / 9 - mh) / 2, (h - mh) / 2, mh, mh);
                mark.Show();
            }
        }
    }
}
