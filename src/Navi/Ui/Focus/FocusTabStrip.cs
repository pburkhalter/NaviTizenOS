using System;
using System.Collections.Generic;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using FocusDir = Navi.Core.Navigation.FocusDirection;

namespace Navi.Focus
{
    /// <summary>
    /// A row of <see cref="TextTab"/>s wider than the page (Fokus's genre row on Filme and Serien; owner 2026-12-05, Android
    /// 5745d5d's TabStrip: Anfragen's tabs for every genre). Its whole extent, arrows included, stays inside the content
    /// box from [left] (the margin, where „Ansehen ›“ and the grid start) to [right] (where the clock, the tools and the A–Z
    /// bar end; owner 2026-12-05: „soll bündig sein“): at its start the first tab's text stands on the margin like
    /// Anfragen's tabs; scrolled, „‹“ stands at the left edge and „›“ at the right edge while more lies that way, the tabs
    /// clipped just inside them with soft edges; at its end the last tab ends flush with the right edge. It scrolls with the
    /// focus so the focused tab is whole and clear of the soft edges. Its tabs are a pool made with the page
    /// (<see cref="Pool"/>): <see cref="Bind"/> gives them their labels (more tabs only for a longer list), so a key never
    /// makes a view. OK on a tab chooses it (<see cref="OnChoose"/>); the chosen one keeps its line while the focus is
    /// below. Up and Down leave through <see cref="OnUp"/> / <see cref="OnDown"/>; the ends hold the focus.
    ///
    /// Tizen: the track moves inside a clipping window with one animation field (180 ms, like the lists); the window's
    /// edges follow what is cut (an inner layer keeps the tabs where they are when it changes); at 1080p: the box 96 … 1824,
    /// the first tab's box from 80 (its text at 96; the clip starts there while no ‹ shows, so a focused „Alle“ is whole),
    /// a shown arrow's clip 32 px inside its edge (128 / 1792), a 40 px fade inside the clip, the focused tab revealed
    /// within 168 … 1752, the end scroll the last tab's box ending on 1824 (Android 560a65b). Android fades the tabs
    /// under an edge in an offscreen layer; DALi has none here, and a baked shade of one colour would show as a band over
    /// Fokus's colour field (the focused title's colours behind every page), so a tab under an edge fades as a whole: its
    /// opacity follows how far it reaches into the edge's 40 px, animated with the scroll.
    /// </summary>
    sealed class TabStrip : FixedLayer, IFocusMover
    {
        /// <summary>Tabs made with the page: a library's genres fit (Jellyfin's TMDB genres: 19 for films).</summary>
        public const int Pool = 24;
        public const float TabH = 56f;
        /// <summary>The tab's text inset (TextTab: 16 px each side): the first tab's box starts this far left of the margin.</summary>
        const float Inset = 16f;
        /// <summary>The room an arrow takes at its edge (the clip starts after it) and the fade inside the clip (Android 560a65b).</summary>
        const float Gap = 12f, Fade = 40f, ArrowRoom = 32f, ArrowPx = 32f;
        const int ScrollMs = 180;
        /// <summary>A tab at the clip line (or cut by it) keeps this much of its opacity.</summary>
        const float Faint = 0.25f;

        readonly Theme th;
        readonly View window;
        readonly FixedLayer shift, track;
        readonly List<TextTab> tabs = new List<TextTab>();
        readonly List<float> lefts = new List<float>(), widths = new List<float>();
        readonly BaselineText back, more;
        /// <summary>Screen px: the content box, where the first tab's box starts, the clip lines while cut.</summary>
        readonly float right, origin, cutLeft, cutRight, fade, gap, tabH;
        int count, target;
        float end;
        Animation anim;

        /// <summary>The chosen tab's index (-1: none).</summary>
        public int Chosen { get; private set; } = -1;
        public Action<int> OnChoose = _ => { };
        public Func<bool> OnUp = () => false, OnDown = () => false;

