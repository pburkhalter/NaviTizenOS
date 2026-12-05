using System;
using Navi.Core.Theming;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Kit
{
    /// <summary>
    /// The right end of a header line in the pages' geometry (Android's HeaderTool constants, FocusHeader.kt's init and
    /// place, SpotlightStart.kt): the time over the date ending at [right], the thin divider, then profile, settings, search
    /// and a page's extra tool (Fokus's views tool, shown only while the page has looks) 50 apart, the bell first of them;
    /// the same room on both sides of the divider (Android 8de8f19, 20098e2). One copy for Fokus's header and the
    /// full-screen Start (both put it into their own layer; neither names the other). Its views are made once; the date's
    /// width changes once a day and the tools follow it (<see cref="Moved"/> tells the owner, whose path ends before them).
    /// </summary>
    sealed class ToolRow
    {
        public const float ToolR = 24f, ToolPitch = 50f, ToolY = 72f, DividerGap = 22f, DividerTop = 58f, DividerH = 28f,
            DividerW = 2f, ClockTop = 40f, ClockH = 64f;

        readonly Theme th;
        readonly FixedLayer layer;
        readonly float right;
        public readonly DateClock Clock;
        readonly View divider;
        public readonly HeaderTool Search, Settings, Profile;
        /// <summary>The bell (owner 2026-12-04): the first of the tools, left of the extra tool while it shows.</summary>
        public readonly BellTool Bell;
        /// <summary>A page's own tool left of search (Fokus's views tool), or null.</summary>
        readonly FocusItem extra;
        float first;

        /// <summary>The left edge of the first tool (the bell): where a path's room ends.</summary>
        public float Left { get; private set; }

        /// <summary>The tools moved (the date's width, the extra tool shown or hidden).</summary>
        public Action Moved;

        /// <summary>Puts the clock, the divider and the tools into [layer], the clock ending at [right] (px).</summary>
        public ToolRow(Theme th, FixedLayer layer, float right, FocusItem extra = null)
        {
            this.th = th;
            this.layer = layer;
            this.right = right;
            float r = th.Px(ToolR), y = th.Px(ToolY) - r;
            Clock = layer.Put(new DateClock(th), 0f, th.Px(ClockTop), th.Px(10f), th.Px(ClockH));
            divider = layer.Put(new View { BackgroundColor = Colors.C((th.Muted & 0xFFFFFF) | 0x80000000u) }, 0f, th.Px(DividerTop), th.Px(DividerW), th.Px(DividerH));
            Profile = layer.Item(new HeaderTool(th, HeaderTool.Profile, T("profile")), 0f, y, 2 * r, 2 * r);
            Settings = layer.Item(new HeaderTool(th, HeaderTool.Settings, T("settings.title")), 0f, y, 2 * r, 2 * r);
            Search = layer.Item(new HeaderTool(th, HeaderTool.Search, T("topbar.search")), 0f, y, 2 * r, 2 * r);
            if (extra != null)
            {
                this.extra = layer.Item(extra, 0f, y, 2 * r, 2 * r);
                extra.Hide();
            }
            Bell = layer.Item(new BellTool(th), 0f, y, 2 * r, 2 * r);
            Clock.WidthChanged = Place;
            Clock.Update();
        }

        /// <summary>Adds the tools in their order on screen to [into]: the bell first, the extra tool only while it shows.</summary>
        public void Focusables(System.Collections.Generic.List<IFocusItem> into)
        {
            into.Add(Bell);
            if (extra != null && extra.Visibility) into.Add(extra);
            into.Add(Search);
            into.Add(Settings);
            into.Add(Profile);
        }

        /// <summary>Shows or hides the extra tool; the bell moves beside the last tool shown.</summary>
        public void ShowExtra(bool on)
        {
            if (extra == null || extra.Visibility == on) return;
            if (on) extra.Show(); else extra.Hide();
            PlaceBell();
        }

        /// <summary>The minute: the time, and the date when the day changed.</summary>
        public void Tick() => Clock.Update();

        /// <summary>The profile tool: the active profile's initial while there are several (I1), else the person glyph.</summary>
        public void ProfileInitial() => Profile.Initial = ProfileNames.ActiveInitial();

        /// <summary>The divider and the tools for a clock text [w] wide (Android's place).</summary>
        void Place(float w)
        {
            float gap = th.Px(DividerGap), r = th.Px(ToolR), cy = th.Px(ToolY), pitch = th.Px(ToolPitch);
            Basics.Frame(Clock, right - w, th.Px(ClockTop), w, th.Px(ClockH));
            Clock.Laid(w);
            float divX = right - w - gap;
            divider.Position2D = new Position2D((int)divX, (int)th.Px(DividerTop));
            first = divX - gap - r;
            layer.Move(Profile, first - r, cy - r);
            layer.Move(Settings, first - pitch - r, cy - r);
            layer.Move(Search, first - 2 * pitch - r, cy - r);
            if (extra != null) layer.Move(extra, first - 3 * pitch - r, cy - r);
            PlaceBell();
        }

        void PlaceBell()
        {
            float r = th.Px(ToolR), tools = extra != null && extra.Visibility ? 4 : 3;
            Left = first - tools * th.Px(ToolPitch) - r;
            layer.Move(Bell, Left, th.Px(ToolY) - r);
            Moved?.Invoke();
        }
    }
}
