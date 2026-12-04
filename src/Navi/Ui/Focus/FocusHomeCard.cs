using System;
using System.Linq;
using Navi.Core;
using Navi.Core.Navigation;
using Navi.Core.Summary;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Focus
{
    /// <summary>
    /// One of Fokus's Home cards (Android's ui/focus/FocusHomeCard.kt FocusLiveCard; owner 2026-12-01: Klar's live cards,
    /// minimal, every action one shape): the area's name as a link above („Serien ›“, OK opens the area), the picture (the
    /// content's, else the area's art; Musik's cover centred on a soft copy of itself), the content's name and one line
    /// under it, and the card's one action as a pill under the picture while the card has the focus („Weiter ansehen“,
    /// „Weiterhören“, „Szene starten“ …: OK on the card runs it). Keys: Left/Right to the neighbouring card (the heading to
    /// the neighbouring heading), Up from the card to its heading, Down from the heading back.
    ///
    /// Tizen: every view is made with the card; a summary binds texts, pictures and visibility. The soft copy (API 5 has no
    /// blur) is the cover decoded tiny and stretched over the stage through the stage's mask.
    /// </summary>
    sealed class FocusHomeCard : FixedLayer
    {
        /// <summary>Design px from the card's top: the heading, the stage, the two lines' baselines, the action.</summary>
        const float HeadingY = 6f, HeadingH = 44f, StageTop = 59f, StageH = 348f, NameBase = 461f, DetailBase = 492f, ActionTop = 514f,
            ActionH = 58f;
        /// <summary>The width a cover's soft copy is decoded at (stretched over the stage: its blur; Android's TINY_W).</summary>
        const int TinyW = 48;

        readonly Theme th;
        public readonly StartEntry Entry;
        readonly int index;
        readonly float w;
        readonly Func<int, FocusHomeCard> neighbour;
        readonly Action<string, string, View> perform;
        readonly Action onPicture;
        readonly Action<string> onFocused;
        public readonly LinkPill Heading;
        public readonly CardFace Face;
        readonly BaselineText name, detail;
        readonly FButton action;
        SummaryAction primary;
        bool dropped;

        public FocusHomeCard(Theme th, StartEntry entry, int index, float w, float h, Func<int, FocusHomeCard> neighbour,
            Action<string, string, View> perform, Action openArea, Action onPicture, Action<string> onFocused)
        {
            this.th = th;
            Entry = entry;
            this.index = index;
            this.w = w;
            this.neighbour = neighbour;
            this.perform = perform;
            this.onPicture = onPicture;
            this.onFocused = onFocused;
            Size2D = new Size2D((int)w, (int)h);
            Heading = new LinkPill(th, entry.Title + "  ›", 24f, 500, 14f);
            Item(Heading, -th.Px(14f), th.Px(HeadingY), Math.Min(w, Heading.WantedWidth), th.Px(HeadingH));
            Heading.Ok = openArea;
            Heading.Keys = k =>
            {
                switch (k)
                {
                    case "Down": Focus(Face); return true;
                    case "Left": Focus(neighbour(-1)?.Heading); return true;
                    case "Right": Focus(neighbour(1)?.Heading); return true;
                    default: return false;
                }
            };
            Face = new CardFace(this);
            Item(Face, 0f, th.Px(StageTop), w, th.Px(StageH));
            Face.Ok = () => { if (primary != null) perform(entry.Key, primary.Id, Face); else openArea(); };
            Face.Keys = k =>
            {
                switch (k)
                {
                    case "Up": Focus(Heading); return true;
                    case "Left": Focus(neighbour(-1)?.Face); return true;
                    case "Right": Focus(neighbour(1)?.Face); return true;
                    case "Down": return true;
                    default: return false;
                }
            };
            Face.FocusChanged += (_, on) =>
            {
                if (on) action.Show(); else action.Hide();
                if (on) onFocused(Face.Url);
            };
            name = Text(th.Px(38f), th.Ink, 600, 0f, th.Px(NameBase), w);
            detail = Text(th.Px(21f), th.Muted, 400, 0f, th.Px(DetailBase), w);
            // Not a focus of its own: the card's OK runs it; it shows under the focused card, solid (emphasized).
            action = Item(new FButton(th, "", "play_fill", centred: true) { CanFocus = false, Emphasized = true }, 0f, th.Px(ActionTop), w, th.Px(ActionH));
            action.Hide();
            Bind(null);
        }

        static void Focus(IFocusItem item)
        {
            if (item != null) Basics.RequestFocus(item);
        }

        /// <summary>[item] is the card's face or its heading.</summary>
        public bool Owns(IFocusItem item) => ReferenceEquals(item, Face) || ReferenceEquals(item, Heading);

        /// <summary>Its picture is shown (or failed, or there is none).</summary>
        public bool Loaded => Face.PictureLoaded;

        /// <summary>The picture the card shows (its content's, else the destination's art).</summary>
        public string PictureUrl => Face.Url;

        /// <summary>The card left Home: nothing is fetched for it any more.</summary>
        public void Drop()
        {
            dropped = true;
            Face.Drop();
        }

        public void Bind(DestinationSummary s)
        {
            if (dropped) return;
            Face.Bind(s);
            name.Set(Basics.Fit(s != null && s.Title.Length > 0 ? s.Title : Entry.Title, th.Px(38f), 600, w));
            detail.Set(Basics.Fit(s == null ? Entry.Subtitle : s.Detail.Length > 0 ? s.Detail : s.Status, th.Px(21f), 400, w));
            primary = Entry.Key == "music" ? s?.Actions.FirstOrDefault(a => a.Id == MusicControl.Toggle.Id()) : s?.Actions.FirstOrDefault();
            var a0 = primary;
            action.Label = a0 == null ? Entry.Title
                : Entry.Key == "music" ? T(a0.Icon == "pause" ? "start.fullscreen.pause" : "start.fullscreen.music")
                : a0.Id.StartsWith(WatchSummary.Resume, StringComparison.Ordinal) ? T("start.card.section.resume")
                : a0.Label;
            action.Icon = a0?.Icon == "pause" ? "pause" : Entry.Key == "play" ? "input" : Entry.Key == "home" ? "home_scene" : "play_fill";
            Resize(action, Math.Min(w, action.WantedWidth(th.Px(ActionH))));
            if (Face.Focused) action.Show(); else action.Hide();
            Ui.Describe(Face, string.Join(", ", new[] { name.Shown, detail.Shown, action.Label }.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct()));
        }

        /// <summary>
        /// The card's picture (Android's Face): the content's picture across the stage with Ansehen's progress, or a cover
        /// centred (216 px) on a soft copy of itself under a light veil; the rim when focused.
        /// </summary>
        public sealed class CardFace : FocusItem
        {
            readonly FocusHomeCard card;
            readonly RoundImage picture;
            readonly ImageView wash, veil, track, bar;
            DestinationSummary s;
            string pictureKey = "";
            ImageCache.Request pictureReq, washReq;
            int washAsked;

            public CardFace(FocusHomeCard card) : base(card.th)
            {
                this.card = card;
                Radius = Th.Px(12f);
                Name = card.Entry.Title;
                FairyX = 0.94f;
                FairyY = 0.03f;
                FairyScale = 0.55f;
                wash = AddUnder(Basics.Placed(new ImageView()));
                wash.Hide();
                veil = AddUnder(Basics.NinePatch(Basics.Fill(Th.Px(10f))));
                Basics.Tint(veil, 0x52000000);
                veil.Hide();
                picture = AddUnder(new RoundImage());
                picture.OnReady = card.onPicture;
                track = AddOver(Basics.NinePatch(Basics.Bar(4)));
                bar = AddOver(Basics.NinePatch(Basics.Bar(4)));
                Basics.Tint(track, 0x40FFFFFF);
                Basics.Tint(bar, Th.Light);
                track.Hide();
                bar.Hide();
            }

            /// <summary>The picture it shows (or asks for).</summary>
            public string Url { get; private set; }

            public bool PictureLoaded => BoxW > 0 && pictureReq == null && picture.Ready;

            public void Bind(DestinationSummary sum)
            {
                s = sum;
                Place();
            }

            protected override void Sized() => Place();

            bool Square => s?.ImageShape == ArtShape.Square;

            void Place()
            {
                if (BoxW <= 0) return;
                float rad = Th.Px(10f);
                if (Square)
                {
                    float c = Math.Min(Th.Px(216f), BoxW - Th.Px(36f));
                    Basics.Frame(picture, BoxX + (BoxW - c) / 2, BoxY + (BoxH - c) / 2, c, c);
                    picture.Shape((int)c, (int)c, Th.Px(8f), Th.Calm, Th.Calm);
                    Basics.Frame(wash, BoxX, BoxY, BoxW, BoxH);
                    Basics.Frame(veil, BoxX, BoxY, BoxW, BoxH);
                    veil.Show();
                }
                else
                {
                    Basics.Frame(picture, BoxX, BoxY, BoxW, BoxH);
                    picture.Shape((int)BoxW, (int)BoxH, rad, Th.Calm, Th.Calm);
                    wash.Hide();
                    veil.Hide();
                }
                Progress(s != null && s.Progress >= 0f && s.ImageShape == ArtShape.Wide ? s.Progress : -1f);
                Load();
            }

            void Progress(float f)
            {
                if (f < 0f) { track.Hide(); bar.Hide(); return; }
                float l = BoxX + Th.Px(12f), r = BoxX + BoxW - Th.Px(12f), y = BoxY + BoxH - Th.Px(12f), hh = Th.Px(4f);
                Basics.Frame(track, l, y - hh, r - l, hh);
                track.Show();
                float bw = (r - l) * Math.Max(0f, Math.Min(1f, f));
                if (bw < 1f) { bar.Hide(); return; }
                Basics.Frame(bar, l, y - hh, Math.Max(hh, bw), hh);
                bar.Show();
            }

            /// <summary>The content's picture, else the destination's art: the stage's size, or for a cover its square plus the soft copy.</summary>
            void Load()
            {
                var u = s?.Image ?? Art();
                Url = u;
                bool square = Square;
                int pw = (int)(square ? picture.SizeWidth : BoxW), ph = (int)(square ? picture.SizeHeight : BoxH);
                float align = s?.ImageAlignX ?? 0.5f;
                var key = u == null || pw <= 0 || ph <= 0 ? "" : u + "@" + pw + "×" + ph + "@" + align + "@" + square;
                if (key == pictureKey) return;
                pictureKey = key;
                pictureReq?.Cancel();
                pictureReq = null;
                if (key.Length == 0) { picture.Set(null); Wash(null); return; }
                pictureReq = ImageCache.Load(u, pw, ph, false, f =>
                {
                    if (pictureKey != key || !picture.HasBody()) return;
                    pictureReq = null;
                    picture.Set(f, align);
                    card.onPicture();
                });
                Wash(square ? u : null);
                if (Focused) card.onFocused(u);
            }

            /// <summary>A cover's soft copy: decoded <see cref="TinyW"/> wide, stretched over the stage through its rounded mask.</summary>
            void Wash(string url)
            {
                washReq?.Cancel();
                washReq = null;
                int ask = ++washAsked;
                if (url == null) { wash.Hide(); return; }
                int sw = (int)BoxW, sh = (int)BoxH, th_ = Math.Max(4, (int)(TinyW * BoxH / BoxW));
                float r = Th.Px(10f);
                washReq = ImageCache.Load(url, 480, 270, false, f =>
                {
                    if (ask != washAsked || f == null || !wash.HasBody()) return;
                    washReq = null;
                    Shapes.Get(() => Basics.Mask(sw, sh, r), mask =>
                    {
                        if (ask != washAsked || !wash.HasBody()) return;
                        var map = new PropertyMap();
                        map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.Image));
                        map.Add(ImageVisualProperty.URL, new PropertyValue(f));
                        map.Add(ImageVisualProperty.DesiredWidth, new PropertyValue(TinyW));
                        map.Add(ImageVisualProperty.DesiredHeight, new PropertyValue(th_));
                        map.Add(ImageVisualProperty.FittingMode, new PropertyValue((int)FittingModeType.ScaleToFill));
                        map.Add(ImageVisualProperty.AlphaMaskURL, new PropertyValue(mask));
                        map.Add(ImageVisualProperty.CropToMask, new PropertyValue(false));
                        wash.Image = map;
                        wash.Show();
                    });
                });
            }

            /// <summary>The destination's art (the design's `start_art`, else its start card's picture, else the card cycle).</summary>
            string Art()
            {
                var key = card.Entry.Key;
                var p = Th.StartArtOf(key) is string n && Th.Art.TryGetValue(n, out var a) ? a : Th.StartCardOf(key);
                return p != null ? ImageCache.Asset + p : Th.TileArtUrl(card.index);
            }

            public void Drop()
            {
                pictureReq?.Cancel();
                pictureReq = null;
                washReq?.Cancel();
                washReq = null;
                washAsked++;
                pictureKey = "";
            }
        }
    }
}