        public TabStrip(Theme th, float left, float right)
        {
            this.th = th;
            this.right = right;
            origin = left - th.Px(Inset);
            float arrow = th.Px(ArrowRoom);
            cutLeft = left + arrow;
            cutRight = right - arrow;
            fade = th.Px(Fade);
            gap = th.Px(Gap);
            tabH = th.Px(TabH);
            window = Put(new View { ClippingMode = ClippingModeType.ClipToBoundingBox }, origin, 0, right - origin, tabH);
            shift = new FixedLayer();
            shift.Size2D = new Size2D((int)(right - origin), (int)tabH);
            window.Add(shift);
            track = new FixedLayer();
            track.Size2D = new Size2D((int)(right - origin), (int)tabH);
            shift.Add(track);
            // ‹ with its glyph starting on the margin, › with its glyph ending on the right edge.
            float mid = tabH / 2 + th.Px(ArrowPx) * 0.36f;
            back = Text(th.Px(ArrowPx), th.Muted, 500, left, mid, arrow, text: "‹");
            more = Text(th.Px(ArrowPx), th.Muted, 500, right, mid, arrow, text: "›", align: HorizontalAlignment.End);
            back.Hide();
            more.Hide();
            for (int i = 0; i < Pool; i++) Make();
        }

        TextTab Make()
        {
            var tab = new TextTab(th);
            int i = tabs.Count;
            tab.Hide();
            tab.Ok = () => { Choose(i); OnChoose(i); };
            tab.Keys = k => k == "Up" ? OnUp() : k == "Down" && OnDown();
            tab.FocusChanged += (item, on) => { if (on) Reveal(i, animate: true); };
            track.Item(tab, 0, 0, th.Px(100f), tabH);
            tabs.Add(tab);
            lefts.Add(0);
            widths.Add(th.Px(100f));
            return tab;
        }

        /// <summary>The tabs shown.</summary>
        public int Count => count;

        /// <summary>The row's labels; [choose] the chosen one. A label that did not change keeps its text as it is.</summary>
        public void Bind(IReadOnlyList<string> labels, int choose)
        {
            while (tabs.Count < labels.Count) Make();
            float x = 0;
            for (int i = 0; i < tabs.Count; i++)
            {
                var tab = tabs[i];
                if (i < labels.Count)
                {
                    tab.Label = labels[i];
                    float w = tab.WantedWidth();
                    lefts[i] = x;
                    widths[i] = w;
                    track.Move(tab, x, 0);
                    if (Math.Abs(tab.ShapeW - w) > 0.5f) track.Resize(tab, w);
                    tab.Show();
                    x += w + gap;
                }
                else
                {
                    if (tab.Focused && tabs[0] != tab) Basics.FocusShown(tabs[0]);
                    tab.Hide();
                }
            }
            count = labels.Count;
            end = Math.Max(0, x - gap);
            track.Size2D = new Size2D((int)Math.Max(right - origin, end), (int)tabH);
            Choose(choose);
            Reveal(Math.Max(0, Chosen), animate: false, force: true);
        }

        /// <summary>Marks [i] as chosen (no <see cref="OnChoose"/>): the page's own choice, e.g. its filters reset.</summary>
        public void Choose(int i)
        {
            Chosen = i >= 0 && i < count ? i : -1;
            for (int j = 0; j < tabs.Count; j++) tabs[j].Chosen = j == Chosen;
        }

        /// <summary>The chosen tab, else the first: where Up from the content and Down from the header land; null: none shown.</summary>
        public FocusItem Current() => count > 0 ? tabs[Chosen >= 0 ? Chosen : 0] : null;

        /// <summary>The focus is on one of its tabs.</summary>
        public bool HasFocus => tabs.Exists(t => t.Focused);

        /// <summary>The scroll at the row's end: the last tab ends flush with the right edge.</summary>
        int MaxScroll => (int)Math.Ceiling(Math.Max(0, origin + end - right));

        /// <summary>A scroll this close to an end would leave the tab [i] there cut under the edge.</summary>
        float EndRoom(int i) => (i >= 0 && i < count ? widths[i] : 0f) + gap + th.Px(ArrowRoom) + fade;

