using System;
using Navi.Core.Theming;

namespace Navi.Kit
{
    /// <summary>
    /// A grid of covers across [layer]'s content width like the design's (Android's CoverGrid: five a row,
    /// <see cref="Theme.CardGap"/> apart, [heightAtFive] high): the music grids, the search hits, the scenes, the apps. Rows
    /// [rowGap] apart under each other from [top] (the first row's shapes), only whole rows above the content's bottom
    /// (the rest scrolls in). Ansehen's overview grids have views and sizes of their own (OverviewPage). The cell
    /// arithmetic is <see cref="CoverSize"/>'s (Navi.Core, checked on the Mac).
    /// </summary>
    sealed class CoverGrid<C> where C : FocusItem
    {
        /// <summary>The design's five a row.</summary>
        public const int Columns = 5;
        public readonly RecyclingGrid<C> Grid;

        public CoverGrid(FixedLayer layer, Theme th, float top, float heightAtFive, float rowGap, Func<C> make, Action<C, int> bind)
        {
            float contentW = th.CanvasW * th.Scale - 2 * th.Margin;
            Grid = new RecyclingGrid<C>(Columns, CoverSize.CellWidth(contentW, th.CardGap, Columns), heightAtFive, th.CardGap,
                heightAtFive + rowGap, make, bind);
            int pad = Basics.RimPad(th);
            layer.Put(Grid, th.Margin - pad, top - pad, contentW + 2 * pad, Basics.RowsHeight(th, top, heightAtFive, heightAtFive + rowGap));
        }

        /// <summary>A cell's shape (a picture is decoded at this size).</summary>
        public float CellW => Grid.CellW;
        public float CellH => Grid.CellH;
    }
}
