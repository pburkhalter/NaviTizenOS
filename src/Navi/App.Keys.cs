using System;
using System.Collections.Generic;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Util;
using Navi.Kit;

namespace Navi
{
    // The app's keys (Android's MainActivity.dispatchKeyEvent and focus search): the window's focus, the remote's
    // keys with OK held long, and the pointer.
    partial class App
    {
        // ---- focus (Tizen: no focus manager) --------------------------------------------------------------------------

        /// <summary>
        /// Moves the window's focus to [item] (null: nothing selected): the old item looks idle, the new one focused, the
        /// fairy flies there, the page hears it (its own items only) and the tick sounds like Android's focus listener.
        /// </summary>
        void SetFocus(IFocusItem item)
        {
            var old = focused;
            if (old == item)
            {
                item?.SetFocused(true);
                return;
            }
            focused = item;
            if (old != null && Alive(old)) old.SetFocused(false);
            item?.SetFocused(true);
            focusVersion++;
            if (old != null && item != null) Sounds.Play("tick");
            var page = nav?.Current;
            if (page != null)
            {
                if (item != null && page.Contains(item)) page.OnFocus(item);
                else if (old != null && Alive(old) && page.Contains(old)) page.OnFocus(null);
            }
            WriteUiState();
        }

        /// <summary>Whether [item] still exists (a rebuilt row disposes its cards).</summary>
        static bool Alive(IFocusItem item) => item?.View != null && item.View.HasBody();

        /// <summary>Start with nothing selected: the fairy hovers at her home point until the first key.</summary>
        void Park()
        {
            if (nav != null && nav.Current == nav.Start) SetFocus(null);
        }

        /// <summary>The page's default focus (none: nothing selected).</summary>
        void FocusIn(Screen s)
        {
            var f = s.DefaultFocus();
            SetFocus(f != null && Ui.VisibleChain(f.View) ? f : null);
        }

        /// <summary>Where the fairy flies: the focused item's anchor, else the page's spot.</summary>
        (float x, float y, float s) Anchor()
        {
            if (focused != null && Alive(focused)) return focused.Anchor();
            return Current?.HomeAnchor() ?? Fairy.Home;
        }

        // ---- keys ------------------------------------------------------------------------------------------------------

        static bool IsOk(string k) => k == "Return" || k == "KP_Enter";

        static FocusDirection? Direction(string k)
        {
            switch (k)
            {
                case "Left": return FocusDirection.Left;
                case "Right": return FocusDirection.Right;
                case "Up": return FocusDirection.Up;
                case "Down": return FocusDirection.Down;
                default: return null;
            }
        }

