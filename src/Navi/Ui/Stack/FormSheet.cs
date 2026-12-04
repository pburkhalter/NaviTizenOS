using System;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using FocusDir = Navi.Core.Navigation.FocusDirection;

namespace Navi.Stack
{
    /// <summary>
    /// A sheet with a form of its own over a stack's view (owner 2026-11-29, H2: the request and problem sheets, s1/s4;
    /// Android's Sheet subclasses with <c>lit = false</c>): the whole page dimmed, the sheet beside the item it came from
    /// (Android's place: right of it, else left of it, else on the content's side away from it; its bottom on the item's
    /// bottom, between 120 and the content's bottom). The focus stays inside (<see cref="Move"/>); Back closes it and the
    /// focus goes back to the item. Tizen: one per type and stack (<see cref="IStackHost.Form{T}"/>), built ahead in idle
    /// steps (<see cref="Grow"/>) and bound when it opens, where Android makes one per opening. While
    /// <see cref="KeepOnHide"/> its page may be hidden behind another one (the phone page for a note) without closing it.
    /// </summary>
    abstract class FormSheet : FixedLayer, IFocusMover
    {
        protected readonly IStackHost Host;
        protected readonly Theme Th;
        readonly View dim;
        /// <summary>The sheet's panel; its parts lie in it (positions relative to its top left).</summary>
        protected readonly FixedLayer Box = new FixedLayer();
        readonly ImageView panel;
        IFocusItem opener;
        bool open;

        protected FormSheet(IStackHost host)
        {
            Host = host;
            Th = host.Th;
            dim = Basics.Box(1, 1);
            dim.BackgroundColor = Colors.C(Th.Dim);
            Add(dim);
            Basics.Frame(dim, 0, 0, Ui.W, Ui.H);
            Add(Box);
            panel = Box.Put(Basics.NinePatch(Basics.Fill(Th.PanelRadius)), 0, 0, 1, 1);
            Basics.Tint(panel, Th.Sheet);
            Hide();
        }

        /// <summary>Where the focus goes when it closes (the stack's give-back: a recycled cell's current item, else the view's default).</summary>
        internal Action<IFocusItem> GiveBack;

        public bool IsOpen => open;

        /// <summary>It stays open while its page is hidden (s4 waits for the phone page's note); else hiding the page closes it.</summary>
        public virtual bool KeepOnHide => false;

        /// <summary>Built ahead: one more part a step; false when all are there.</summary>
        public virtual bool Grow() => false;

        /// <summary>The first focus when it opens.</summary>
        protected abstract IFocusItem First();

        /// <summary>It closed (Back, an action, its page hidden): what it waits for ends.</summary>
        protected virtual void Closed() { }

        protected float Px(float v) => Th.Px(v);

        /// <summary>Lays the panel out at [w] × [h] beside [from] (Android's Sheet.place).</summary>
        protected void Place(FocusItem from, float w, float h)
        {
            float m = Th.Margin, right = Th.CanvasW * Th.Scale - m, gap = Th.CardGap, x, bottom;
            if (from == null || !from.View.HasBody()) { x = (m + right - w) / 2; bottom = (Px(1080f) + h) / 2; }
            else
            {
                var r = ((IFocusArea)from).FocusArea();
                x = r.Right + gap + w <= right ? r.Right + gap
                    : r.Left - gap - w >= m ? r.Left - gap - w
                    : (r.Left + r.Right) / 2f > (m + right) / 2 ? m : right - w;
                bottom = r.Bottom;
            }
            float y = Math.Max(Px(120f), Math.Min(bottom - h, Px(Basics.ContentBottom) - h));
            Box.Position2D = new Position2D((int)x, (int)y);
            Basics.Frame(panel, 0, 0, w, h);
        }

        /// <summary>Shows it (after the subclass bound and placed it) with the focus on <see cref="First"/>; [from] gets the focus back.</summary>
        protected void Opened(FocusItem from)
        {
            opener = from;
            open = true;
            Show();
            RaiseToTop();
            Basics.FocusHost?.RequestFocus(First());
        }

        /// <summary>Closes it; [focus]: back to the item it was opened on.</summary>
        public void Close(bool focus)
        {
            if (!open) return;
            open = false;
            Hide();
            Closed();
            var o = opener;
            opener = null;
            if (focus) GiveBack?.Invoke(o);
        }

        public abstract IFocusItem Move(IFocusItem focused, FocusDir dir);

        public abstract bool Owns(IFocusItem item);
    }
}
