using System.Collections.Generic;
using System.Linq;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;
using Console = Navi.Core.Content.Console;

namespace Navi.Focus
{
    /// <summary>
    /// Fokus's „Quellen“ (Android's ui/focus/FocusPlaySources.kt; mockup docs/designs/fokus/spielen_quellen): the TV's
    /// inputs as calm full-width rows — the input, the source's card art, its name with its note, its state at the right (in
    /// the accent while it is on). OK starts the source like the consoles (wakes it, switches the TV). Path „Home · Spielen
    /// · Quellen“.
    /// </summary>
    sealed class FocusSourcesPage : StackPage
    {
        const float Top = 170f, RowH = 124f, RowGap = 10f;
        readonly RecyclingGrid<SourceRow> grid;
        IReadOnlyList<Console> all = new Console[0];

        public FocusSourcesPage(IStackHost host) : base(host)
        {
            grid = new RecyclingGrid<SourceRow>(1, ContentW, Px(RowH), Px(RowGap), Px(RowH + RowGap), () =>
            {
                var r = new SourceRow(Th);
                r.Ok = () => { if (r.Console != null) Navi.Pages.PlayPages.StartConsole(Host, r.Console); };
                return r;
            }, (r, i) => r.Bind(i < all.Count ? all[i] : null));
            // The rows draw their focus themselves (no rim room around them).
            Put(grid, M, Px(Top), ContentW, Basics.RowsHeight(Th, Px(Top), Px(RowH), Px(RowH + RowGap)));
        }

        public override string Crumb => T("play.sources");

        public override string Art => Th.Pages.TryGetValue("play", out var a) ? a : null;

        protected override IRecycling Content => grid;

        public override IFocusItem DefaultFocus() => grid.Ready() ? grid.CellFor(grid.FocusIndex) : null;

        /// <summary>The inputs; asked again with the same ones, the focus stays where it is.</summary>
        public void Bind(IReadOnlyList<Console> list)
        {
            bool same = all.Select(c => c.Id).SequenceEqual(list.Select(c => c.Id));
            all = list;
            grid.SetCount(list.Count, keepFocus: same);
            grid.Rebind();
            if (IsShown && !same) grid.FocusCurrent(0);
        }
    }

    /// <summary>
    /// One input (the mockup's `.src`): idle no fill, focused the design's solid fill with dark text. Its parts are made
    /// once; a bind sets its texts and loads its picture.
    /// </summary>
    sealed class SourceRow : FocusItem, IHasPictures
    {
        /// <summary>The muted text on a focused (white) row.</summary>
        const uint DarkMuted = 0xFF3A3D44;
        const float InputW = 130f, PicW = 168f, PicH = 94f;
        readonly ImageView fill;
        readonly RoundImage picture;
        readonly BaselineText input, name, note, state;
        bool on, hasNote, hasPicture, loaded;

        public SourceRow(Theme th) : base(th, bare: true)
        {
            Radius = th.Px(14f);
            FairyX = 0.97f; FairyY = 0.1f; FairyScale = 0.42f;
            fill = AddOver(Basics.NinePatch(Basics.Fill(Radius)));
            Basics.Tint(fill, th.FocusSolid ?? th.Ink);
            fill.Hide();
            picture = AddOver(Basics.Placed(new RoundImage()));
            input = AddOver(new BaselineText(th.Px(22f), th.Muted, 500));
            name = AddOver(new BaselineText(th.Px(28f), th.Ink, 500));
            note = AddOver(new BaselineText(th.Px(21f), th.Muted, 400));
            state = AddOver(new BaselineText(th.Px(21f), th.Muted, 400, HorizontalAlignment.End));
        }

        public Console Console { get; private set; }

        public void Bind(Console c)
        {
            bool other = c?.Id != Console?.Id;
            Console = c;
            Payload = c;
            if (c == null) { Hide(); return; }
            Show();
            Name = string.Join(" · ", new[] { c.Input, c.Name }.Where(s => s.Length > 0));
            input.Set(c.Input);
            name.Set(c.Name);
            note.Set(c.Hint ?? "");
            state.Set(Navi.Pages.PlayPages.StateText(c));
            on = c.State == ConsoleState.Ready || c.State == ConsoleState.Online;
            var url = GamesRepo.ArtUrl(c.Id);
            bool pic = url != null, noteNow = !string.IsNullOrEmpty(c.Hint);
            if (pic != hasPicture || noteNow != hasNote) { hasPicture = pic; hasNote = noteNow; Arrange(); }
            if (other || !loaded)
            {
                loaded = true;
                LoadPicture(url, (int)Th.Px(PicW), (int)Th.Px(PicH), f => picture.Set(f));
            }
            Recolor();
        }

        public void DropPictures()
        {
            loaded = false;
            picture.Set(null);
        }

        protected override void Sized()
        {
            Basics.Frame(fill, BoxX, BoxY, BoxW, BoxH);
            Basics.Frame(picture, BoxX + Th.Px(28f + InputW), BoxY + (BoxH - Th.Px(PicH)) / 2, Th.Px(PicW), Th.Px(PicH));
            picture.Shape((int)Th.Px(PicW), (int)Th.Px(PicH), Th.Px(8f), Th.PlaceholderTop, Th.PlaceholderBottom);
            Arrange();
        }

        void Arrange()
        {
            if (BoxW <= 0) return;
            float x = BoxX + Th.Px(28f), cy = BoxY + BoxH / 2;
            input.Place(x, cy + Th.Px(8f), Th.Px(InputW - 8f));
            if (hasPicture) picture.Show(); else picture.Hide();
            float nx = x + Th.Px(InputW) + (hasPicture ? Th.Px(PicW + 28f) : 0f);
            float room = BoxX + BoxW - Th.Px(260f) - nx;
            // Without a note the name sits in the middle of the row.
            name.Place(nx, hasNote ? cy - Th.Px(4f) : cy + Th.Px(10f), room);
            note.Place(nx, cy + Th.Px(28f), room);
            if (hasNote) note.Show(); else note.Hide();
            state.Place(BoxX + BoxW - Th.Px(28f), cy + Th.Px(8f), Th.Px(220f));
        }

        protected override void OnFocus(bool focused)
        {
            if (focused) fill.Show(); else fill.Hide();
            Recolor();
        }

        void Recolor()
        {
            uint ink = Focused ? Th.FocusInk : Th.Ink, soft = Focused ? DarkMuted : Th.Muted;
            input.Color = soft;
            name.Color = ink;
            note.Color = soft;
            state.Color = Focused ? soft : on ? Th.On : Th.Muted;
        }
    }
}
