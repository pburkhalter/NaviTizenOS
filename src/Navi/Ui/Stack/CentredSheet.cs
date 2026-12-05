using System;
using System.Collections.Generic;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Stack
{
    /// <summary>
    /// A centred sheet over a stack's view (Android's Sheet with centred: Musik's „Gäste“ and its volume): the whole page
    /// dimmed, the light panel in the middle; the focus stays inside (<see cref="IFocusMover"/>: Android's focusSearch), Back
    /// closes it (the page's <see cref="StackPage.Dismiss"/>) and the focus goes back to <see cref="From"/>. Its parts are
    /// made once (built ahead with the view), so an opening only binds.
    /// </summary>
    abstract class CentredSheet : FixedLayer, IFocusMover
    {
        protected readonly Theme Th;
        readonly View dim;
        readonly ImageView panel;
        /// <summary>The panel's content, placed at its top left.</summary>
        protected readonly FixedLayer Box = new FixedLayer();
        readonly List<IFocusItem> items = new List<IFocusItem>();
        readonly List<IFocusItem> scratch = new List<IFocusItem>();
        /// <summary>The item it was opened from (the focus goes back there).</summary>
        public IFocusItem From;
        protected float W, H;

        protected CentredSheet(Theme th)
        {
            Th = th;
            dim = Basics.Box(Ui.W, Ui.H);
            dim.BackgroundColor = Colors.C(th.Dim);
            Add(dim);
            Add(Box);
            panel = Box.Put(Basics.NinePatch(Basics.Fill(th.PanelRadius)), 0, 0, 1, 1);
            Basics.Tint(panel, th.Sheet);
            Hide();
        }

        /// <summary>[w] × [h] in the middle of the page (Android's place with centred), inside the margins and above the overscan band.</summary>
        protected void Place(float w, float h)
        {
            W = w;
            H = h;
            float m = Th.Margin, right = Th.CanvasW * Th.Scale - m;
            float x = (m + right - w) / 2;
            float y = Math.Max(Th.Px(120f), Math.Min((Th.Px(1080f) - h) / 2, Th.Px(Basics.ContentBottom) - h));
            Box.Position2D = new Position2D((int)x, (int)y);
            Basics.Frame(panel, 0, 0, w, h);
        }

        /// <summary>An item of the sheet (the focus moves among them).</summary>
        protected T Own<T>(T item, float x, float y, float w, float h) where T : FocusItem
        {
            Box.Item(item, x, y, w, h);
            items.Add(item);
            return item;
        }

        /// <summary>The first focus when it opens.</summary>
        public abstract IFocusItem First();

        public IFocusItem Move(IFocusItem focused, Core.Navigation.FocusDirection dir)
        {
            if (!Owns(focused)) return null;
            scratch.Clear();
            foreach (var i in items) if (Ui.VisibleChain(i.View) && (!(i is IFocusable f) || f.Focusable)) scratch.Add(i);
            return Core.Navigation.FocusFinder.Find(focused, dir, scratch, Screen.RectOf) ?? focused;
        }

        public bool Owns(IFocusItem item) => item != null && items.Contains(item);
    }
}
