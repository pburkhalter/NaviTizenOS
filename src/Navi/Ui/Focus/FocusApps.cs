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

namespace Navi.Focus
{
    /// <summary>Fokus's Apps (Android's ui/focus/FocusApps.kt, owner 2026-12-04, variant B „Bühne“): one view, <see cref="FocusAppsPage"/>.</summary>
    sealed class FocusAppsScreen : StackScreen
    {
        readonly FocusAppsPage page;

        public FocusAppsScreen(IPageHost host, Theme th) : base(host, th)
        {
            page = new FocusAppsPage(this);
            Begin(page);
        }

        public override string Key => Nav.Apps;

        public override void Prepare() => page.Load();

        protected override bool HasOptions => true;
    }

    /// <summary>
    /// Fokus's Apps page (drafts `docs/design/apps/` b1–b4, b7): the focused app's stage over the page — the operator's TV
    /// app with what runs on the channel watched last (b1: the design's landscape sharp at the right, fading into the page
    /// towards the words and the row); any other app its icon as a card at the right content edge over the colour field of
    /// its picture (b7: Tizen's apps bring an icon, no banner) — its words and buttons, then „Deine Apps“: one row of tiles
    /// 300 × 169, the focused one lifted 3.5 % with the rim, its name and kind under it, and the keys' hint at the bottom.
    /// </summary>
    sealed class FocusAppsPage : AppsBase
    {
        const float CopyTop = 196f, ButtonH = 60f, RowTop = 780f, TileW = 300f, TileH = 169f, TileGap = 30f;
        /// <summary>pages_apps.py `.ban.focus`: scale(1.035).</summary>
        const float Lift = 1.035f;
        /// <summary>Room above the row's tiles for arranging (the tile rises 32 px).</summary>
        const float Room = 44f;
        /// <summary>b7: the card (pages_apps.py `.card-stage`: 560 × 315, radius 22).</summary>
        const float CardW = 560f, CardH = 315f;
        const int FadeMs = 200;
        /// <summary>b1: the live stage picture's area at the right (70 % of the width, 76 % of the height).</summary>
        const float StageW = 0.70f, StageH = 0.76f;

        string art;
        readonly StageCopy copy;
        readonly FButton primary, guide, more;
        readonly RecyclingRow<AppTile> row;
        readonly BaselineText name, kindText;
        /// <summary>b7: the app's icon card (a tile that reads only), faded in once bound.</summary>
        readonly AppTile card;
        Animation cardFade;
        string cardId;
        /// <summary>
        /// b1: the broadcast's still (the guide's, Android fe5a30f; else the landscape) at the right, masked towards the
        /// words and the row; the header's band shaded.
        /// </summary>
        readonly ImageView stage, topShade;
        bool stageSet;
        /// <summary>The stage's mask (baked once), the picture asked for and the local file shown (or to show once the mask is there).</summary>
        string stageMask, stageUrl, stageFile, stageShown;
        ImageCache.Request stageRequest;
        string shownId;