        /// <summary>
        /// Scrolls so the tab [i] is whole and clear of the soft edges (inside the arrows); near an end the row goes all the
        /// way, so no sliver of the first or last tab is left under the edge.
        /// </summary>
        void Reveal(int i, bool animate, bool force = false)
        {
            if (i < 0 || i >= count) { Slide(0, false, force); return; }
            // The tab on screen at scroll s: origin + lefts[i] − s; it must lie within the cut lines and their fades.
            float l = origin + lefts[i], r = l + widths[i];
            int to = target;
            if (l - fade - to < cutLeft) to = (int)Math.Floor(l - fade - cutLeft);
            else if (r + fade - to > cutRight) to = (int)Math.Ceiling(r + fade - cutRight);
            int max = MaxScroll;
            if (to < EndRoom(0)) to = 0;
            else if (max - to < EndRoom(count - 1)) to = max;
            Slide(Math.Max(0, Math.Min(max, to)), animate, force);
        }

        /// <summary>The clip's left and right edges (screen px) with the row scrolled to [x].</summary>
        (float l, float r) ClipAt(int x, int max) => (x > 0 ? cutLeft : origin, x < max ? cutRight : right);

        void Slide(int x, bool animate, bool force)
        {
            bool playing = anim != null && anim.State == Animation.States.Playing;
            if (!force && x == target && (playing || (int)track.PositionX == -x)) return;
            target = x;
            if (anim != null) { anim.Stop(); anim.Clear(); }
            int max = MaxScroll;
            back.Show(x > 0);
            more.Show(x < max);
            // The window's edges follow what is cut; the inner layer keeps the tabs where they are on screen.
            var (cl, cr) = ClipAt(x, max);
            window.Position2D = new Position2D((int)cl, 0);
            window.Size2D = new Size2D((int)Math.Max(1, cr - (int)cl), (int)tabH);
            shift.PositionX = (int)origin - (int)cl;
            if (!animate || !Ui.VisibleChain(this) || (int)track.PositionX == -x && !OpacityChanges(x, max))
            {
                track.PositionX = -x;
                for (int i = 0; i < count; i++) tabs[i].Opacity = OpacityAt(i, x, max);
                return;
            }
            if (anim == null) anim = new Animation(ScrollMs);
            anim.AnimateTo(track, "PositionX", (float)-x, Basics.EaseOut);
            for (int i = 0; i < count; i++)
            {
                float o = OpacityAt(i, x, max);
                if (Math.Abs(tabs[i].Opacity - o) > 0.01f) anim.AnimateTo(tabs[i], "Opacity", o, Basics.EaseOut);
            }
            anim.Play();
        }

        bool OpacityChanges(int x, int max)
        {
            for (int i = 0; i < count; i++) if (Math.Abs(tabs[i].Opacity - OpacityAt(i, x, max)) > 0.01f) return true;
            return false;
        }

        /// <summary>
        /// The tab [i]'s opacity with the row scrolled to [x]: whole while it is clear of the edges; reaching into a soft edge
        /// (one only while tabs pass under it: not at the row's own start or end) it fades towards <see cref="Faint"/> at the
        /// clip line.
        /// </summary>
        float OpacityAt(int i, int x, int max)
        {
            var (cl, cr) = ClipAt(x, max);
            float l = origin + lefts[i] - x, r = l + widths[i], a = 1f;
            if (x > 0 && l < cl + fade) a = Math.Min(a, Faint + (1 - Faint) * Clamp((l - cl) / fade));
            if (x < max && r > cr - fade) a = Math.Min(a, Faint + (1 - Faint) * Clamp((cr - r) / fade));
            return a;
        }

        static float Clamp(float v) => v < 0 ? 0 : v > 1 ? 1 : v;

        /// <summary>Left and Right step along the tabs (the ends hold the focus); Up and Down are the tabs' own keys.</summary>
        public IFocusItem Move(IFocusItem focused, FocusDir dir)
        {
            int i = focused is TextTab t ? tabs.IndexOf(t) : -1;
            if (i < 0 || i >= count) return null;
            if (dir == FocusDir.Left) return i > 0 ? tabs[i - 1] : focused;
            if (dir == FocusDir.Right) return i + 1 < count ? tabs[i + 1] : focused;
            return null;
        }

        public bool Owns(IFocusItem item) => item is TextTab t && tabs.Contains(t);
    }
}