        /// <summary>A key, timed: the UI thread's time for it goes to <see cref="Diag.Key"/> (/perf, the performance overlay).</summary>
        void HandleKey(string k)
        {
            if (!visible) return;
            Diag.KeyBegin(k);
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            KeyDown(k);
            WriteUiState(); // the focused item's label may change with the key (a toggled button, the guide's block)
            RunLog.Add("key " + k + " → " + Diag.Where());
            Diag.Key((float)((System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency));
            Navi.Core.Util.UiGuard.Done(t0, () => "key " + k + " (" + Diag.Where() + ")");
        }

        /// <summary>
        /// A key (DALi names; the remote, a keyboard, the pointer's synthetic ones, the developer server): Back and Escape
        /// are Back; with nothing selected the first D-pad/OK only selects the page's default item; else the focused item's
        /// own keys, the page's, then OK or a focus move.
        /// </summary>
        void KeyDown(string k)
        {
            if (!visible) return;
            Diag.Log("key " + k);
            Idle.Touch();
            if (Playback.PlayerScreen.Active) { Playback.PlayerScreen.Live.Key(k); return; }
            fairyLoop.Wake();
            Music.OnKey();
            // A held OK repeats its downs (the box remote, a keyboard's Enter): one hold until it goes up; another key ends it.
            if (holding != null)
            {
                if (IsOk(k)) return;
                EndHold();
            }
            // A keyboard's Escape is Back (docs/navigation.md → Keyboard and mouse), like the remote's.
            // The design-wide views first (the bell's open list closes, the focus back on the bell).
            if (k == "XF86Back" || k == "Escape") { if (kit?.Back() != true) GoBack(); return; }
            if (nav == null) return;
            if (focused != null && !Alive(focused)) focused = null;
            var dir = Direction(k);
            if (focused == null)
            {
                // Nothing selected yet: the first D-pad/OK key only selects (the fairy flies there).
                if (dir == null && !IsOk(k)) return;
                FocusIn(Current);
                return;
            }
            if (!IsOk(k) && focused is IKeyItem own && own.HandleKey(k)) return;
            if (Current.Contains(focused) && Current.OnKey(k)) return;
            if (IsOk(k) && focused is FocusItem f && f.LongOk != null) { BeginHold(f); return; }
            if (IsOk(k)) { Click(focused); return; }
            if (dir != null) Move(dir.Value);
        }

        /// <summary>
        /// How long OK is held for an item's long action (owner 2026-11-29, Ansehen phase 1: ≥ 500 ms; a short OK keeps its
        /// action).
        /// </summary>
        const int LongOkMs = 500;
        /// <summary>The item OK went down on while it waits for the key to go up (<see cref="BeginHold"/>); null: none.</summary>
        FocusItem holding;
        bool holdFired;
        IDisposable holdTimer;

        /// <summary>
        /// OK went down on an item with a <see cref="FocusItem.LongOk"/>: up within <see cref="LongOkMs"/> is its OK; held
        /// that long, its long action runs at once (still held; the key's up and repeated downs are then swallowed). DALi
        /// sends the box remote's and a keyboard's held key as repeated downs and one up, the Samsung remote as one down and
        /// one up: both are one hold here.
        /// </summary>
        void BeginHold(FocusItem item)
        {
            holding = item;
            holdFired = false;
            holdTimer?.Dispose();
            holdTimer = MainTimer.After(LongOkMs, () =>
            {
                holdTimer = null;
                if (holding != item || holdFired) return;
                holdFired = true;
                if (!item.HasBody() || focused != item || !visible) return;
                Diag.Log("long ok");
                // Timed like a key (/perf's key frames: the options' first opening is this frame).
                Diag.KeyBegin("long ok");
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                Sounds.Play("select");
                Ui.Safe("long ok", () => item.LongOk?.Invoke());
                Diag.Key((float)((System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency));
            });
        }

        /// <summary>The hold ends (OK up, another key, Navi behind another app); true when its long action already ran.</summary>
        bool EndHold()
        {
            bool fired = holdFired;
            holding = null;
            holdFired = false;
            holdTimer?.Dispose();
            holdTimer = null;
            return fired;
        }

        /// <summary>
        /// A key let go: the focused item hears it first (the slider sends its final value then), else the page
        /// (Android: onKeyUp along the focused view's parents).
        /// </summary>
        void HandleKeyUp(string k)
        {
            if (!visible) return;
            if (Playback.PlayerScreen.Active) { Playback.PlayerScreen.Live.KeyUp(k); return; }
            if (holding != null && IsOk(k))
            {
                var held = holding;
                // Let go before the long action: the item's own OK (where the focus still is).
                if (!EndHold() && focused == held && Alive(held)) Click(held);
                return;
            }
            if (nav == null || focused == null || !Alive(focused)) return;
            if (focused is IKeyUpItem up && up.KeyUp(k)) return;
            if (Current.Contains(focused)) Current.OnKeyUp(k);
        }

        /// <summary>A whole key press, down and up (the pointer's synthetic keys, the developer server's /key, the API's keys).</summary>
        internal void Press(string k)
        {
            HandleKey(k);
            HandleKeyUp(k);
        }

        /// <summary>A key held for [ms] (the developer server's /key/&lt;name&gt;?hold=ms: a long OK in the preview).</summary>
        internal void Hold(string k, int ms)
        {
            HandleKey(k);
            MainTimer.After(ms, () => Ui.Safe("key up " + k, () => HandleKeyUp(k)));
        }

        /// <summary>OK on [item]: a card's own click (sound, press, action), else the select sound and its action.</summary>
        static void Click(IFocusItem item)
        {
            if (item is GlassCard g) { g.Click(); return; }
            Sounds.Play("select");
            item.Ok?.Invoke();
        }

        /// <summary>
        /// Moves the focus by Android's rules over the page's and the header tools' items (explicit neighbours first). A
        /// view that moves the focus among its own items by index (the recycling rows and grids, <see cref="IFocusMover"/>)
        /// is asked first; when it lets
        /// the focus go, the search never lands on one of its items (they may be off screen).
        /// </summary>
        void Move(FocusDirection dir)
        {
            var page = Current;
            IFocusMover mover = null;
            for (var v = focused.View.GetParent() as View; v != null && mover == null; v = v.GetParent() as View) mover = v as IFocusMover;
            if (mover != null)
            {
                var r = mover.Move(focused, dir);
                if (r != null) { if (r != focused) SetFocus(r); return; }
            }
            scratch.Clear();
            // A design-wide view that holds the focus (the bell's list) leaves the page's items out.
            if (!kit.Modal) page.Focusables(scratch);
            kit.Focusables(scratch);
            IFocusItem Next(IFocusItem from, FocusDirection d) => page.Contains(from) ? page.Next(from, d) : null;
            Func<IFocusItem, bool> owned = mover == null ? (Func<IFocusItem, bool>)null : mover.Owns;
            var next = kit.FocusTarget(focused, dir, FocusFinder.Find(focused, dir, scratch, Screen.RectOf, Next, owned));
            if (next != null && next != focused) SetFocus(next);
        }

        /// <summary>Where a page sits: the kit may widen it on both sides (<see cref="DesignKit.PageInset"/>: the subpages on the design's margin).</summary>
        void PlacePage(Screen s)
        {
            int inset = kit.PageInset(s);
            s.Place(inset, Ui.W - 2 * inset);
        }

        /// <summary>
        /// The destinations changed (settings, API: `ui.navHide`): a destination switched off while it shows gives way to
        /// what is left (its page, else Start). Only what `ui.navHide` takes away: a plugin that is not there yet (they
        /// load after the first pages) is not.
        /// </summary>
        void ApplyNav()
        {
            var cfg = PluginRegistry.Config;
            var here = Current != null ? Nav.Get(Current.Key) : null;
            if (here != null && !Nav.Available(here, cfg) && Nav.Available(here, new string[0])) nav.Navigate(here.Key);
        }

        // ---- the pointer (a mouse or a touch screen) --------------------------------------------------------------------

        /// <summary>
        /// One empty view over everything catches the pointer's signals (DALi delivers them only to views that connect
        /// them; it draws nothing) and hands them to <see cref="Pointer"/>.
        /// </summary>
        void AttachPointer()
        {
            pointer = new Pointer(PointerItems, () => focused, SetFocus, Press, () => Press("XF86Back"));
            pointerLayer = new Layer();
            win.AddLayer(pointerLayer);
            var catcher = Box();
            pointerLayer.Add(catcher);
            catcher.HoverEvent += (s, e) =>
            {
                Ui.Safe("hover", () => OnHover(e.Hover));
                return true;
            };
            void OnHover(Hover h)
            {
                if (h.GetPointCount() == 0) return;
                var state = h.GetState(0);
                if (state == PointStateType.Leave || state == PointStateType.Interrupted) return;
                using (var p = h.GetScreenPosition(0))
                {
                    float x = p.X, y = p.Y;
                    PointerInput(() => pointer.Hover(x, y));
                }
            }
            catcher.TouchEvent += (s, e) =>
            {
                Ui.Safe("touch", () => OnTouch(e.Touch));
                return true;
            };
            void OnTouch(Touch t)
            {
                if (t.GetPointCount() == 0) return;
                var state = t.GetState(0);
                bool secondary = t.GetMouseButton(0) == MouseButton.Secondary;
                using (var p = t.GetScreenPosition(0))
                {
                    float x = p.X, y = p.Y;
                    if (state == PointStateType.Down) PointerInput(() => pointer.Press(x, y, secondary));
                    else if (state == PointStateType.Up) PointerInput(() => pointer.Release(x, y));
                    else if (state == PointStateType.Interrupted) pointer.Cancel();
                }
            }
            catcher.WheelEvent += (s, e) =>
            {
                // Reading the event's native handles may throw too: all of it under Ui.Safe (a callback DALi calls).
                Ui.Safe("wheel", () =>
                {
                    var w = e.Wheel;
                    int dir = w.Direction, z = w.Z;
                    PointerInput(() => pointer.Wheel(dir, z));
                });
                return true;
            };
        }

        /// <summary>The pointer counts like a key (the fairy wakes, the idle time starts again); nothing over the player.</summary>
        void PointerInput(Action a)
        {
            if (!visible || nav == null || Playback.PlayerScreen.Active) return;
            Idle.Touch();
            fairyLoop.Wake();
            a();
        }

        /// <summary>What the pointer may focus, in drawing order: the page's items, the header's tools.</summary>
        void PointerItems(List<IFocusItem> into)
        {
            if (nav == null) return;
            if (!kit.Modal) Current.Focusables(into);
            kit.Focusables(into);
        }

        /// <summary>
        /// Developer (LocalServer POST /pointer; the preview has no pointer): {"action":"move"|"down"|"up"|"click"|"wheel",
        /// "x","y","button":"right","dir","z"} through the same path as DALi's signals. An error text, or null.
        /// </summary>
        string PointerCommand(Dictionary<string, object> o)
        {
            float x = (float)o.Num("x"), y = (float)o.Num("y");
            bool right = o.Str("button") == "right";
            switch (o.Str("action"))
            {
                case "move": PointerInput(() => pointer.Hover(x, y)); return null;
                case "down": PointerInput(() => pointer.Press(x, y, right)); return null;
                case "up": PointerInput(() => pointer.Release(x, y)); return null;
                case "click": PointerInput(() => { pointer.Press(x, y, right); pointer.Release(x, y); }); return null;
                case "wheel": PointerInput(() => pointer.Wheel(o.Int("dir"), o.Int("z"))); return null;
                default: return "action: move, down, up, click or wheel";
            }
        }
    }
}