        public FocusAppsPage(IStackHost host) : base(host)
        {
            int sw = (int)(Th.CanvasW * Th.Scale * StageW), sh = (int)(1080 * Th.Scale * StageH);
            stage = Put(Basics.Placed(new ImageView()), Th.CanvasW * Th.Scale - sw, 0, sw, sh);
            stage.Hide();
            topShade = Put(Basics.Placed(new ImageView()), 0, 0, Th.CanvasW * Th.Scale, (int)(1080 * Th.Scale * 0.22f));
            topShade.Hide();
            copy = Put(new StageCopy(Th, new StageCopy.Style
            {
                Chip = Px(52f), ChipText = Px(24f), ChipGap = Px(16f),
                Kind = Px(22f), KindTop = Px(34f),
                Title = Px(84f), TitleTop = Px(96f), TitleTopAfterKind = Px(124f), TitleLine = Px(86f),
                Meta = Px(22f), MetaGap = Px(18f),
                BarW = Px(420f), BarH = Px(4f), BarGap = Px(22f),
                Next = Px(21f), NextGap = Px(16f),
                ActionsGap = Px(40f),
                Ink = Th.Ink, Soft = (Th.Ink & 0x00FFFFFF) | 0xD6000000, Muted = Th.Muted, Accent = Th.On, Track = Th.Track,
                ChipFill = Th.Calm, ArrangeTitle = Px(72f), Paragraph = Px(26f),
            }), M, Px(CopyTop), Px(1100f), Px(460f));
            copy.SetWidth(Px(1100f));
            card = Put(new AppTile(Th) { CanFocus = false }, Right - Px(CardW), Px(CopyTop), Px(CardW), Px(CardH));
            card.Opacity = 0f;
            Text(Px(22f), Th.Muted, 400, M, Px(762f), Px(600f), text: T("apps.yours"));
            Text(Px(19f), (Th.Muted & 0x00FFFFFF) | 0xA6000000, 400, M, Px(1029f), Px(1200f), text: T("apps.hint"));
            int pad = Basics.RimPad(Th), room = (int)Px(Room);
            row = MakeRow(Px(TileW), Px(TileH), Px(TileGap), Lift, room);
            Put(row, M - pad, Px(RowTop) - pad - room, Th.CanvasW * Th.Scale - M + pad, Px(TileH) + 2 * pad + room);
            name = Text(Px(22f), Th.Ink, 500, M, Px(990f), Px(600f));
            kindText = Text(Px(20f), Th.Muted, 400, M, Px(990f), Px(400f));
            primary = new FButton(Th, "", "play_fill");
            guide = new FButton(Th, T("apps.guide"), "list");
            more = new MoreRound(Th) { Name = T("apps.more") };
            foreach (var b in new[] { primary, guide, more })
            {
                Item(b, M, Px(CopyTop), Px(200f), Px(ButtonH));
                b.Keys = k => k == "Down" && ToRow();
                b.Hide();
            }
            primary.Ok = () => { if (Current() is AppItem a) Open(a, primary); };
            guide.Ok = OpenGuide;
            more.Ok = () => { if (Current() is AppItem a) Options(a, more); };
        }

        protected override RecyclingRow<AppTile> Row => row;

        public override string Art => art;

        public override string Crumb => Nav.Get(Nav.Apps)?.Title();

        protected override IFocusItem StageFirst() => primary.Visibility ? primary : null;

        protected override void ShowStage(AppItem item)
        {
            if (item == null)
            {
                copy.Bind(new StageCopy.Model { Title = T("apps.none") });
                foreach (var b in new[] { primary, guide, more }) b.Hide();
                name.Set("");
                kindText.Set("");
                BindCard(null);
                Stage(false, null);
                return;
            }
            if (item.Live) AskLive(item);
            var l = item.Live ? Live : null;
            var p = l?.Now;
            long now = Clock.NowMs;
            var opened = AppsRepo.OpenedParts(item.Id);
            copy.Bind(l != null ? new StageCopy.Model
            {
                Chip = item.Label,
                Kind = p != null ? T("apps.live_now", l.Channel.Name, TimeText.Clock(p.Start), TimeText.Clock(p.End)) : T("apps.live_on", l.Channel.Name),
                KindLive = true,
                Title = p?.Title ?? l.Channel.Name,
                Meta = new[]
                {
                    string.IsNullOrWhiteSpace(p?.Subtitle) ? null : p.Subtitle,
                    p == null ? null : T("apps.live_left", Math.Max(1, (p.End - now) / 60_000L)),
                    opened.FirstOrDefault(),
                }.Where(x => x != null).ToList(),
                Progress = p == null ? -1f : (float)(now - p.Start) / (p.End - p.Start),
                Next = l.Next == null ? "" : T("apps.live_next", l.Next.Title, TimeText.Clock(l.Next.Start)),
            } : new StageCopy.Model { Chip = AppsRepo.Kind(item), Title = item.Label, Meta = opened });
            primary.Label = l != null ? T("apps.live_resume", l.Channel.Name) : T("apps.open");
            primary.Icon = item.Live ? "play_fill" : "arrow_forward";
            LayoutButtons(item.Live);
            Chip(item);
            Caption(item);
            StageArt(item);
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
            foreach (var b in new[] { primary, guide, more }) b.Hide();
            name.Set("");
            kindText.Set("");
            Chip(item);
            StageArt(item);
        }

