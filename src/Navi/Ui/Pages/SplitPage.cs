using Navi.Kit;
using Navi.Stack;
namespace Navi.Pages
{
    /// <summary>
    /// The design's split view (Android's ui/pages/SplitPage.kt; render.py layout "split-list": 13 album, 52 playlist,
    /// 15/45/46 console details): a calm panel on the left (a big line, a muted line, two lines of text, the primary
    /// action) and a list on the right under its label (rows with ›, 82 px, 100 apart, a <see cref="RecyclingGrid{C}"/> of
    /// one column, so long track lists stay cheap). Right from the action enters the list at its focused row, Left from a
    /// row returns to the action.
    /// </summary>
    abstract class SplitPage : StackPage
    {
        protected readonly BackButton BackItem;
        protected readonly (BaselineText title, BaselineText subtitle) Head;
        protected readonly BaselineText Hero, Meta, Desc;
        protected readonly TextButton Action;
        /// <summary>A second action under the first one ("Zufallswiedergabe"), hidden unless a page gives it a label.</summary>
        protected readonly TextButton Second;
        protected readonly float ListX;
        protected readonly BaselineText ListLabel;
        /// <summary>A line in place of the list (a playlist that plays as a whole, nothing found).</summary>
        protected readonly BaselineText Note;
        protected readonly RecyclingGrid<ListRow> List;

        protected SplitPage(IStackHost host, bool playIcon) : base(host)
        {
            BackItem = this.Back();
            Head = Heading("", "");
            Action = new TextButton(Th, "", primary: true, play: playIcon);
            Second = new TextButton(Th, "", primary: false);
            ListX = M + Px(646f);
            // The panel (render.py: x margin, y 278, 570 × 540, '#ffffff44', radius 28): one calm view.
            Put(new PanelSurface(Th.Panel, Th.PanelRadius), M, Px(278f), Px(570f), Px(540f));
            float x = M + Px(36f);
            Hero = Text(Th.DisplaySmall, Th.Ink, 700, x, Px(350f), Px(498f));
            Meta = Text(Th.Body, Th.Muted, 400, x, Px(398f), Px(498f));
            Desc = Text(Th.Body, Th.Ink, 400, x, Px(453f), Px(498f), maxLines: 2);
            Item(Action, x, Px(520f), Px(160f), Th.ButtonHeight);
            // Under the primary action inside the panel (the design's 13 names it; render.py's split list draws one action).
            Item(Second, x, Px(604f), Px(160f), Th.ButtonHeight);
            Second.Hide();
            ListLabel = Text(Th.Section, Th.Ink, 700, ListX, Px(302f), Right - ListX);
            Note = Text(Th.Body, Th.Muted, 400, ListX, Px(372f), Right - ListX, maxLines: 2);
            int pad = Basics.RimPad(Th);
            List = new RecyclingGrid<ListRow>(1, Right - ListX, Px(82f), 0f, Px(100f), () =>
            {
                var r = new ListRow(Th, valueRight: true) { Link = true };
                r.Ok = () => RowClicked(r);
                r.Keys = k => k == "Left" && Action.Visibility && RequestFocus(Action);
                return r;
            }, (c, i) => BindRow(c, i));
            Put(List, ListX - pad, Px(332f) - pad, Right - ListX + 2 * pad, Basics.RowsHeight(Th, Px(332f), Px(82f), Px(100f)));
            // Right, and Down from the lowest action, go to the list's row (the first on a new page), never to whichever row
            // the geometry finds beside the button.
            Action.Keys = k => (k == "Right" || k == "Down" && !Second.Visibility) && List.Count > 0 && List.FocusCurrent();
            Second.Keys = k => (k == "Right" || k == "Down") && List.Count > 0 && List.FocusCurrent();
        }

        /// <summary>Sets the second action's label ("" hides it) and what it does.</summary>
        protected void SecondLabel(string label, System.Action onClick = null)
        {
            if (string.IsNullOrEmpty(label) && Second.Focused && Action.Visibility) RequestFocus(Action);
            Second.Label = label;
            Second.Ok = onClick;
            Resize(Second, Second.WidthFor());
            if (string.IsNullOrEmpty(label)) Second.Hide(); else Second.Show();
        }

        /// <summary>Sets the action's label and fits its pill to it.</summary>
        protected void ActionLabel(string label)
        {
            Action.Label = label;
            Resize(Action, Action.WidthFor());
            if (string.IsNullOrEmpty(label)) Action.Hide(); else Action.Show();
        }

        public override IFocusItem DefaultFocus()
        {
            var cell = List.Ready() ? List.CellFor(List.FocusIndex) : null;
            if (cell != null) return cell;
            return Action.Visibility ? (IFocusItem)Action : BackItem;
        }

        protected abstract void BindRow(ListRow c, int i);

        protected abstract void RowClicked(ListRow c);
    }
}
