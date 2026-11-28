using System;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi
{
    /// <summary>
    /// A subpage (the wizard, the phone page, a plugin's setup, a pairing request; Android's ui/subpages/SubpageScreen.kt):
    /// glass cards over the design's dark gradient and a <see cref="SubHeader"/>. Built lazily on first show (or ahead),
    /// then kept.
    /// </summary>
    abstract class SubpageScreen : Screen
    {
        protected SubpageScreen(IPageHost host) : base(host) { }

        /// <summary>The design's dark gradient, made for light text.</summary>
        public override string Art => ThemeArt.Dark;

        /// <summary>A mode of its own with its own Back: no header tools.</summary>
        public override bool Fullscreen => true;
    }

    /// <summary>
    /// Subpage header (Android's SubHeader): "‹ Zurück" chip, icon + title, subtitle, laid out like Android's vertical
    /// LinearLayout on the page grid (the header's origin is the page's 72 dp edge, 16 dp from the top).
    /// </summary>
    sealed class SubHeader : View
    {
        /// <summary>The header's top margin on every page (dp), the Back chip's height, the gap to the title row, the title's size.</summary>
        public const int Top = 16, BackH = 28, TitleGap = 6;
        public const float TitleSp = 31f, SubtitleSp = 16f;
        /// <summary>The title row's icon (dp; as tall as the title's capitals) and its gap to the title.</summary>
        const int IconDp = 28, IconGap = 11;

        public readonly ChipButton Back;
        readonly ImageView icon;
        readonly TextLabel title, subtitle;

        public SubHeader(string title, string subtitle, string icon, Action onBack)
        {
            Ui.TopLeftPlaced(this);
            Back = new ChipButton(T("common.back"), Icons.Res("arrow_back_ios_new"), 13f, BackH) { Ok = onBack };
            // Android: leftMargin −10 dp, so the visible chip starts on the page edge (its glow pad lies outside).
            Back.Place(-Back.GlowPad, 0);
            Add(Back);
            int row = RowTop;
            this.title = Labels.Label(title, TitleSp, Fonts.SemiBold);
            float lineH = Fonts.LineHeight(this.title.PixelSize);
            int rowH = Math.Max(IconDp.Dp(), (int)lineH);
            this.icon = new ImageView(Ui.Res(Icons.Res(icon)));
            Ui.TopLeftPlaced(this.icon);
            this.icon.Size2D = new Size2D(IconDp.Dp(), IconDp.Dp());
            this.icon.Position2D = new Position2D((-2).Dp(), row + (rowH - IconDp.Dp()) / 2);
            Add(this.icon);
            this.title.Position2D = new Position2D((IconDp - 2 + IconGap).Dp(), row + (int)((rowH - lineH) / 2));
            Add(this.title);
            this.subtitle = Labels.Label(subtitle, SubtitleSp, Fonts.Regular, Colors.TextDim);
            this.subtitle.Position2D = new Position2D(2.Dp(), row + rowH + 4.Dp());
            Add(this.subtitle);
            Size2D = new Size2D(Ui.W - 2 * Grid.Edge.Dp(), (int)(this.subtitle.PositionY + Fonts.LineHeight(this.subtitle.PixelSize)));
            Fit(this.title);
            Fit(this.subtitle);
        }

        /// <summary>A text longer than the header's width ends with "…" at its right edge (the page grid's).</summary>
        void Fit(TextLabel t)
        {
            float max = SizeWidth - t.PositionX;
            if (Ui.NaturalWidth(t) > max) t.Size2D = new Size2D((int)max, (int)Fonts.LineHeight(t.PixelSize));
        }

        /// <summary>The title row's top in the header: below the Back chip (with its 10 dp glow pad on both sides) and the gap.</summary>
        static int RowTop => (BackH + 20 + TitleGap).Dp();
    }

    /// <summary>
    /// A page key Navi does not know (an old mapping, an API client's typo; Android's GoneScreen): never a page titled with
    /// the key; Start instead, and the fairy says the page is gone (a toast with her off). Empty on Start's background,
    /// left at once.
    /// </summary>
    sealed class GoneScreen : Screen
    {
        readonly string key;
        readonly View root = new PageLayout();

        public GoneScreen(IPageHost host, string key) : base(host) { this.key = key; }

        public override string Key => key;
        public override View Root => root;
        public override bool OneShot => true;
        public override string Art => Host.Kit.Theme.Pages.TryGetValue(Navi.Core.Navigation.Nav.Start, out var a) ? a : null;

        public override IFocusItem DefaultFocus() => null;

        public override void OnShow()
        {
            Ui.Post(() =>
            {
                if (Host.Current != this) return;
                Host.GoHome();
                Host.Say(T("nav.page_gone"), 4);
            });
        }
    }
}