        /// <summary>The buttons under the words (their row moves with the words' height: b1 at 556, b2 at 461).</summary>
        void LayoutButtons(bool live)
        {
            float top = Px(CopyTop) + copy.ActionsTop, x = M, h = Px(ButtonH);
            foreach (var b in new[] { primary, guide, more })
            {
                if (b == guide && !live) { b.Hide(); continue; }
                float w = b == more ? h : b.WantedWidth(h);
                Move(b, x, top);
                Resize(b, w);
                b.Show();
                x += w + Px(16f);
            }
        }

        void Chip(AppItem item)
        {
            if (shownId == item.Id) return;
            shownId = item.Id;
            copy.Icon(item.Live ? null : Apps.Icon(item), item.Live ? "tv" : "apps");
        }

        /// <summary>The app's name and kind under its tile (b1: „Live-TV  Fernsehen“).</summary>
        void Caption(AppItem item)
        {
            name.Set(item.Label);
            kindText.Set(AppsRepo.Kind(item));
            PlaceCaption();
        }

        void PlaceCaption()
        {
            if (!(Row.CellFor(Row.FocusIndex) is AppTile c)) return;
            var (cx, _) = Ui.TopLeft(c);
            var (mx, _) = Ui.TopLeft(this);
            int x = (int)(cx - mx + c.Pad);
            name.PositionX = x;
            kindText.PositionX = x + (int)(Basics.Measure(name.Shown ?? "", Px(22f), 500) + Px(10f));
        }

        public override void FocusMoved(IFocusItem item)
        {
            if (item is AppTile) PlaceCaption();
        }

        /// <summary>
        /// The stage behind the page: the colour field of the app's picture (the background follows once the focus rests,
        /// FocusKit's rule), the live TV app's landscape sharp at the right, another app's card; the neighbours' fields are
        /// baked ahead.
        /// </summary>
        void StageArt(AppItem item)
        {
            var a = ArtOf(item);
            Stage(item.Live, item.Live ? Live?.Now?.Image : null);
            BindCard(item.Live ? null : item);
            if (a == art) return;
            art = a;
            Host.ArtChanged(this);
            int i = Row.FocusIndex;
            foreach (int j in new[] { i + 1, i - 1 })
                if (j >= 0 && j < Items.Count && ArtOf(Items[j]) is string n) Act.WarmBackground(n);
        }

        /// <summary>
        /// The live TV app's stage picture's field (the broadcast's still once known, else the landscape), else the app's
        /// icon as the page's colour field; null: the page's own.
        /// </summary>
        string ArtOf(AppItem item) =>
            item.Live ? ThemeArt.Img + (Live?.Now?.Image ?? AppsSummary.LivePicture) : item.Icon == null ? null : ThemeArt.Img + item.Icon;

