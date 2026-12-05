using System;
using Navi.Core.Theming;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Kit
{
    /// <summary>
    /// One of the header's tools (render.py header, Android's HeaderTool): search, settings, profile — the design's strokes
    /// (2.5 px, round caps, baked by design.py) in ink. A circle of 48 px is its focus shape.
    /// </summary>
    sealed class HeaderTool : FocusItem
    {
        public const int Search = 0, Settings = 1, Profile = 2;
        readonly ImageView icon;
        /// <summary>The profile tool with several profiles (I1, draft i1-profil-wechseln): the active one's initial in a circle.</summary>
        ImageView disc, ring;
        BaselineText letter;
        string initial = "";

        public HeaderTool(Theme th, int kind, string desc) : base(th, seam: true)
        {
            Name = desc;
            FairyX = 0.85f;
            FairyY = 0.1f;
            FairyScale = 0.34f;
            var file = kind == Search ? "design_tool_search.png" : kind == Settings ? "design_tool_settings.png" : "design_tool_profile.png";
            icon = AddOver(Basics.Picture(file, 48, 48));
            Basics.Tint(icon, th.Ink);
        }

        /// <summary>Fokus: dark on the solid focus fill (Klar: the light seam, the icon stays ink).</summary>
        protected override void OnFocus(bool on) => SolidInk(Th.Ink, icon, ring, letter);

        protected override void Sized()
        {
            Radius = BoxH / 2;
            // The design's icon coordinates relative to the centre it is drawn around (the picture is 48 px, centred).
            icon.Position2D = new Position2D((int)Math.Round(BoxX + BoxW / 2 - 24), (int)Math.Round(BoxY + BoxH / 2 - 24));
            PlaceInitial();
        }

        /// <summary>The active profile's initial („" = the person glyph): a primary disc of 15 with an ink line and the letter.</summary>
        public string Initial
        {
            get => initial;
            set
            {
                value = value ?? "";
                if (value == initial) return;
                initial = value;
                if (value.Length > 0 && disc == null)
                {
                    float r = Th.Px(15f);
                    disc = AddOver(Basics.NinePatch(Basics.Fill(r)));
                    Basics.Tint(disc, Th.Primary);
                    // Shapes bakes the ring into the cache folder (an absolute path, not one of res/images).
                    ring = AddOver(Basics.Placed(new ImageView()));
                    // Through Shapes.Get: from memory at once, else baked or read on a worker (the UI thread does no file work).
                    var rv = ring;
                    float rw = Th.Px(2.5f);
                    Shapes.Get(() => Shapes.Ring(r, rw), f => { if (rv.HasBody()) Playback.Style.SetPatch(rv, f); });
                    Basics.Tint(ring, Th.Ink);
                    letter = AddOver(new BaselineText(Th.Caption, Th.Ink, 700, HorizontalAlignment.Center));
                }
                if (disc == null) return;
                letter.Set(value);
                if (value.Length > 0) { icon.Hide(); disc.Show(); ring.Show(); letter.Show(); }
                else { icon.Show(); disc.Hide(); ring.Hide(); letter.Hide(); }
                PlaceInitial();
            }
        }

        void PlaceInitial()
        {
            if (disc == null || BoxW <= 0) return;
            float r = Th.Px(15f), cx = BoxX + BoxW / 2, cy = BoxY + BoxH / 2;
            Basics.Frame(disc, cx - r, cy - r, 2 * r, 2 * r);
            Basics.Frame(ring, cx - r, cy - r, 2 * r, 2 * r);
            letter.Place(cx, cy + Th.Caption * 0.36f, 2 * r);
        }
    }
}
