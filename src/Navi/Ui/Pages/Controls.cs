using System;
using System.Collections.Generic;
// NUI's View has a nested FocusDirection of its own (its focus manager's): Android's directions by an alias.
using FocusDir = Navi.Core.Navigation.FocusDirection;
using Navi.Core.Theming;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi
{
    /*
     * Controls of the design for Zuhause, Einstellungen, Suche and Profil (Android's Controls.kt; render.py
     * templates `rooms`, `device-grid`, `control`, `split-list`, `choice`, `search`): cards with their texts, a slider,
     * keys and list rows, a panel and a short list that scrolls with the focus. Same rules as Basics.cs: fixed sizes,
     * texts on the design's baselines, sizes and colours from Theme, every view made when the control is.
     */

    /// <summary>A calm surface (the split list's info panel: `panel`, radius `panel`; Android's PanelSurface): not focusable.</summary>
    sealed class PanelSurface : ImageView, ISized
    {
        public PanelSurface(uint color, float radius)
        {
            Ui.TopLeftPlaced(this);
            if (radius > 0) { Basics.SetNinePatch(this, Basics.Fill(radius)); Basics.Tint(this, color); }
            else BackgroundColor = Colors.C(color);
        }

        public void SetSize(int w, int h) => Size2D = new Size2D(w, h);
    }

    /// <summary>
    /// A room (06 "Deine Räume", Android's RoomCard): `surface`, radius `start`, 250 px tall; the name (section, bold) at 58,
    /// how many of its devices are on ("3 von 7 an", "Alles aus"; body, muted) at 98, up to two chips (a 22 px icon and a
    /// caption, muted: the temperature, the blinds, an appliance) at 146, 22 px apart, and "Öffnen  ›" at 214. A chip that
    /// does not fit is left out.
    /// </summary>
    sealed class RoomCard : FocusItem
    {
        readonly ImageView bg;
        readonly BaselineText title, line, open;
        readonly ImageView[] chipIcon = new ImageView[2];
        readonly BaselineText[] chipText = new BaselineText[2];
        readonly string[] chipName = { "", "" }, chipLabel = { "", "" };
        readonly float[] chipW = new float[2];

        public RoomCard(Theme th) : base(th)
        {
            Radius = th.StartRadius;
            FairyX = 0.95f; FairyY = 0.04f; FairyScale = 0.5f;
            bg = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(bg, th.Surface);
            title = AddOver(new BaselineText(th.Section, th.Ink, 700));
            line = AddOver(new BaselineText(th.Body, th.Muted));
            for (int i = 0; i < 2; i++)
            {
                chipIcon[i] = AddOver(Basics.Placed(new ImageView()));
                // The glyph spans 22 px like Android's (Icons.Box: the picture's 86 % fill).
                chipIcon[i].Size2D = new Size2D(Icons.Box(th.Px(22f)), Icons.Box(th.Px(22f)));
                Basics.Tint(chipIcon[i], th.Muted);
                chipText[i] = AddOver(new BaselineText(th.Caption, th.Muted));
            }
            open = AddOver(new BaselineText(th.Body, th.Ink, 600));
            open.Set(T("home.open_card"));
        }

        public string Title { get => title.Shown; set { Name = value ?? ""; title.Set(value); } } // Name: Android's contentDescription
        public string Line { get => line.Shown; set => line.Set(value); }

        /// <summary>The chips (an icon name of res/images/icon_*.png and its text; "" = none), measured here, not per frame.</summary>
        public void Chips(string icon1, string text1, string icon2 = "", string text2 = "")
        {
            icon1 = icon1 ?? ""; text1 = text1 ?? ""; icon2 = icon2 ?? ""; text2 = text2 ?? "";
            if (icon1 == chipName[0] && text1 == chipLabel[0] && icon2 == chipName[1] && text2 == chipLabel[1]) return;
            chipName[0] = icon1; chipLabel[0] = text1; chipName[1] = icon2; chipLabel[1] = text2;
            for (int i = 0; i < 2; i++)
            {
                chipW[i] = Basics.Measure(chipLabel[i], Th.Caption);
                chipText[i].Set(chipLabel[i]);
                if (chipName[i].Length > 0) chipIcon[i].ResourceUrl = Ui.Res(Ui.Icon(chipName[i]));
            }
            PlaceChips();
        }

        protected override void Sized()
        {
            Basics.Frame(bg, BoxX, BoxY, BoxW, BoxH);
            float x = BoxX + Th.Px(30f), w = BoxW - Th.Px(60f);
            title.Place(x, BoxY + Th.Px(58f), w);
            line.Place(x, BoxY + Th.Px(98f), w);
            open.Place(x, BoxY + Th.Px(214f), w);
            PlaceChips();
        }

        void PlaceChips()
        {
            if (BoxW <= 0) return;
            float x = BoxX + Th.Px(30f), w = BoxW - Th.Px(60f), cx = x, icon = Th.Px(22f);
            bool full = false;
            for (int i = 0; i < 2; i++)
            {
                float end = cx + icon + Th.Px(8f) + chipW[i];
                bool shown = !full && chipLabel[i].Length > 0 && end <= x + w;
                if (chipLabel[i].Length > 0 && end > x + w) full = true;
                if (!shown) { chipIcon[i].Hide(); chipText[i].Hide(); continue; }
                if (chipName[i].Length > 0)
                {
                    int box = Icons.Box(icon);
                    chipIcon[i].Position2D = new Position2D((int)Math.Round(cx + icon / 2 - box / 2f), (int)Math.Round(BoxY + Th.Px(139f) - box / 2f));
                    chipIcon[i].Show();
                }
                else chipIcon[i].Hide();
                chipText[i].Place(cx + icon + Th.Px(8f), BoxY + Th.Px(146f), chipW[i] + Th.Px(4f));
                chipText[i].Show();
                cx = end + Th.Px(22f);
            }
        }
    }

    /// <summary>
    /// A device of a room (render.py `device-grid`, 60; Android's HomeDeviceCard): `chosen`, radius 24; its kind or name
    /// (section size, bold) at 60, the value ("75 %", display size) at 150, a state line (caption, muted) at 195 and
    /// "Öffnen  ›" at 275 of 320 px.
    /// </summary>
    sealed class HomeDeviceCard : FocusItem
    {
        readonly ImageView bg;
        readonly BaselineText title, value, detail, open;

        public HomeDeviceCard(Theme th) : base(th)
        {
            Radius = th.CoverRadius;
            FairyX = 0.95f; FairyY = 0.04f; FairyScale = 0.5f;
            bg = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(bg, th.Chosen);
            title = AddOver(new BaselineText(th.Section, th.Ink, 700));
            value = AddOver(new BaselineText(th.DisplaySmall, th.Ink, 600));
            detail = AddOver(new BaselineText(th.Caption, th.Muted));
            open = AddOver(new BaselineText(th.Caption, th.Ink, 600));
            open.Set(T("home.open_card"));
        }

        public string Title { get => title.Shown; set { Name = value ?? ""; title.Set(value); } } // Name: Android's contentDescription
        public string Value { get => value.Shown; set => this.value.Set(value); }
        public string Detail { get => detail.Shown; set => detail.Set(value); }

        protected override void Sized()
        {
            Basics.Frame(bg, BoxX, BoxY, BoxW, BoxH);
            float x = BoxX + Th.Px(28f), w = BoxW - Th.Px(56f);
            title.Place(x, BoxY + Th.Px(60f), w);
            value.Place(x, BoxY + Th.Px(150f), w);
            detail.Place(x, BoxY + Th.Px(195f), w);
            open.Place(x, BoxY + Th.Px(275f), w);
        }
    }

    /// <summary>
    /// The design's slider (render.py `control`/`home`, Android's Slider: a 640 × 12 track in `track`, the level in
    /// `primary`, a 24 px knob with a thin ink edge). Left/Right change the value by [Step] (DESIGN.md: "Auf Reglern
    /// verändern Links/Rechts den Wert, Auf/Ab verlässt den Regler"); [OnStep] runs on every key, [OnRelease] when the key
    /// is let go (<see cref="KeyUp"/>: the page sends the final value then). Focus: the rim around the whole strip, the
    /// element the arrows act on. The view reaches <see cref="Room"/> beyond the track on every side for that rim
    /// (<see cref="Controls.PutSlider"/>).
    /// </summary>
    sealed class Slider : FocusItem, IKeyItem, IKeyUpItem
    {
        /// <summary>The view's room around the track (px): the strip's rim reaches StripX/StripY + 4 beyond it.</summary>
        public const float Room = 30f;
        const float StripX = 14f, StripY = 26f;
        int value;
        public int Step = 5;
        public Action<int> OnStep { get; set; }
        public Action<int> OnRelease { get; set; }
        readonly ImageView track, fill, knob;
        float lineX, lineY, lineW, lineH;

        public Slider(Theme th) : base(th)
        {
            FairyX = 0.5f; FairyY = 0f; FairyScale = 0.4f;
            Name = T("home.slider");
            track = AddOver(Basics.NinePatch(Basics.Bar(12)));
            fill = AddOver(Basics.NinePatch(Basics.Bar(12)));
            knob = AddOver(Basics.Picture("design_knob_24.png", (int)th.Px(24f), (int)th.Px(24f)));
            Basics.Tint(track, th.Track);
            Basics.Tint(fill, th.Primary);
        }

        public int Value
        {
            get => value;
            set { int c = Math.Max(0, Math.Min(100, value)); if (c == this.value) return; this.value = c; PlaceLevel(); }
        }

        protected override void Sized()
        {
            float room = Th.Px(Room), h = Th.Px(12f), cy = ViewH / 2f;
            lineX = room;
            lineY = cy - h / 2;
            lineW = ViewW - 2 * room;
            lineH = h;
            Basics.Frame(track, lineX, lineY, lineW, lineH);
            RimMoved();
            PlaceLevel();
        }

        /// <summary>The rim's shape: the track with room for the knob (its outer edge ends 4 px inside the view).</summary>
        protected override (float x, float y, float w, float h, float r) RimShape
        {
            get
            {
                float cy = lineY + lineH / 2;
                return (lineX - Th.Px(StripX), cy - Th.Px(StripY), lineW + 2 * Th.Px(StripX), 2 * Th.Px(StripY), Th.Px(StripY));
            }
        }

        /// <summary>The knob's centre x (the fairy sits there); also before the first layout, when the track has no width yet.</summary>
        float KnobX()
        {
            float k = Th.Px(24f);
            return lineX + Math.Max(0f, Math.Min(Math.Max(0f, lineW - k), lineW * value / 100f - k / 2)) + k / 2;
        }

        void PlaceLevel()
        {
            if (lineW <= 0) return;
            float fw = lineW * value / 100f;
            if (fw >= 1f) { Basics.Frame(fill, lineX, lineY, Math.Max(lineH, fw), lineH); fill.Show(); } else fill.Hide();
            float k = Th.Px(24f);
            knob.Position2D = new Position2D((int)Math.Round(KnobX() - k / 2), (int)Math.Round(lineY + lineH / 2 - k / 2));
        }

        /// <summary>
        /// Left/Right change the value (it stays on the slider at 0 and 100 too); anything else is the page's. The page's
        /// own keys for it (<see cref="FocusItem.Keys"/>) come first, like Android's key listener.
        /// </summary>
        public bool HandleKey(string k)
        {
            if (Keys != null && Keys(k)) return true;
            int d = k == "Left" ? -Step : k == "Right" ? Step : 0;
            if (d == 0) return false;
            int v = Math.Max(0, Math.Min(100, value + d));
            if (v != value) { Value = v; OnStep?.Invoke(v); }
            return true;
        }

        /// <summary>A key was let go (the shell's key-up): after Left/Right the final value goes out.</summary>
        public bool KeyUp(string k)
        {
            if (k != "Left" && k != "Right") return false;
            OnRelease?.Invoke(value);
            return true;
        }

        public override (float x, float y, float scale) Anchor()
        {
            var (x, y) = Ui.TopLeft(this);
            return (x + KnobX(), y + lineY + lineH / 2 - Th.Px(12f), FairyScale);
        }
    }

    /// <summary>Android's FixedLayer.slider and the other placements of Controls.kt.</summary>
    static class Controls
    {
        /// <summary>Puts [s] with its track ([w] × 12) at [x], [y] (the design's track rectangle; the view is larger by its room).</summary>
        public static Slider PutSlider(this FixedLayer layer, Slider s, Theme th, float x, float y, float w)
        {
            float room = th.Px(Slider.Room), cy = y + th.Px(6f);
            return layer.Put(s, x - room, cy - room, w + 2 * room, 2 * room);
        }
    }

    /// <summary>
    /// A key (Android's KeyButton): the stepper's "−" / "+" (render.py `control`: 128 × 68, the focused one `primary`, the
    /// other `surface`) and the search keyboard's keys (86 × 76, radius `key`, `calm`, focused `focus_fill`); the label
    /// centred. [backspace] puts the design's ⌫ before the label (a picture, so it does not depend on the font), [mic]
    /// a microphone (Suche's „Sprechen“, H1).
    /// </summary>
    sealed class KeyButton : FocusItem
    {
        readonly uint idle, focus;
        readonly float size, fixedRadius;
        readonly bool mic;
        readonly ImageView bg, icon;
        readonly BaselineText text;
        string label = "";
        float fillRadius = -1;

        public KeyButton(Theme th, string label, uint idle, uint focus, float size, float rad = -1f, bool backspace = false, bool mic = false) : base(th)
        {
            this.idle = idle;
            this.focus = focus;
            this.size = size;
            this.mic = mic;
            fixedRadius = rad;
            FairyX = 0.9f; FairyY = 0.05f; FairyScale = 0.36f;
            bg = AddOver(Basics.Placed(new ImageView()));
            Basics.Tint(bg, idle);
            // design_icon_backspace.png: the design's 26 × 18 outline with its ×, 2 px of room around it.
            if (backspace) { icon = AddOver(Basics.Picture("design_icon_backspace.png", 30, 22)); Basics.Tint(icon, th.Ink); }
            if (mic) icon = AddOver(LineIcons.Picture("mic", LineIcons.Sheet, th.Ink));
            text = AddOver(new BaselineText(size, th.Ink, 600, HorizontalAlignment.Center));
            Label = label;
        }

        public string Label
        {
            get => label;
            set { label = value ?? ""; Name = label; text.Set(label); if (BoxW > 0) Sized(); }
        }

        protected override void Sized()
        {
            Radius = fixedRadius >= 0 ? fixedRadius : BoxH / 2;
            if (Radius != fillRadius) { fillRadius = Radius; Basics.SetNinePatch(bg, Basics.Fill(Radius)); }
            Basics.Frame(bg, BoxX, BoxY, BoxW, BoxH);
            float cx = BoxX + BoxW / 2, cy = BoxY + BoxH / 2, base_ = cy + size * 0.36f;
            if (icon == null) { text.Place(cx, base_, BoxW); return; }
            if (mic)
            {
                // "🎤  Sprechen" (H1): the microphone (16 × 26) and the label, the pair centred.
                float mw = Th.Px(16f), mgap = Th.Px(14f), mlw = Basics.Measure(label, size, 600), m0 = cx - (mw + mgap + mlw) / 2;
                LineIcons.Centre(icon, LineIcons.Sheet, m0 + mw / 2, cy);
                text.Place(m0 + mw + mgap + mlw / 2, base_, mlw + Th.Px(8f));
                return;
            }
            // "⌫  Löschen": the icon (26 × 18) and a gap before the label, the pair centred.
            float iw = Th.Px(26f), gap = Th.Px(16f), lw = Basics.Measure(label, size, 600), x0 = cx - (iw + gap + lw) / 2;
            icon.Position2D = new Position2D((int)Math.Round(x0) - 2, (int)Math.Round(cy - Th.Px(9f)) - 2);
            text.Place(x0 + iw + gap + lw / 2, base_, lw + Th.Px(8f));
        }

        protected override void OnFocus(bool on) => Basics.Tint(bg, on ? focus : idle);
    }

    /// <summary>
    /// A list row (render.py `split-list`, `choice`, `search`, `episodes`; Android's ListRow): calm ([idleFill]: the
    /// split list's `row`, choice, search and episode rows `calm`), focused `focus_fill` with the rim; the title ([size],
    /// bold) 28 px in on the design's baseline (51 of 82), `›` 33 px from the right end of a row that opens something
    /// (<see cref="Link"/>). <see cref="Value"/> follows the title after " · " ("Bildmodus · Standard"), or with
    /// [valueRight] stands right-aligned and muted before the `›` (a track's or an episode's length).
    /// <see cref="Checked"/> (the chosen value) shows the ✓, <see cref="Level"/> ≥ 0 a small slider at the right end
    /// (settings' volumes), <see cref="Faded"/> a removed entry. An info row (CanFocus false) only reads. A picture at the
    /// left ([thumbW] &gt; 0, <see cref="Image"/>): search hits, episodes (4 px inside the row, the text 26 px after it).
    /// </summary>
    sealed class ListRow : FocusItem, IHasPictures
    {
        readonly uint idleFill;
        readonly float size, thumbW;
        readonly bool valueRight;
        readonly ImageView fill, check, levelTrack, levelBar, levelKnob;
        ImageView thumbTrack, thumbBar, thumbCheck;
        readonly RoundImage thumb;
        readonly BaselineText title, chevron, valueText;
        string titleS = "", valueS = "", image;
        bool link, isChecked, faded, thumbWatched, valueStrong;
        int level = -1;
        float valueW, thumbProgress = -1f;

        public ListRow(Theme th, uint idleFill = 0, float size = -1f, float thumbW = 0f, bool valueRight = false) : base(th)
        {
            this.idleFill = idleFill != 0 ? idleFill : th.RowFill;
            this.size = size > 0 ? size : th.BodyLarge;
            this.thumbW = thumbW;
            this.valueRight = valueRight;
            Radius = th.RowRadius;
            FairyX = 0.985f; FairyY = 0.06f; FairyScale = 0.4f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(fill, this.idleFill);
            if (thumbW > 0) thumb = AddOver(new RoundImage());
            title = AddOver(new BaselineText(this.size, th.Ink, 600));
            chevron = AddOver(new BaselineText(th.Section, th.Ink, 400, HorizontalAlignment.End));
            chevron.Set("›");
            chevron.Hide();
            check = AddOver(Basics.Picture("design_icon_check.png", 32, 32));
            Basics.Tint(check, th.Ink);
            check.Hide();
            levelTrack = AddOver(Basics.NinePatch(Basics.Bar(8)));
            levelBar = AddOver(Basics.NinePatch(Basics.Bar(8)));
            levelKnob = AddOver(Basics.Picture("design_dot_22.png", 22, 22));
            Basics.Tint(levelTrack, th.Track);
            Basics.Tint(levelBar, th.Ink);
            Basics.Tint(levelKnob, th.Ink);
            levelTrack.Hide(); levelBar.Hide(); levelKnob.Hide();
            if (valueRight) valueText = AddOver(new BaselineText(th.Caption, th.Muted, 400, HorizontalAlignment.End));
        }

        public string Title
        {
            get => titleS;
            set { value = value ?? ""; if (value == titleS) return; titleS = value; Name = value; ShowTitle(); }
        }

        public string Value
        {
            get => valueS;
            set
            {
                value = value ?? "";
                if (value == valueS) return;
                valueS = value;
                if (valueRight) { valueText.Set(value); valueW = Basics.Measure(value, Th.Caption, valueStrong ? 600 : 400); Arrange(); }
                else ShowTitle();
            }
        }

        public bool Link { get => link; set { if (value == link) return; link = value; Arrange(); } }
        public bool Checked { get => isChecked; set { if (value == isChecked) return; isChecked = value; Arrange(); } }
        public int Level { get => level; set { if (value == level) return; level = value; Arrange(); } }

        /// <summary>
        /// An episode's state on its thumbnail (owner 2026-11-29, b-gesehen-folgen): the watched mark at its top right, or
        /// how far it was watched as a bar along its bottom (0..1; &lt; 0 none).
        /// </summary>
        public bool ThumbWatched
        {
            get => thumbWatched;
            set { if (value == thumbWatched) return; thumbWatched = value; PlaceThumbMarks(); }
        }

        public float ThumbProgress
        {
            get => thumbProgress;
            set { if (value == thumbProgress) return; thumbProgress = value; PlaceThumbMarks(); }
        }

        /// <summary>The value in ink and bold (a started episode's „noch 12 Min.“), else muted.</summary>
        public bool ValueStrong
        {
            get => valueStrong;
            set
            {
                if (value == valueStrong || valueText == null) return;
                valueStrong = value;
                valueText.Color = value ? Th.Ink : Th.Muted;
                valueText.Weight = value ? 600 : 400;
                valueW = Basics.Measure(valueS, Th.Caption, value ? 600 : 400);
                Arrange();
            }
        }

        public bool Faded
        {
            get => faded;
            set { if (value == faded) return; faded = value; title.Opacity = value ? 0x80 / 255f : 1f; }
        }

        /// <summary>The thumbnail's picture (a local file; null: the `thumb` placeholder).</summary>
        public string Image
        {
            get => image;
            set { image = value; thumb?.Set(value); }
        }

        public void DropPictures() => Image = null;

        void ShowTitle() => title.Set(valueS.Length == 0 || valueRight ? titleS : titleS + " · " + valueS);

        protected override void Sized()
        {
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            if (thumb != null)
            {
                float i = Th.Px(4f);
                Basics.Frame(thumb, BoxX + i, BoxY + i, thumbW, BoxH - 2 * i);
                thumb.Shape((int)thumbW, (int)(BoxH - 2 * i), Th.ThumbRadius, Th.Thumb, Th.Thumb);
            }
            Arrange();
            PlaceThumbMarks();
        }

        /// <summary>The drafts' check(thumb right − 20, top + 20, r 13) or bar(thumb + 12, bottom − 14, width − 24, 5).</summary>
        void PlaceThumbMarks()
        {
            if (thumb == null || BoxW <= 0) return;
            float i = Th.Px(4f), tx = BoxX + i, ty = BoxY + i, th = BoxH - 2 * i;
            if (thumbWatched)
            {
                if (thumbCheck == null) thumbCheck = AddOver(Basics.Picture("design_disc_check_26.png", 26, 26));
                thumbCheck.Position2D = new Position2D((int)Math.Round(tx + thumbW - Th.Px(20f) - 13), (int)Math.Round(ty + Th.Px(20f) - 13));
                thumbCheck.Show();
            }
            else thumbCheck?.Hide();
            if (thumbProgress >= 0f && !thumbWatched)
            {
                if (thumbTrack == null)
                {
                    thumbTrack = AddOver(Basics.NinePatch(Basics.Bar(5)));
                    thumbBar = AddOver(Basics.NinePatch(Basics.Bar(5)));
                    Basics.Tint(thumbTrack, Th.Calm);
                }
                float x = tx + Th.Px(12f), w = thumbW - Th.Px(24f), h = Th.Px(5f), y = ty + th - Th.Px(14f);
                Basics.Frame(thumbTrack, x, y, w, h);
                thumbTrack.Show();
                float bw = w * Math.Max(0f, Math.Min(1f, thumbProgress));
                if (bw >= 1f) { Basics.Frame(thumbBar, x, y, Math.Max(h, bw), h); thumbBar.Show(); } else thumbBar.Hide();
            }
            else { thumbTrack?.Hide(); thumbBar?.Hide(); }
        }

        /// <summary>The right end's pieces (›, ✓, the level, the value) and the title's width before them.</summary>
        void Arrange()
        {
            if (BoxW <= 0) return;
            float x = thumb != null ? BoxX + Th.Px(4f) + thumbW + Th.Px(26f) : BoxX + Th.Px(28f);
            float base_ = BoxY + BoxH * 51 / 82, right = BoxX + BoxW - Th.Px(link || !valueRight ? 33f : 26f);
            if (link) { chevron.Place(right, base_, Th.Px(40f)); chevron.Show(); right -= Th.Px(40f); } else chevron.Hide();
            if (isChecked)
            {
                // render.py: ✓ at m + 960 of a 1000 px row (40 px from its right end), 28 px bold; the picture is 32 px around it.
                float cx = BoxX + BoxW - Th.Px(52f), cy = BoxY + BoxH / 2;
                check.Position2D = new Position2D((int)Math.Round(cx) - 16, (int)Math.Round(cy) - 16);
                check.Show();
                right = cx - Th.Px(30f);
            }
            else check.Hide();
            if (level >= 0)
            {
                float w = Th.Px(240f), h = Th.Px(8f), cy = BoxY + BoxH / 2;
                Basics.Frame(levelTrack, right - w, cy - h / 2, w, h);
                float lw = w * level / 100f;
                if (lw >= 1f) { Basics.Frame(levelBar, right - w, cy - h / 2, Math.Max(h, lw), h); levelBar.Show(); } else levelBar.Hide();
                levelTrack.Show();
                PlaceKnob(right - w + lw, cy);
                levelKnob.Show();
                right -= w + Th.Px(28f);
            }
            else { levelTrack.Hide(); levelBar.Hide(); levelKnob.Hide(); }
            if (valueText != null)
            {
                if (valueS.Length > 0)
                {
                    valueText.Place(right, base_, valueW + Th.Px(4f));
                    valueText.Show();
                    right -= valueW + Th.Px(24f);
                }
                else valueText.Hide();
            }
            title.Place(x, base_, right - x);
        }

        float knobCx, knobCy;

        void PlaceKnob(float cx, float cy)
        {
            knobCx = cx;
            knobCy = cy;
            float d = Th.Px(Focused ? 22f : 16f);
            Basics.Frame(levelKnob, (float)Math.Round(cx - d / 2), (float)Math.Round(cy - d / 2), d, d);
        }

        protected override void OnFocus(bool on)
        {
            Basics.Tint(fill, on ? Th.FocusFill : idleFill);
            if (level >= 0) PlaceKnob(knobCx, knobCy);
        }
    }

    /// <summary>
    /// One line of text in a list slot, on its baseline [Baseline] px below the slot's top (a section heading, a note;
    /// Android's SlotText). Not focusable.
    /// </summary>
    sealed class SlotText : View, ISized
    {
        readonly BaselineText text;
        readonly float inset;
        float baseline;

        public SlotText(float size, uint color, int weight, float baseline, float inset = 0f)
        {
            Ui.TopLeftPlaced(this);
            this.baseline = baseline;
            this.inset = inset;
            text = new BaselineText(size, color, weight);
            Add(text);
        }

        public string Text { get => text.Shown; set => text.Set(value); }

        public float Baseline
        {
            get => baseline;
            set { if (value == baseline) return; baseline = value; Place(); }
        }

        public void SetSize(int w, int h)
        {
            Size2D = new Size2D(w, h);
            Place();
        }

        void Place() => text.Place(inset, baseline, Math.Max(1f, SizeWidth - inset));
    }

    /// <summary>
    /// A short list of rows and headings that scrolls with the focus (settings categories, search results, accounts;
    /// Android's ScrollList): each child has its slot (the row's height plus the gap); the list scrolls only as far as
    /// the focused row needs (one animated track, no re-layout). Up/Down go to the previous/next focusable child in order,
    /// never geometrically; Left/Right leave the list by the screen's search. Children are given with <see cref="Set"/>
    /// (views are kept by the page and reused); only whole rows show (one cut by an edge waits until the list has scrolled
    /// to show it whole: the design shows no cut rows).
    /// </summary>
    sealed class ScrollList : View, IFocusMover, ISized
    {
        readonly View track;
        readonly List<View> items = new List<View>();
        readonly List<int> slots = new List<int>();
        readonly HashSet<View> watched = new HashSet<View>();
        Animation anim;
        int scrollY, w, h;
        /// <summary>Room above the first slot for the focused row's rim.</summary>
        public int Pad { get; set; }

        public ScrollList()
        {
            Ui.TopLeftPlaced(this);
            ClippingMode = ClippingModeType.ClipToBoundingBox;
            track = Basics.Placed(new View());
            Add(track);
        }

        public void SetSize(int w, int h)
        {
            this.w = w;
            this.h = h;
            Size2D = new Size2D(w, h);
            track.Size2D = new Size2D(w, Math.Max(h, Content()));
            Layout();
        }

        /// <summary>
        /// The children and their slot heights (px); keeps the scroll position when [keepScroll]. Children that stay are
        /// only put in their new order, never removed: a focused row keeps its focus.
        /// </summary>
        public void Set(IList<(View view, int slot)> list, bool keepScroll = false)
        {
            var next = new HashSet<View>();
            foreach (var (v, _) in list) next.Add(v);
            foreach (var v in items) if (!next.Contains(v)) track.Remove(v);
            items.Clear();
            slots.Clear();
            foreach (var (v, slot) in list)
            {
                if (v.GetParent() != track) { (v.GetParent() as View)?.Remove(v); Ui.TopLeftPlaced(v); track.Add(v); }
                items.Add(v);
                slots.Add(slot);
                if (v is FocusItem ci && watched.Add(v)) ci.FocusChanged += (item, has) => { if (has && items.Contains(item)) Reveal(item); };
            }
            if (!keepScroll) { anim?.Stop(); scrollY = 0; track.PositionY = 0; }
            track.Size2D = new Size2D(w, Math.Max(h, Content()));
            Layout();
        }

        int Content()
        {
            int s = 0;
            foreach (var x in slots) s += x;
            return s + 2 * Pad;
        }

        void Layout()
        {
            int y = Pad;
            for (int i = 0; i < items.Count; i++)
            {
                var c = items[i];
                c.Position2D = new Position2D(0, y);
                // A child without a size of its own takes the list's width and its slot (a heading); rows bring theirs.
                if (c is FocusItem ci) { if (ci.ViewW == 0) ci.SetSize(w, slots[i]); }
                else if (c is ISized s) { if (c.SizeWidth <= 0) s.SetSize(w, slots[i]); }
                y += slots[i];
            }
            scrollY = Math.Max(0, Math.Min(scrollY, Math.Max(0, Content() - h)));
            track.PositionY = -scrollY;
            Cut(scrollY);
        }

        /// <summary>Only whole children show at the scroll position [at]: one cut by an edge (and those after a cut at the bottom) wait.</summary>
        void Cut(int at)
        {
            int top = at, bottom = at + h;
            bool past = false;
            foreach (var c in items)
            {
                float ct = c.PositionY, cb = ct + c.SizeHeight;
                bool cutTop = ct < top && cb > top, cutBottom = ct < bottom && cb > bottom;
                if (cutBottom) past = true;
                bool whole = !past && !cutTop && cb > top && ct < bottom;
                c.Opacity = whole || cb <= top ? 1f : 0f;
            }
        }

        /// <summary>Scrolls so [v] lies inside the list (with its rim); the first and last rows scroll all the way.</summary>
        void Reveal(View v)
        {
            if (h <= 0) return;
            int max = Math.Max(0, Content() - h), target = scrollY;
            int top = (int)v.PositionY, bottom = top + (int)v.SizeHeight;
            if (top - Pad < target) target = top - Pad;
            if (bottom + Pad > target + h) target = bottom + Pad - h;
            if (items.IndexOf(v) <= 1) target = 0;
            target = Math.Max(0, Math.Min(max, target));
            if (target == scrollY) return;
            scrollY = target;
            Cut(target);
            if (anim == null) anim = new Animation(180);
            else { anim.Stop(); anim.Clear(); }
            anim.AnimateTo(track, "PositionY", (float)-target, new AlphaFunction(AlphaFunction.BuiltinFunctions.EaseOut));
            anim.Play();
        }

        /// <summary>Up/Down: the previous/next focusable child in order (Up from the first leaves, Down from the last stays).</summary>
        public IFocusItem Move(IFocusItem focused, FocusDir dir)
        {
            int k = items.IndexOf(focused.View);
            if (k < 0 || dir == FocusDir.Left || dir == FocusDir.Right) return null;
            if (dir == FocusDir.Down)
            {
                for (int i = k + 1; i < items.Count; i++) if (Takes(items[i])) return (IFocusItem)items[i];
                return focused;
            }
            for (int i = k - 1; i >= 0; i--) if (Takes(items[i])) return (IFocusItem)items[i];
            return null;
        }

        public bool Owns(IFocusItem item) => items.Contains(item.View);

        static bool Takes(View v) => v is FocusItem ci && ci.CanFocus && ci.Visibility;

        /// <summary>The first focusable row.</summary>
        public FocusItem First()
        {
            foreach (var v in items) if (Takes(v)) return (FocusItem)v;
            return null;
        }

        public IReadOnlyList<View> Items => items;
    }
}
