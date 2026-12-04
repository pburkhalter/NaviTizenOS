using Navi.Core.Content;
using Navi.Core.Theming;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Kit
{
    /// <summary>
    /// An app as a tile (Android's ui/kit/AppTile.kt: the Apps page's row, the full-screen Start's small tiles): its icon
    /// and name on the calm surface (Tizen's apps have an icon only, no TV banner, so Android's banner branch is not here).
    /// The icon is a local file DALi decodes at the tile's size when it shows. [lift] &gt; 1: the focused tile comes up by
    /// that scale (owner 2026-12-04, Fokus's Apps: ≈ 3.5 %), one animation of this view (its field reused).
    /// </summary>
    sealed class AppTile : FocusItem, IHasPictures
    {
        const int LiftMs = 140;
        readonly float lift;
        AppItem item;
        /// <summary>The app's icon file (<see cref="Apps.Icon"/>, asked when the tile is bound and sized).</summary>
        string art;
        bool asked;
        readonly ImageView surface, icon;
        readonly BaselineText label;
        string iconShown;
        Animation liftAnim;

        public AppTile(Theme th, float lift = 1f) : base(th)
        {
            this.lift = lift;
            surface = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(surface, th.Surface);
            icon = AddOver(Basics.Placed(new ImageView()));
            label = AddOver(new BaselineText(th.Body, th.Ink, 600, HorizontalAlignment.Center));
            Arrange();
        }

        /// <summary>The app it shows (null: none).</summary>
        public AppItem Item
        {
            get => item;
            set
            {
                if (value == item && asked) return;
                item = value;
                art = null;
                asked = false;
                Name = value?.Label ?? "";
                label.Set(value?.Label ?? "");
                if (value != null) AskArt(value);
                Arrange();
            }
        }

        /// <summary>Its picture goes (a trim); the next bind asks for it again.</summary>
        public void DropPictures()
        {
            art = null;
            asked = false;
            Arrange();
        }

        protected override void Sized()
        {
            if (item != null && !asked) AskArt(item);
            Arrange();
        }

        void AskArt(AppItem a)
        {
            if (BoxW <= 0f) return;
            asked = true;
            art = Apps.Icon(a);
        }

        /// <summary>The calm surface, the icon (42 % of the height, 14 % from the top) and the name 16 % above the bottom; the name alone without an icon.</summary>
        void Arrange()
        {
            if (BoxW <= 0f || item == null) { surface.Hide(); icon.Hide(); label.Hide(); return; }
            Basics.Frame(surface, BoxX, BoxY, BoxW, BoxH);
            surface.Show();
            if (art != null)
            {
                float s = BoxH * 0.42f;
                if (iconShown != art) { iconShown = art; icon.ResourceUrl = art; }
                Basics.Frame(icon, BoxX + BoxW / 2 - s / 2, BoxY + BoxH * 0.14f, s, s);
                icon.Show();
                label.Place(BoxX + BoxW / 2, BoxY + BoxH - BoxH * 0.16f, BoxW - Th.Px(24f));
            }
            else
            {
                icon.Hide();
                label.Place(BoxX + BoxW / 2, BoxY + BoxH / 2 + Th.Body * 0.36f, BoxW - Th.Px(24f));
            }
            label.Show();
        }

        protected override void OnFocus(bool on)
        {
            if (lift <= 1f) return;
            ScaleTo(on ? lift : 1f, LiftMs);
        }

        void ScaleTo(float s, int ms)
        {
            // One animation per tile, restarted: two animations on one property make the longer one win.
            if (liftAnim == null) liftAnim = new Animation(ms);
            else { liftAnim.Stop(); liftAnim.Clear(); }
            liftAnim.Duration = ms;
            liftAnim.AnimateTo(this, "Scale", new Vector3(s, s, 1f), new AlphaFunction(AlphaFunction.BuiltinFunctions.EaseOut));
            liftAnim.Play();
        }

        /// <summary>At rest at once (a recycled cell bound to another app, the page hidden, arranging over): no rise, no room.</summary>
        public void Settle()
        {
            if (liftAnim != null) { liftAnim.Stop(); liftAnim.Clear(); }
            float s = Focused && lift > 1f ? lift : 1f;
            Scale = new Vector3(s, s, 1f);
            if (raised) { raised = false; Position2D = new Position2D(restX, restY); }
        }

        /// <summary>Moved out of its row's place (<see cref="Raise"/>); the place its row gave it.</summary>
        bool raised;
        int restX, restY;

        /// <summary>
        /// Arranging (b4): lifted by [rise] px and scaled by [scale], moved sideways by [dx] (its neighbours make room); the
        /// row's place is kept for <see cref="Settle"/>. NUI has no translation apart from the position.
        /// </summary>
        public void Raise(float rise, float scale, float dx)
        {
            if (liftAnim != null) { liftAnim.Stop(); liftAnim.Clear(); }
            if (!raised) { raised = true; restX = (int)PositionX; restY = (int)PositionY; }
            Scale = new Vector3(scale, scale, 1f);
            Position2D = new Position2D(restX + (int)dx, restY - (int)rise);
        }

        /// <summary>Where the row put it (also while raised).</summary>
        public (int x, int y) RowPlace => raised ? (restX, restY) : ((int)PositionX, (int)PositionY);
    }
}
