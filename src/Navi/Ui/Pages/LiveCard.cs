using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Navigation;
using Navi.Core.Summary;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Pages
{
    /// <summary>
    /// Start style "cards" in the design (Android's ui/pages/LiveCard.kt; docs/navigation.md → Start styles):
    /// one live card per Start entry, every card the same structure (owner 2026-11-28: „sauberes Layout“; the design's card
    /// system, variant A, `card_varianten.py`, `card_interaktiv.py`, `wetterkarten.py`): the destination's title and a
    /// status line, a picture stage, two text lines under it and an action row at the bottom. The stage shows the content's
    /// picture centre-cropped (Ansehen's backdrop with its progress, Spielen's console, Zuhause's weather picture), Musik's
    /// cover square at its left, or the destination's own art without data. The action row: „Weiter ansehen ›“ (OK plays
    /// on, the Start page does that), ⏮ ⏯ ⏭, „Konsole öffnen ›“, Zuhause's two mini tiles (label, value, ›) or without
    /// favourites „Favoriten wählen ›“; a card without data has none. The live data (<see cref="DestinationSummary"/> from the
    /// <see cref="SummaryPoller"/>). Colours and controls as before that layout (owner 2026-11-28: „farblich wie zuvor“,
    /// Android e1372bb): the card `chosen`, texts ink and `muted`, controls `calm`, focused `focus_fill` with the rim, an
    /// active mini tile `primary`.
    ///
    /// Views: this layer holds the card (<see cref="Face"/>) and its inner controls (items on top). Tizen: the face is
    /// retained views (Android draws it in one display list): the surface, the title, the status line and the stage are made
    /// with the card, the two text lines in a calm frame after it (usually before the first answer), the progress with the
    /// first summary that has one; a bind that needs views runs in calm frames (<see cref="Ui.Later"/>: S3's rule, no views
    /// in a key's frame) one step at a time — the face, then each new control in a step of its own, the old controls
    /// swapped out with the last (review 2026-11-28: the first bind was one step of 80–100 ms per card on the Q60R); a data
    /// change only sets texts and pictures.
    /// Keys: Left/Right on the card go to the next card, Down enters the controls (⏯ on Musik), Left/Right
    /// move between them and past the ends to the neighbouring card, Up returns to the card (Back too:
    /// <see cref="StartScreen.OnBack"/>).
    /// </summary>
    sealed class LiveCard : FixedLayer
    {
        /// <summary>
        /// Design px from the card's top left (the Pillow scripts place a text's ascender line at its y; the baselines are
        /// <see cref="Base"/>): side padding, the header's two lines, the stage, the two lines under it, the action row.
        /// </summary>
        const float P = 28f, TitleTop = 27f, StatusTop = 64f, StageTop = 105f, StageH = 198f, MainTop = 320f, DetailTop = 359f,
            RowTop = 446f, RowH = 76f, RowPad = 24f, Key = 64f, KeyStep = 117f, TileGap = 12f;
        /// <summary>Text sizes (design px): the title, the status and second line, the main line.</summary>
        const float TitleSize = 28f, SmallSize = 21f, MainSize = 29f;
        static readonly IReadOnlyList<SummaryAction> NoActions = new SummaryAction[0];

        readonly Theme th;
        public readonly StartEntry Entry;
        /// <summary>Its place among Start's cards (the design's card cycle for a card without art of its own).</summary>
        readonly int index;
        /// <summary>The card's width (px, without the rim's room).</summary>
        readonly float w;
        /// <summary>The face of the card [d] places to the side (−1 left, +1 right), or null at the ends.</summary>
        readonly Func<int, IFocusItem> neighbour;
        /// <summary>OK on an inner control: its <see cref="SummaryAction.Id"/> for <see cref="Entry"/>'s summary, and the control.</summary>
        readonly Action<string, string, View> perform;
        /// <summary>A summary was bound or the stage's picture came (or failed): Start checks whether it is loaded.</summary>
        readonly Action onLoad;
        public readonly CardFace Face;
        readonly List<LiveControl> ctrl = new List<LiveControl>();
        /// <summary>The newest summary while a bind waits for a calm frame.</summary>
        DestinationSummary pending;
        bool queued, dropped;
        /// <summary>A bind in steps (<see cref="Step"/>): the summary it binds, and the new controls made so far (hidden).</summary>
        DestinationSummary binding;
        IReadOnlyList<SummaryAction> making;
        readonly List<LiveControl> made = new List<LiveControl>();

        public LiveCard(Theme th, StartEntry entry, int index, float w, float h, Func<int, IFocusItem> neighbour, Action<string, string, View> perform,
            Action onLoad)
        {
            this.th = th;
            Entry = entry;
            this.index = index;
            this.w = w;
            this.neighbour = neighbour;
            this.perform = perform;
            this.onLoad = onLoad;
            Face = new CardFace(this);
            Put(Face, 0, 0, w + 2 * Face.Pad, h + 2 * Face.Pad);
            // The two text lines in a calm frame of their own, usually while the first answer is still on its way.
            Ui.Later(() => { if (!dropped && Face.HasBody()) Face.Prepare(); return false; });
            Face.Keys = k =>
            {
                switch (k)
                {
                    case "Left": Focus(neighbour(-1)); return true;
                    case "Right": Focus(neighbour(1)); return true;
                    case "Down": Focus(DownTarget()); return true;
                    default: return false;
                }
            };
        }

        /// <summary>A text whose ascender line the design puts at [top] (PIL's anchor 'la', Arial's ascender 0.905 em): its baseline.</summary>
        static float Base(float top, float size) => top + 0.905f * size;

        /// <summary>The inner controls, in order (reachable with Down from <see cref="Face"/>).</summary>
        public IReadOnlyList<IFocusItem> Controls => ctrl;

        /// <summary>[item] is the card or one of its controls.</summary>
        public bool Owns(IFocusItem item) => item?.View.GetParent() == this;

        static void Focus(IFocusItem item)
        {
            if (item != null) Basics.RequestFocus(item);
        }

        /// <summary>Its newest summary is bound and the stage's picture is shown (or there is none, or it failed).</summary>
        public bool Loaded => !queued && Face.PictureLoaded;

        /// <summary>A row of three keys (⏮ ⏯ ⏭): the middle one; otherwise the first control.</summary>
        IFocusItem DownTarget() => ctrl.Count == 3 && ctrl.All(c => c.Kind == LiveControl.Round) ? ctrl[1] : ctrl.FirstOrDefault();

        /// <summary>
        /// Live data arrived; null = nothing to show (the destination's art and subtitle). A summary that needs views the
        /// card does not have yet (its texts, the progress, other controls) is bound in calm frames, one step at a time
        /// (<see cref="Step"/>), the newest one then.
        /// </summary>
        public void Bind(DestinationSummary s)
        {
            pending = s;
            if (queued) return;
            if (!Face.NeedsViews(s) && SameControls(s?.Actions ?? NoActions)) { Apply(s); return; }
            queued = true;
            binding = null;
            Ui.Later(Step);
        }

        /// <summary>
        /// One calm step of a bind: first the face (texts; a step of its own when it makes views), then one new control a step
        /// (hidden, so the old ones work meanwhile), the swap with the last; true while steps are left. A newer summary that
        /// came meanwhile is bound after it.
        /// </summary>
        bool Step()
        {
            // Dropped, or gone with Start.
            if (dropped || !Face.HasBody()) { queued = false; DisposeMade(); return false; }
            if (binding == null && making == null)
            {
                binding = pending;
                Face.Bind(binding);
                var acts = binding?.Actions ?? NoActions;
                if (SameControls(acts))
                {
                    for (int i = 0; i < acts.Count; i++) ctrl[i].Action = acts[i];
                    return Finish();
                }
                making = acts;
                // The controls come in the next steps (the TV's /diag of 2026-12-05: a step that bound the face, made a
                // control and swapped them held the UI thread up to 193 ms): the face's texts and views are this step's.
                return true;
            }
            if (made.Count < making.Count)
            {
                var slots = Slots(making);
                int i = made.Count;
                var c = new LiveControl(this, making[i], LiveControl.KindOf(making, i));
                var r = slots[i];
                Item(c, Face.Pad + r.x, Face.Pad + r.y, r.w, r.h);
                c.Hide();
                made.Add(c);
                return true; // the swap in a step of its own (it shows them and disposes the old ones)
            }
            Swap();
            return Finish();
        }

        /// <summary>The new controls in, the old ones out; a focus on an old control keeps its place among the new ones.</summary>
        void Swap()
        {
            int focusAt = ctrl.FindIndex(c => c.Focused);
            foreach (var c in made) { c.Show(); c.Keys = k => ControlKey(c, k); }
            var old = ctrl.ToList();
            ctrl.Clear();
            ctrl.AddRange(made);
            made.Clear();
            making = null;
            if (focusAt >= 0) Focus(ctrl.Count > 0 ? ctrl[Math.Min(focusAt, ctrl.Count - 1)] : (IFocusItem)Face);
            foreach (var c in old) { Remove(c); Ui.DisposeTree(c); }
        }

        bool Finish()
        {
            var bound = binding;
            binding = null;
            making = null;
            queued = false;
            onLoad();
            // Newer data came during the steps: bound now (at once when it needs no other views).
            if (!ReferenceEquals(pending, bound)) Bind(pending);
            return false;
        }

        void DisposeMade()
        {
            foreach (var c in made) { Remove(c); Ui.DisposeTree(c); }
            made.Clear();
            making = null;
            binding = null;
        }

        /// <summary>The card left Start (another look or other entries): nothing is fetched or bound for it any more.</summary>
        public void Drop()
        {
            dropped = true;
            Face.Drop();
        }

        bool SameControls(IReadOnlyList<SummaryAction> acts)
        {
            if (acts.Count != ctrl.Count) return false;
            for (int i = 0; i < acts.Count; i++) if (acts[i].Id != ctrl[i].Action.Id || LiveControl.KindOf(acts, i) != ctrl[i].Kind) return false;
            return true;
        }

        /// <summary>A summary with the views and controls the card has: texts and pictures only, at once.</summary>
        void Apply(DestinationSummary s)
        {
            Face.Bind(s);
            var acts = s?.Actions ?? NoActions;
            for (int i = 0; i < acts.Count; i++) ctrl[i].Action = acts[i];
            onLoad();
        }

        /// <summary>
        /// Up from a control returns to the card; Left/Right move between the controls, and past the first or last one to the
        /// neighbouring card (owner 2026-11-25: the focus was caught in ⏮ ⏯ ⏭ or the light tiles until Up).
        /// </summary>
        bool ControlKey(LiveControl c, string k)
        {
            int i = ctrl.IndexOf(c);
            switch (k)
            {
                case "Up": Focus(Face); return true;
                case "Down": return true;
                case "Left": Focus(i > 0 ? ctrl[i - 1] : neighbour(-1)); return true;
                case "Right": Focus(i >= 0 && i + 1 < ctrl.Count ? ctrl[i + 1] : neighbour(1)); return true;
                default: return false;
            }
        }

        /// <summary>
        /// The controls' shapes in card coordinates, all in the action row (y 446, 76 high, 24 in from the sides): mini tiles
        /// side by side 12 apart, round keys (64) 117 apart around the card's centre, one wide button across.
        /// </summary>
        List<(float x, float y, float w, float h)> Slots(IReadOnlyList<SummaryAction> acts)
        {
            var out_ = new List<(float, float, float, float)>(acts.Count);
            int n = acts.Count;
            if (n == 0) return out_;
            float pad = th.Px(RowPad), top = th.Px(RowTop), rh = th.Px(RowH);
            if (LiveControl.KindOf(acts, 0) == LiveControl.Round)
            {
                // 117 apart, closer on a narrow card so the outer keys keep the row's side room (Android 946da06).
                float d = th.Px(Key), step = Math.Min(th.Px(KeyStep), (w - 2 * pad - d) / Math.Max(1, n - 1)), cy = top + rh / 2;
                for (int i = 0; i < n; i++) out_.Add((w / 2 + (i - (n - 1) / 2f) * step - d / 2, cy - d / 2, d, d));
                return out_;
            }
            float gap = th.Px(TileGap), tw = (w - 2 * pad - (n - 1) * gap) / n;
            for (int i = 0; i < n; i++) out_.Add((pad + i * (tw + gap), top, tw, rh));
            return out_;
        }

        // ---- the card ---------------------------------------------------------------------------------------------------

        /// <summary>
        /// The card itself: the surface, title (bold) and status line (muted) at the top, the stage, the main line and the
        /// second line under it. Every part is placed when the size changes (<see cref="Place"/>); a summary sets texts and
        /// pictures; nothing moves per frame.
        /// </summary>
        public sealed class CardFace : FocusItem
        {
            readonly LiveCard card;
            readonly ImageView bg;
            readonly BaselineText title, status;
            readonly RoundImage picture;
            // Made with the first summary (texts) and the first progress (LiveCard.Bind).
            ImageView shade, track, bar;
            BaselineText main, detail;
            DestinationSummary s;
            float picX, picY, picW, picH;
            string pictureKey = "", shadeFor = "";
            ImageCache.Request pictureReq;

            public CardFace(LiveCard card) : base(card.th)
            {
                this.card = card;
                Radius = Th.StartRadius;
                Name = card.Entry.Title;
                FairyX = 0.94f;
                FairyY = 0.03f;
                FairyScale = 0.55f;
                bg = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
                Basics.Tint(bg, Th.Chosen);
                picture = AddOver(new RoundImage());
                picture.OnReady = card.onLoad;
                title = AddOver(new BaselineText(Th.Px(TitleSize), Th.Ink, 700));
                status = AddOver(new BaselineText(Th.Px(SmallSize), Th.Muted));
                title.Set(card.Entry.Title);
            }

            /// <summary>Laid out, and the stage's picture is shown (or there is none, or it failed).</summary>
            public bool PictureLoaded => BoxW > 0 && pictureReq == null && picture.Ready;

            /// <summary>[sum] needs views this face has not made yet.</summary>
            public bool NeedsViews(DestinationSummary sum) => sum != null && (main == null || HasProgress(sum) && track == null);

            /// <summary>Ansehen's progress (a wide picture; Musik's cover shows none, as the renderings).</summary>
            static bool HasProgress(DestinationSummary sum) => sum != null && sum.Progress >= 0f && sum.ImageShape == ArtShape.Wide;

            public void Bind(DestinationSummary sum)
            {
                s = sum;
                Ui.Describe(this, sum == null ? card.Entry.Title
                    : string.Join(", ", new[] { card.Entry.Title, sum.Status, sum.Title, sum.Detail }.Where(x => x.Length > 0)));
                Make();
                Place();
            }

            /// <summary>The two text lines, ahead of the first summary (hidden until one has them).</summary>
            public void Prepare()
            {
                if (main != null) return;
                main = AddOver(new BaselineText(Th.Px(MainSize), Th.Ink, 700));
                detail = AddOver(new BaselineText(Th.Px(SmallSize), Th.Muted));
                Show(main, s != null);
                Show(detail, s != null);
            }

            /// <summary>The views the summary needs (once).</summary>
            void Make()
            {
                if (s == null) return;
                Prepare();
                if (HasProgress(s) && track == null)
                {
                    shade = AddOver(Basics.Placed(new ImageView()));
                    track = AddOver(Basics.NinePatch(Basics.Bar(5)));
                    bar = AddOver(Basics.NinePatch(Basics.Bar(5)));
                    Basics.Tint(track, Th.Calm);
                    Basics.Tint(bar, Th.Light);
                }
            }

            protected override void Sized() => Place();

            /// <summary>Where the stage's picture and the texts go for the summary and the size; loads the picture for that size.</summary>
            void Place()
            {
                if (BoxW <= 0) return;
                float p = Th.Px(P), x = BoxX + p, tw = BoxW - 2 * p;
                var sum = s;
                Basics.Frame(bg, BoxX, BoxY, BoxW, BoxH);
                title.Place(x, BoxY + Th.Px(Base(TitleTop, TitleSize)), tw);
                status.Set(sum != null && sum.Status.Length > 0 ? sum.Status : card.Entry.Subtitle);
                status.Place(x, BoxY + Th.Px(Base(StatusTop, SmallSize)), tw);
                // The stage: a wide picture across it, a cover square at its left.
                float sh = Th.Px(StageH);
                picX = x;
                picY = BoxY + Th.Px(StageTop);
                picW = sum != null && sum.ImageShape == ArtShape.Square ? sh : tw;
                picH = sh;
                Basics.Frame(picture, picX, picY, picW, picH);
                picture.Shape((int)picW, (int)picH, Th.KeyRadius, Th.Calm, Th.Calm);
                Show(main, sum != null);
                Show(detail, sum != null);
                if (sum != null)
                {
                    main.Set(sum.Title);
                    main.Place(x, BoxY + Th.Px(Base(MainTop, MainSize)), tw);
                    detail.Set(sum.Detail);
                    detail.Place(x, BoxY + Th.Px(Base(DetailTop, SmallSize)), tw);
                }
                Progress(HasProgress(sum) ? sum.Progress : -1f);
                LoadPicture();
            }

            /// <summary>Ansehen's progress: a slim bar inside the picture's bottom over a soft shade (from 45 % of its height), or none.</summary>
            void Progress(float f)
            {
                if (track == null) return;
                bool on = f >= 0f;
                Show(shade, on);
                Show(track, on);
                if (!on) { bar.Hide(); return; }
                var sk = (int)picW + "x" + (int)picH;
                Basics.Frame(shade, picX, picY, picW, picH);
                if (sk != shadeFor)
                {
                    // Known in this run at once, else from the disk (or baked) on a worker: never a bake in the card's bind.
                    shadeFor = sk;
                    int pw = (int)picW, ph = (int)picH;
                    float kr = Th.KeyRadius;
                    uint bottom = Th.ShadeBottom;
                    Shapes.Get(() => Basics.Vertical(pw, ph, kr, bottom & 0xFFFFFF, bottom, 0.45f), u => { if (shadeFor == sk && shade.HasBody()) shade.ResourceUrl = u; });
                }
                float l = picX + Th.Px(20f), r = picX + picW - Th.Px(20f), y = picY + picH - Th.Px(12f), hh = Th.Px(5f);
                Basics.Frame(track, l, y - hh, r - l, hh);
                float bw = (r - l) * Math.Max(0f, Math.Min(1f, f));
                if (bw < 1f) { bar.Hide(); return; }
                Basics.Frame(bar, l, y - hh, Math.Max(hh, bw), hh);
                bar.Show();
            }

            static void Show(View v, bool on)
            {
                if (v == null) return;
                if (on) v.Show(); else v.Hide();
            }

            /// <summary>
            /// The stage's picture at its size: the content's, else (a wide stage) the destination's own art; a cover without
            /// its picture keeps the placeholder. A new picture replaces the shown one once it is decoded (a newer summary
            /// after the first: no placeholder in between, owner 2026-11-28).
            /// </summary>
            void LoadPicture()
            {
                var sum = s;
                var url = sum?.Image ?? (sum != null && sum.ImageShape == ArtShape.Square ? null : Art());
                int pw = (int)picW, ph = (int)picH;
                // Which side of a wider picture a narrow stage keeps (the console art its right, Android 946da06).
                float align = sum?.ImageAlignX ?? 0.5f;
                var key = url == null || pw <= 0 || ph <= 0 ? "" : url + "@" + pw + "×" + ph + "@" + align;
                if (key == pictureKey) return;
                pictureKey = key;
                pictureReq?.Cancel();
                pictureReq = null;
                if (key.Length == 0) picture.Set(null);
                else pictureReq = ImageCache.Load(url, pw, ph, false, f =>
                {
                    if (pictureKey != key || !picture.HasBody()) return;
                    pictureReq = null;
                    picture.Set(f, align);
                    card.onLoad();
                });
            }

            /// <summary>
            /// The destination's art whole (the design's `start_art`; Filme and Serien their page's), else its art card's
            /// picture, else the design's card cycle.
            /// </summary>
            string Art()
            {
                var key = card.Entry.Key;
                var p = Th.StartArtOf(key) is string name && Th.Art.TryGetValue(name, out var a) ? a : Th.StartCardOf(key);
                return p != null ? ImageCache.Asset + p : Th.TileArtUrl(card.index);
            }

            /// <summary>Nothing is fetched for it any more (Android: detached from the window).</summary>
            public void Drop()
            {
                pictureReq?.Cancel();
                pictureReq = null;
                pictureKey = "";
            }
        }

        // ---- inner controls ---------------------------------------------------------------------------------------------

        /// <summary>
        /// A control of the action row: a round key (⏮ ⏯ ⏭: an ink glyph), a wide button (its label and ›) or a mini tile
        /// (label, value and ›); `calm` on the card, `focus_fill` with the rim when focused, a mini tile that is on `primary`.
        /// OK shows the expected result at once (⏯ the other glyph, a tile that switches its state) and runs the action;
        /// the next summary brings the real state.
        /// </summary>
        sealed class LiveControl : FocusItem
        {
            public const int Round = 0, Wide = 1, Tile = 2;
            /// <summary>The glyphs design.py baked (design_live_&lt;icon&gt;) of the round keys; any other icon is ›.</summary>
            static readonly HashSet<string> Glyphs = new HashSet<string> { "skip_previous", "skip_next", "pause", "play_fill", "chevron_right" };
            /// <summary>Design px: the label's and the value's sizes, the ›'s.</summary>
            const float LabelSize = 23f, TileLabel = 18f, Chevron = 29f, TileChevron = 25f, Inset = 18f, TileInset = 15f;
            /// <summary>
            /// The ›: the round keys' baked chevron (a 19 px glyph around the middle of its 72 px square, design.py), drawn at
            /// the size of a „›“ of the text's size (its glyph about 0.45 em high: the square at 1.65 em), its middle 0.3 em
            /// left of the line's end and 0.27 em above the baseline — a picture instead of a label (review 2026-11-28: three
            /// labels fewer on Start, no text layout).
            /// </summary>
            const float ChevronSquare = 1.65f, ChevronMidX = 0.3f, ChevronMidY = 0.27f;

            public readonly int Kind;
            readonly ImageView fill, glyph, more;
            readonly BaselineText label, state;
            SummaryAction action;
            string glyphFile;
            uint tint;
            int moreSide;
            /// <summary>The size the label is drawn at (<see cref="PlaceLabel"/>).</summary>
            float labelSize;

            public LiveControl(LiveCard card, SummaryAction a, int kind) : base(card.th)
            {
                Kind = kind;
                FairyX = 0.9f;
                FairyY = 0.08f;
                FairyScale = 0.38f;
                // Round keys are round; tiles and the wide button take the tiles' radius (`cover`).
                Radius = kind == Round ? Th.Px(Key) / 2 : Th.CoverRadius;
                fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
                if (kind == Round)
                {
                    glyph = AddOver(Basics.Placed(new ImageView()));
                    glyph.Size2D = new Size2D(72, 72);
                    Basics.Tint(glyph, Th.Ink);
                }
                else
                {
                    label = AddOver(kind == Tile ? new BaselineText(Th.Px(TileLabel), Th.Muted) : new BaselineText(Th.Px(LabelSize), Th.Ink, 700));
                    if (kind == Tile) state = AddOver(new BaselineText(Th.Px(LabelSize), Th.Ink, 700));
                    more = AddOver(Basics.Placed(new ImageView(Basics.Img("design_live_chevron_right.png"))));
                    moreSide = (int)Math.Round(Th.Px(kind == Tile ? TileChevron : Chevron) * ChevronSquare);
                    more.Size2D = new Size2D(moreSide, moreSide);
                    Basics.Tint(more, Th.Ink);
                }
                Action = a;
                // A favourite opens its control page: nothing to show switched in advance.
                Ok = () =>
                {
                    if (!action.Opens) Optimistic();
                    card.perform(card.Entry.Key, action.Id, this);
                };
            }

            /// <summary>What the [i]-th of [acts] is: a mini tile, the one wide button, else a round key (⏮ ⏯ ⏭).</summary>
            public static int KindOf(IReadOnlyList<SummaryAction> acts, int i) => acts[i].Tile ? Tile : acts.Count == 1 ? Wide : Round;

            public SummaryAction Action
            {
                get => action;
                set
                {
                    if (Equals(value, action)) return;
                    action = value;
                    Name = Kind == Tile ? value.Label + ": " + value.State : value.Label;
                    if (Kind == Round)
                    {
                        var f = Basics.Img("design_live_" + (Glyphs.Contains(value.Icon) ? value.Icon : "chevron_right") + ".png");
                        if (f != glyphFile) { glyphFile = f; glyph.ResourceUrl = f; }
                    }
                    else
                    {
                        // Another label: fitted anew (its size) once the control has its size.
                        if (label.Set(value.Label) && BoxW > 0) Sized();
                        state?.Set(value.State);
                    }
                    Restyle();
                }
            }

            protected override void OnFocus(bool on) => Restyle();

            void Restyle()
            {
                uint want = action.Tile && action.Active ? Th.Primary : Focused ? Th.FocusFill : Th.Calm;
                if (want != tint) { tint = want; Basics.Tint(fill, want); }
            }

            /// <summary>Shows the expected result at once (the next summary brings the real state).</summary>
            void Optimistic()
            {
                var a = action;
                if (a.Tile) Action = new SummaryAction(a.Id, a.Label, a.Icon, a.State, !a.Active, a.Tile, a.Opens);
                else if (a.Icon == "pause") Action = new SummaryAction(a.Id, a.Label, "play_fill", a.State, a.Active, a.Tile, a.Opens);
                else if (a.Icon == "play_fill") Action = new SummaryAction(a.Id, a.Label, "pause", a.State, a.Active, a.Tile, a.Opens);
            }

            protected override void Sized()
            {
                Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
                if (Kind == Round)
                {
                    glyph.Position2D = new Position2D((int)Math.Round(BoxX + BoxW / 2 - 36), (int)Math.Round(BoxY + BoxH / 2 - 36));
                    return;
                }
                float inset = Th.Px(Kind == Tile ? TileInset : Inset), x = BoxX + inset, right = BoxX + BoxW - inset;
                float chevron = Th.Px(Kind == Tile ? TileChevron : Chevron);
                if (Kind == Tile)
                {
                    // card_interaktiv.home: the label at +9, the value at +37, › at +28 (ascender lines).
                    PlaceLabel(x, BoxY + Th.Px(Base(9f, TileLabel)), right - chevron - x, Th.Px(TileLabel), 0.75f);
                    state.Place(x, BoxY + Th.Px(Base(37f, LabelSize)), right - chevron - x);
                    PlaceMore(right, BoxY + Th.Px(Base(28f, TileChevron)), chevron);
                }
                else
                {
                    // card_interaktiv.action: the label at +24, › at +19.
                    PlaceLabel(x, BoxY + Th.Px(Base(24f, LabelSize)), right - chevron - x, Th.Px(LabelSize), 0f);
                    PlaceMore(right, BoxY + Th.Px(Base(19f, Chevron)), chevron);
                }
            }

            /// <summary>
            /// The label on [baseline] in [room]: at its [size] unless it would not fit whole, then as much smaller as it needs
            /// (owner 2026-11-29, Android 946da06: a wide button's label is never cut), down to [minShare] of the size (a mini
            /// tile's label, a favourite's own name: three quarters, then the rest is cut). The baseline stays.
            /// </summary>
            void PlaceLabel(float x, float baseline, float room, float size, float minShare)
            {
                float need = Basics.Measure(label.Shown, size, label.Weight);
                float s = need > room && need > 0f ? size * Math.Max(minShare, room / need) : size;
                if (s != labelSize) { labelSize = s; label.PixelSize = s; }
                label.Place(x, baseline + Fonts.Ascent(size) - Fonts.Ascent(s), room);
            }

            /// <summary>The › as a „›“ of [size] px ending at [right] on [baseline] would stand (<see cref="ChevronSquare"/>).</summary>
            void PlaceMore(float right, float baseline, float size)
            {
                more.Position2D = new Position2D((int)Math.Round(right - ChevronMidX * size - moreSide / 2f), (int)Math.Round(baseline - ChevronMidY * size - moreSide / 2f));
            }
        }
    }
}
