using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Stack
{
    /// <summary>
    /// The Apps page's behaviour in every design (Android's ui/pages/AppsShared.kt, owner 2026-12-04, variant B „Bühne“,
    /// drafts `docs/design/apps/` b1–b6): one row „Deine Apps“ (<see cref="AppsRepo"/>: the owner's order, hidden ones left
    /// out) and above it the stage of the focused app, which a design draws (<see cref="ShowStage"/>); OK opens the app (the
    /// operator's TV app resumes live TV), a long OK its options (the stack's sheet: Öffnen · Anordnen · Ausblenden; Tizen
    /// has no app settings page to link), „Anordnen“ lifts it out of the row: ‹ › move it, OK drops it there
    /// (`apps.order`), Back puts it back. Up from the row reaches the stage's buttons. Shared code: names no design.
    /// </summary>
    abstract class AppsBase : StackPage
    {
        static readonly IReadOnlyList<AppItem> None = new AppItem[0];
        protected IReadOnlyList<AppItem> Items { get; private set; } = None;
        /// <summary>What runs on the channel watched last (the live TV app's stage), asked when that app has the focus.</summary>
        protected LiveNow Live { get; private set; }
        int liveAsked = int.MinValue;
        IDisposable watch;
        bool showing;

        protected AppsBase(IStackHost host) : base(host)
        {
            // Order or hidden apps changed through the API or Einstellungen while the page shows.
            PluginRegistry.Config?.OnChange(this, () => { if (showing && arranging < 0 && HasBody()) Load(); });
        }

        /// <summary>The row; made by the design (<see cref="MakeRow"/>).</summary>
        protected abstract RecyclingRow<AppTile> Row { get; }

        /// <summary>The design's stage for [item] (null: no apps); <see cref="Live"/> filled for the live TV app once known.</summary>
        protected abstract void ShowStage(AppItem item);

        /// <summary>The design's stage while [item] is arranged: at [place] of [total].</summary>
        protected abstract void ShowArrange(AppItem item, int place, int total);

        /// <summary>The stage's first button (Up from the row), or null.</summary>
        protected abstract IFocusItem StageFirst();

        /// <summary>What takes the focus without apps („‹ Zurück“ in Klar).</summary>
        protected virtual IFocusItem Fallback => null;

        /// <summary>How far the arranged tile rises (px) and its scale; its neighbours make <see cref="ArrangeRoom"/> on each side.</summary>
        protected virtual float ArrangeRise => Px(32f);
        protected virtual float ArrangeScale => 1.06f;
        protected virtual float ArrangeRoom => Px(24f);

        protected override IRecycling Content => Row;

        public override IFocusItem DefaultFocus()
        {
            var r = Row;
            if (r != null && r.Count > 0 && r.Ready()) return r.CellFor(r.FocusIndex);
            return StageFirst() ?? Fallback ?? (r?.CellFor(r.FocusIndex));
        }

        /// <summary>
        /// The row of app tiles (<see cref="AppTile"/>, [lift] for the focused one), its cells wired to open, the options and
        /// arranging; [room] above the tiles for the arranged one's rise.
        /// </summary>
        protected RecyclingRow<AppTile> MakeRow(float cellW, float cellH, float gap, float lift, int room)
        {
            var r = new RecyclingRow<AppTile>(cellW, cellH, gap, () => Wire(new AppTile(Th, lift)), (c, i) =>
            {
                var a = i < Items.Count ? Items[i] : null;
                c.Item = a;
                c.Payload = a;
            });
            r.TopRoom = room;
            r.OnFocusIndex = i => { if (arranging < 0) ShowStage(i < Items.Count ? Items[i] : null); };
            return r;
        }

        AppTile Wire(AppTile c)
        {
            c.Ok = () =>
            {
                if (arranging >= 0) { DropArrange(); return; }
                if (c.Payload is AppItem a) Open(a, c);
            };
            c.LongOk = () =>
            {
                if (arranging >= 0) { DropArrange(); return; }
                if (c.Payload is AppItem a) Options(a, c);
            };
            c.Keys = k =>
            {
                if (arranging >= 0) return ArrangeKey(k);
                return k == "Up" && StageFirst() is IFocusItem s && Ui.VisibleChain(s.View) && RequestFocus(s);
            };
            return c;
        }

        /// <summary>The focused app (the row's current one, also while the stage's buttons have the focus).</summary>
        protected AppItem Current() => Row != null && Row.FocusIndex < Items.Count ? Items[Row.FocusIndex] : null;

        /// <summary>Down from a stage button: the row's current tile.</summary>
        protected bool ToRow() => Row.Count > 0 && Row.FocusCurrent();

        /// <summary>Asks for the apps (the list on a worker); the same app keeps the focus where it went.</summary>
        public void Load()
        {
            AppsRepo.Load(l =>
            {
                if (arranging >= 0 || !HasBody()) return;
                var was = Current()?.Id;
                int at = Row.FocusIndex;
                Items = l.Shown;
                // The same app keeps the focus; a hidden one hands it to the app now at its place.
                int keep = Items.Select(a => a.Id).ToList().IndexOf(was);
                if (keep < 0) keep = Math.Min(at, Items.Count - 1);
                bool had = Row.Owns(Main.Focused);
                Row.SetCount(Items.Count);
                Row.Rebind();
                if (had && keep >= 0 && IsShown) Row.FocusCurrent(keep);
                ShowStage(Current());
            });
        }

        IPageHost Main => Act;

        /// <summary>The live TV app's stage: what runs on the channel watched last (asked again after a minute).</summary>
        protected void AskLive(AppItem item)
        {
            if (!item.Live || Environment.TickCount - liveAsked < 60_000 && Live != null) return;
            liveAsked = Environment.TickCount;
            LiveTvRepo.LastNow(l =>
            {
                if (!HasBody()) return;
                Live = l;
                if (Current()?.Live == true && arranging < 0) ShowStage(Current());
            });
        }

        public override void OnShown()
        {
            showing = true;
            watch?.Dispose();
            watch = AppsRepo.Listen(() => { if (showing && HasBody()) Load(); });
            Load();
        }

        public override void OnHidden()
        {
            showing = false;
            watch?.Dispose();
            watch = null;
            if (arranging >= 0) CancelArrange();
        }

        // ---- actions -------------------------------------------------------------------------------------------------

        /// <summary>Starts [item] (the operator's TV app: live TV as it was), the fairy into [from].</summary>
        protected void Open(AppItem item, View from) => Act.Launch(item.Id, from);

        /// <summary>„Programm“: Ansehen's Live-TV guide.</summary>
        protected void OpenGuide() => Act.Navigate("live");

        /// <summary>The options of [item] (b3) beside [from] (its tile: the stack's sheet lights it).</summary>
        protected void Options(AppItem item, FocusItem from)
        {
            var tile = from as AppTile ?? Row.CellFor(Row.FocusIndex);
            if (tile == null) return;
            Host.Options(tile, item.Label, AppsRepo.Kind(item), new[]
            {
                new SheetEntry("play", T("apps.open"), () => Open(item, tile)),
                new SheetEntry("updown", T("apps.arrange"), () => StartArrange(item)),
                new SheetEntry("remove", T("apps.hide"), () => Hide(item)),
            }, new SheetEntry[0]);
        }

        void Hide(AppItem item)
        {
            AppsRepo.SetHidden(item.Id, true);
            Act.Say(T("apps.hidden_note", item.Label), 6);
        }

        // ---- arranging (b4) -------------------------------------------------------------------------------------------

        /// <summary>The arranged app's index (−1: not arranging).</summary>
        protected int arranging = -1;
        IReadOnlyList<AppItem> before = None;
        int startedAt = -1;
        ImageView arrowLeft, arrowRight;
        View leftMark, rightMark;

        void StartArrange(AppItem item)
        {
            int i = Items.ToList().IndexOf(item);
            if (i < 0) return;
            before = Items;
            startedAt = i;
            arranging = i;
            Row.FocusCurrent(i);
            Raise();
        }

        bool ArrangeKey(string k)
        {
            switch (k)
            {
                case "Left": MoveTo(arranging - 1); return true;
                case "Right": MoveTo(arranging + 1); return true;
                case "Up":
                case "Down": return true;
                default: return false;
            }
        }

        void MoveTo(int j)
        {
            if (j < 0 || j >= Items.Count || j == arranging) return;
            SettleAll();
            Items = AppsModel.Move(Items, arranging, j);
            arranging = j;
            Row.Rebind();
            Row.FocusCurrent(j);
            Raise();
        }

        /// <summary>Back while arranging: everything as before.</summary>
        public override bool Dismiss()
        {
            if (arranging < 0) return false;
            CancelArrange();
            return true;
        }

        void CancelArrange()
        {
            int at = startedAt;
            Items = before;
            EndArrange();
            Row.Rebind();
            if (IsShown) Row.FocusCurrent(at);
            ShowStage(Current());
        }

        static readonly Vector3 ZAxis = new Vector3(0, 0, 1);

        void DropArrange()
        {
            AppsRepo.SetOrder(Items.Select(a => a.Id).ToList());
            EndArrange();
            ShowStage(Current());
        }

        void EndArrange()
        {
            SettleAll();
            arranging = -1;
            leftMark?.Hide();
            rightMark?.Hide();
        }

        /// <summary>The arranged tile up, its neighbours aside, the arrows beside it; the stage explains the keys.</summary>
        void Raise()
        {
            int i = arranging;
            if (i < Items.Count) ShowArrange(Items[i], i + 1, Items.Count);
            // The row binds the current cell at once; its neighbours a tick later: placed once they are there.
            MainTimer.After(60, () => Ui.Safe("apps arrange", () => { if (arranging == i && HasBody()) PlaceRaised(); }));
            PlaceRaised();
        }

        void PlaceRaised()
        {
            int i = arranging;
            if (Row.CellFor(i) is AppTile c) c.Raise(ArrangeRise, ArrangeScale, 0f);
            if (Row.CellFor(i - 1) is AppTile l) l.Raise(0f, 1f, -ArrangeRoom);
            if (Row.CellFor(i + 1) is AppTile r) r.Raise(0f, 1f, ArrangeRoom);
            PlaceArrows();
        }

        /// <summary>‹ or › beside the arranged tile (b4): a light disc with a dark chevron; never focused. Made at the first arranging.</summary>
        void MakeArrows()
        {
            if (leftMark != null) return;
            int d = (int)Px(44f);
            (View mark, ImageView arrow) Make(bool left)
            {
                var box = Basics.Placed(new View());
                box.Size2D = new Size2D(d, d);
                var disc = Basics.NinePatch(Basics.Fill(d / 2f));
                Basics.Tint(disc, Th.Light);
                Basics.Frame(disc, 0, 0, d, d);
                box.Add(disc);
                var a = LineIcons.Picture("chevron", LineIcons.Sheet, Th.FocusSolid.HasValue ? Th.FocusInk : Th.Ink); // dark on the light disc in every design
                LineIcons.Centre(a, LineIcons.Sheet, d / 2f, d / 2f);
                if (left) a.Orientation = new Rotation(new Radian((float)Math.PI), ZAxis);
                box.Add(a);
                box.Hide();
                Add(box);
                return (box, a);
            }
            (leftMark, arrowLeft) = Make(true);
            (rightMark, arrowRight) = Make(false);
        }

        void PlaceArrows()
        {
            MakeArrows();
            if (!(Row.CellFor(arranging) is AppTile c)) return;
            var (cx0, cy0) = Ui.TopLeft(c);
            var (mx, my) = Ui.TopLeft(this);
            var (rx, ry) = c.RowPlace;
            // The tile's place in the row (its raise moved it), centred: the arrows beside its scaled shape.
            float x = cx0 - (c.PositionX - rx) - mx, y = cy0 - (c.PositionY - ry) - my;
            float d = Px(44f);
            float cx = x + c.ViewW / 2f, cy = y + c.ViewH / 2f - ArrangeRise;
            float half = c.ShapeW * ArrangeScale / 2;
            leftMark.Position2D = new Position2D((int)(cx - half - ArrangeRoom / 2 - d / 2 - Px(6f)), (int)(cy - d / 2));
            rightMark.Position2D = new Position2D((int)(cx + half + ArrangeRoom / 2 - d / 2 + Px(6f)), (int)(cy - d / 2));
            if (arranging > 0) leftMark.Show(); else leftMark.Hide();
            if (arranging < Items.Count - 1) rightMark.Show(); else rightMark.Hide();
            leftMark.RaiseToTop();
            rightMark.RaiseToTop();
        }

        /// <summary>Every tile at rest (no rise, no room made).</summary>
        void SettleAll()
        {
            for (int j = 0; j < Items.Count; j++) (Row.CellFor(j) as AppTile)?.Settle();
        }
    }
}