        /// <summary>
        /// b1's picture through a mask (clear towards the words, the row's band; made at the first live stage): [still], the
        /// broadcast's (fetched through <see cref="ImageCache"/> at the stage's size), else or when it fails the landscape.
        /// The picture shown stays until the next one is there.
        /// </summary>
        void Stage(bool on, string still)
        {
            if (!on) { stage.Hide(); topShade.Hide(); return; }
            int w = stage.Size2D.Width, h = stage.Size2D.Height;
            if (!stageSet)
            {
                stageSet = true;
                // pages_apps.py B_STYLE .stage::after: clear at the area's left edge, solid from 72 % of the screen; the
                // lower part into the field from 55 % of its height.
                Shapes.Get(() => Shapes.Painted("apps_stage_mask", w, h, 0f, (u, v) =>
                {
                    float x = Math.Min(1f, u * StageW / 0.42f), y = Math.Min(1f, Math.Max(0f, (1f - v) / 0.45f));
                    return (uint)(255 * x * y) << 24 | 0xFFFFFFu;
                }), mask =>
                {
                    if (!HasBody()) return;
                    stageMask = mask;
                    ShowStagePicture();
                });
                int tw = topShade.Size2D.Width, th = topShade.Size2D.Height;
                Shapes.Get(() => Basics.Vertical(tw, th, 0f, 0x8C0B0C0E, 0x000B0C0E), f => { if (HasBody()) topShade.ResourceUrl = f; });
            }
            var u = still ?? AppsSummary.LivePicture;
            if (u != stageUrl)
            {
                stageUrl = u;
                stageRequest?.Cancel();
                stageRequest = ImageCache.Load(u, w, h, false, f =>
                {
                    stageRequest = null;
                    if (!HasBody() || u != stageUrl) return;
                    stageFile = f ?? ImageCache.LocalFile(AppsSummary.LivePicture);
                    ShowStagePicture();
                });
            }
            stage.Show();
            topShade.Show();
        }

        /// <summary>The stage's picture through its mask, once both are there (a new file only).</summary>
        void ShowStagePicture()
        {
            var file = stageFile;
            if (stageMask == null || file == null || file == stageShown) return;
            stageShown = file;
            var map = new PropertyMap();
            map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.Image));
            map.Add(ImageVisualProperty.URL, new PropertyValue(file));
            map.Add(ImageVisualProperty.DesiredWidth, new PropertyValue(stage.Size2D.Width));
            map.Add(ImageVisualProperty.DesiredHeight, new PropertyValue(stage.Size2D.Height));
            map.Add(ImageVisualProperty.FittingMode, new PropertyValue((int)FittingModeType.ScaleToFill));
            map.Add(ImageVisualProperty.AlphaMaskURL, new PropertyValue(stageMask));
            map.Add(ImageVisualProperty.CropToMask, new PropertyValue(false));
            stage.Image = map;
        }

        /// <summary>
        /// „…“ (Android's FRound with ic_more_horiz, an icon Tizen has not baked): three dots on the round pill, in the ink,
        /// the focused ink on the solid fill.
        /// </summary>
        sealed class MoreRound : FButton
        {
            readonly ImageView[] dots = new ImageView[3];

            public MoreRound(Theme th) : base(th, "")
            {
                FairyX = 0.85f;
                FairyScale = 0.36f;
                for (int i = 0; i < dots.Length; i++)
                {
                    dots[i] = AddOver(Basics.NinePatch(Basics.Fill(th.Px(3f))));
                    Basics.Tint(dots[i], th.Ink);
                }
            }

            protected override void Sized()
            {
                base.Sized();
                float d = Th.Px(6f), gap = Th.Px(5f), x = BoxX + BoxW / 2 - (3 * d + 2 * gap) / 2, y = BoxY + BoxH / 2 - d / 2;
                for (int i = 0; i < dots.Length; i++) Basics.Frame(dots[i], x + i * (d + gap), y, d, d);
            }

            protected override void OnFocus(bool on)
            {
                base.OnFocus(on);
                foreach (var dot in dots) Basics.Tint(dot, on ? FocusedInk : Th.Ink);
            }
        }

        /// <summary>b7: [item]'s card (none for the live TV app, whose stage is its programme); fades in.</summary>
        void BindCard(AppItem item)
        {
            var id = item?.Id;
            if (id == cardId) return;
            cardId = id;
            if (cardFade == null) cardFade = new Animation(FadeMs);
            else { cardFade.Stop(); cardFade.Clear(); }
            cardFade.Duration = FadeMs;
            if (item == null) { cardFade.AnimateTo(card, "Opacity", 0f); cardFade.Play(); return; }
            card.Item = item;
            card.Opacity = 0f;
            cardFade.AnimateTo(card, "Opacity", 1f);
            cardFade.Play();
        }
    }
}
