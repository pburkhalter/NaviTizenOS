using System;
using Navi.Core.Navigation;
// NUI's View has a nested FocusDirection of its own (its focus manager's): Android's directions by an alias.
using Navi.Core.Theming;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Kit
{
    /// <summary>
    /// Base of every focusable element of the design (Android's FocusItem): its shape inside the view, the room around it for
    /// the focus. Cards, pictures and rows show the focus as the element's own rim (DESIGN.md: a 4 px light rim with a dark
    /// outer edge around exactly what OK activates; like the SVG, the dark edge lies over the pictures and under the fills,
    /// so a filled shape shows only its outer half, the light line over everything): two BorderOnly 9-patches made at the
    /// first focus. Controls (<see cref="seam"/>: buttons, pills, tabs, „‹ Zurück“, the header's tools) show the
    /// „Lichtsaum“ instead (owner 2026-11-25): design.py's seam (shadow, glow, light fill, 2 px line) under the content, the
    /// control raised above its neighbours like Android's translationZ. Subclasses add their pictures with
    /// <see cref="AddUnder"/> and everything else with <see cref="AddOver"/>. The focus search sees only the shape
    /// (<see cref="ShapeRect"/>).
    /// </summary>
    abstract class FocusItem : View, IFocusItem, IFocusable, IFocusArea, IKeyItem
    {
        protected readonly Theme Th;
        readonly bool seam;
        /// <summary>Room around the shape for the rim or the seam (px).</summary>
        public readonly int Pad;
        public float Radius;
        public Action Ok { get; set; }
        /// <summary>
        /// OK held for a moment (owner 2026-11-29: a media card's options, a season's „gesehen“): the shell waits for the key
        /// to go up and runs <see cref="Ok"/> for a short press, this for a long one (App's long OK); null = OK at once.
        /// </summary>
        public Action LongOk { get; set; }
        /// <summary>What the item shows (an item, a genre, a device); the page's own.</summary>
        public object Payload;
        /// <summary>The picture being loaded for <see cref="Payload"/> (<see cref="LoadPicture"/>).</summary>
        internal ImageCache.Request Request;
        /// <summary>
        /// Its pictures were dropped (<see cref="Basics.DropPicturesUnder"/>) and it was not bound since: a recycling view
        /// binds it again when its page shows (<see cref="IRecycling.RestorePictures"/>).
        /// </summary>
        internal bool PicturesDropped;
        /// <summary>Where the fairy sits: a point of the shape (fractions) and her scale there.</summary>
        public float FairyX = 0.94f, FairyY = 0.04f, FairyScale = 0.5f;
        /// <summary>Android's isFocusable: an info row or a cover picture only reads.</summary>
        public bool CanFocus = true;
        public bool Focused { get; private set; }
        public View View => this;
        /// <summary>The focus came or went (a recycling view's index, a page's explanation): Android's OnFocusChangeListener.</summary>
        public event Action<FocusItem, bool> FocusChanged;
        /// <summary>
        /// Keys pressed on it before the focus moves (DALi names; Android's keys(v) {…} of StackPage.kt: explicit focus
        /// paths where geometry would guess); true = handled. An item with keys of its own (the slider) answers them itself.
        /// </summary>
        public Func<string, bool> Keys;

        /// <summary>The shape inside the view (px): Pad, Pad and the view's size less the room.</summary>
        protected float BoxX, BoxY, BoxW, BoxH;
        public int ViewW { get; private set; }
        public int ViewH { get; private set; }
        ImageView seamView, rimDark, rimLight;
        int under;

        /// <summary>The element draws its focus itself (<see cref="PillButtons"/>: Fokus's white fill): no rim, no seam, no room.</summary>
        readonly bool bare;

        protected FocusItem(Theme th, bool seam = false, bool bare = false)
        {
            Th = th;
            this.seam = seam && !bare;
            this.bare = bare;
            Pad = bare ? 0 : seam ? Basics.SeamPad(th) : Basics.RimPad(th);
            Radius = th.CardRadius;
            Ui.TopLeftPlaced(this);
        }

        /// <summary>
        /// The design marks a focused control with a solid fill (Fokus's `focus_solid`: white in both modes) instead of Klar's
        /// light seam; its label then turns <see cref="FocusedInk"/>.
        /// </summary>
        protected bool SolidFocus => Th.FocusSolid.HasValue;

        /// <summary>A focused control's label: dark on Fokus's solid fill (`focus_ink`), Klar's ink otherwise.</summary>
        protected uint FocusedInk => Th.FocusSolid.HasValue ? Th.FocusInk : Th.Ink;

        /// <summary>
        /// Fokus (<see cref="SolidFocus"/>): a control's label and signs [parts] in <see cref="FocusedInk"/> while focused, in
        /// [idle] (the ink by default) otherwise; texts by their colour, pictures by their tint. Klar: nothing changes.
        /// </summary>
        protected void SolidInk(uint idle, params View[] parts)
        {
            if (!SolidFocus) return;
            uint ink = Focused ? FocusedInk : idle;
            foreach (var p in parts)
            {
                if (p == null) continue;
                if (p is BaselineText t) t.Color = ink;
                else Basics.Tint(p, ink);
            }
        }

        public float ShapeW => BoxW;

        /// <summary>The view's size with its room (Android's layout); the parts are laid out for it (<see cref="Sized"/>).</summary>
        public void SetSize(int w, int h)
        {
            if (w == ViewW && h == ViewH) return;
            ViewW = w;
            ViewH = h;
            Size2D = new Size2D(w, h);
            BoxX = Pad;
            BoxY = Pad;
            BoxW = Math.Max(0, w - 2 * Pad);
            BoxH = Math.Max(0, h - 2 * Pad);
            Sized();
            PlaceLook();
        }

        /// <summary>The shape got its size: lay the parts out.</summary>
        protected virtual void Sized() { }

        /// <summary>Adds a picture (under the rim's dark edge).</summary>
        protected T AddUnder<T>(T v) where T : View
        {
            Ui.TopLeftPlaced(v);
            Add(v);
            int at = under + (seamView != null ? 1 : 0);
            if (v.SiblingOrder != at) v.SiblingOrder = at;
            under++;
            return v;
        }

        /// <summary>Adds a fill, shade, text or icon (over the rim's dark edge, under its light line).</summary>
        protected T AddOver<T>(T v) where T : View
        {
            Ui.TopLeftPlaced(v);
            Add(v);
            rimLight?.RaiseToTop();
            return v;
        }

        /// <summary>The rim's shape in view coordinates and its corner radius (the slider rims its strip, a round card its circle).</summary>
        protected virtual (float x, float y, float w, float h, float r) RimShape => (BoxX, BoxY, BoxW, BoxH, Radius);

        /// <summary>
        /// Its rim or seam made now, hidden (built ahead, an idle step): an item the focus lands on first (a page's default,
        /// its back item, a list's first cell) then makes no view in the key's frame. Items never focused keep none.
        /// </summary>
        public void PrepareLook()
        {
            if (bare || seamView != null || rimDark != null || !HasBody()) return;
            MakeLook();
            if (Focused) return;
            seamView?.Hide();
            rimDark?.Hide();
            rimLight?.Hide();
        }

        void MakeLook()
        {
            if (seam && SolidFocus)
            {
                // Fokus: one solid fill of the control's shape under its label (Android's focusSolid on Klar's controls).
                seamView = Basics.NinePatch(Basics.Fill(Math.Min(Radius, BoxH / 2)));
                Basics.Tint(seamView, Th.FocusSolid.Value);
                Add(seamView);
                seamView.LowerToBottom();
            }
            else if (seam)
            {
                seamView = Basics.NinePatch(Basics.Seam(BoxH));
                Add(seamView);
                seamView.LowerToBottom();
            }
            else
            {
                var r = RimShape.r;
                rimDark = Basics.NinePatch(Basics.RimDark(r), borderOnly: true);
                Add(rimDark);
                rimDark.SiblingOrder = under;
                rimLight = Basics.NinePatch(Basics.RimLight(r), borderOnly: true);
                Add(rimLight);
            }
            PlaceLook();
        }

        void PlaceLook()
        {
            if (seamView != null)
            {
                int room = SolidFocus ? 0 : Basics.SeamRoom;
                seamView.Position2D = new Position2D((int)BoxX - room, (int)BoxY - room);
                seamView.Size2D = new Size2D((int)BoxW + 2 * room, (int)BoxH + 2 * room);
            }
            if (rimDark != null)
            {
                var (x, y, w, h, _) = RimShape;
                var p = new Position2D((int)x - Basics.RimRoom, (int)y - Basics.RimRoom);
                var s = new Size2D((int)w + 2 * Basics.RimRoom, (int)h + 2 * Basics.RimRoom);
                rimDark.Position2D = p;
                rimDark.Size2D = s;
                rimLight.Position2D = p;
                rimLight.Size2D = s;
            }
        }

        /// <summary>The rim's shape moved (the slider's strip, a round card's circle): its views follow.</summary>
        protected void RimMoved() => PlaceLook();

        /// <summary>The rim's corner changed (a square cover that turned round): its pictures for the new radius, placed.</summary>
        protected void RimRadiusChanged()
        {
            if (rimDark == null) return;
            var r = RimShape.r;
            Basics.SetNinePatch(rimDark, Basics.RimDark(r), borderOnly: true);
            Basics.SetNinePatch(rimLight, Basics.RimLight(r), borderOnly: true);
            PlaceLook();
        }

        public virtual void SetFocused(bool on)
        {
            if (on == Focused) return;
            Focused = on;
            if (on && !bare && seamView == null && rimDark == null) MakeLook();
            if (seamView != null) { if (on) seamView.Show(); else seamView.Hide(); }
            if (rimDark != null) { if (on) { rimDark.Show(); rimLight.Show(); } else { rimDark.Hide(); rimLight.Hide(); } }
            if (seam && on) RaiseToTop();
            OnFocus(on);
            FocusChanged?.Invoke(this, on);
        }

        /// <summary>The element's own look for the focus (a label's weight or colour, a fill).</summary>
        protected virtual void OnFocus(bool on) { }

        /// <summary>The rim while focused, unless the element marks a part of itself instead (an order row's handle): false hides it.</summary>
        protected void ShowRim(bool on)
        {
            if (rimDark == null) return;
            if (on && Focused) { rimDark.Show(); rimLight.Show(); } else { rimDark.Hide(); rimLight.Hide(); }
        }

        /// <summary>OK: the select sound and the action.</summary>
        public void Click()
        {
            Sounds.Play("select");
            Ok?.Invoke();
        }

        /// <summary>The shape on screen (the focus search's rectangle: the same for rim and seam).</summary>
        public FocusRect ShapeRect()
        {
            var (x, y) = Ui.TopLeft(this);
            return FocusRect.Of(x + BoxX, y + BoxY, BoxW, BoxH);
        }

        // The shell's focus search (Host/Screen.cs) sees the shape and leaves out what reads only.
        FocusRect IFocusArea.FocusArea() => ShapeRect();
        bool IFocusable.Focusable => CanFocus;
        bool IKeyItem.HandleKey(string k) => Keys != null && Keys(k);

        /// <summary>Fairy anchor on screen (resting layout position): x, y, scale.</summary>
        public virtual (float x, float y, float scale) Anchor()
        {
            var (x, y) = Ui.TopLeft(this);
            return (x + BoxX + BoxW * FairyX, y + BoxY + BoxH * FairyY, FairyScale);
        }

        /// <summary>Shown with every parent (Android's isShown).</summary>
        public bool IsShown => Ui.VisibleChain(this);

        /// <summary>
        /// Loads [url] (cropped to [w] × [h]) for what the item shows now (<see cref="Payload"/>) and hands the local file
        /// to [set]; the previous request is dropped first, so a recycled cell never waits for, or fetches, the picture of
        /// an item that scrolled away. [set] gets null at once (no old picture under a new title).
        /// </summary>
        internal void LoadPicture(string url, int w, int h, Action<string> set)
        {
            Request?.Cancel();
            Request = null;
            PicturesDropped = false;
            set(null);
            if (url == null) return;
            var p = Payload;
            Request = ImageCache.Load(url, w, h, false, f => { if (ReferenceEquals(Payload, p) && HasBody()) { Request = null; set(f); } });
        }
    }
}
