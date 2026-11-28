using System;
using System.Collections.Generic;

namespace Navi
{
    /// <summary>
    /// A mouse (or a touch screen) on a remote-control UI (Android's host/Pointer.kt, docs/navigation.md → Keyboard and
    /// mouse): the pointer drives the same focus as the D-pad, so every page and the fairy keep working
    /// unchanged. Pointing at an item focuses it, a click (or a tap) is OK on the item under the pointer, the right button
    /// is Back, the wheel moves the focus up and down (and sideways with a horizontal wheel). Hit tests use each item's
    /// focus rectangle (<see cref="Screen.RectOf"/>: the controls draw their glow in a larger room, which overlaps their
    /// neighbours).
    ///
    /// The app hands it its pointer events (<see cref="Hover"/>, <see cref="Press"/>, <see cref="Release"/>,
    /// <see cref="Wheel"/>; screen px); the keys go through the app's own key path, Back is the remote's Back. Nothing
    /// runs without a pointer. UI thread.
    /// </summary>
    sealed class Pointer
    {
        readonly Action<List<IFocusItem>> items;
        readonly Func<IFocusItem> focused;
        readonly Action<IFocusItem> focus;
        readonly Action<string> key;
        readonly Action back;
        readonly List<IFocusItem> scratch = new List<IFocusItem>();
        /// <summary>The item a press began on: OK only when it is released over the same one.</summary>
        IFocusItem pressed;
        bool backPress;

        /// <summary>
        /// [items]: every item the focus may go to now, in drawing order (later ones lie on top); [focus] puts the focus on
        /// one; [key] sends a D-pad key ("Return", "Up" …) through the app; [back] is the remote's Back.
        /// </summary>
        public Pointer(Action<List<IFocusItem>> items, Func<IFocusItem> focused, Action<IFocusItem> focus, Action<string> key, Action back)
        {
            this.items = items;
            this.focused = focused;
            this.focus = focus;
            this.key = key;
            this.back = back;
        }

        /// <summary>The mouse moved: the item under it takes the focus (no change while it stays on the same item).</summary>
        public void Hover(float x, float y)
        {
            var v = ItemAt(x, y);
            if (v != null && v != focused()) focus(v);
        }

        /// <summary>A button went down (or a finger): [secondary] = the right mouse button, which is Back on its release.</summary>
        public void Press(float x, float y, bool secondary)
        {
            backPress = secondary;
            pressed = secondary ? null : ItemAt(x, y);
        }

        /// <summary>The button came up: OK on the item it went down on, when it is still under the pointer.</summary>
        public void Release(float x, float y)
        {
            if (backPress) { backPress = false; back(); return; }
            var v = pressed;
            pressed = null;
            if (v == null || ItemAt(x, y) != v) return;
            if (v != focused()) focus(v);
            key("Return");
        }

        /// <summary>The press was taken away (another window, the pointer left): nothing happens.</summary>
        public void Cancel()
        {
            pressed = null;
            backPress = false;
        }

        /// <summary>The wheel: one notch is one D-pad step ([direction] 0 vertical, 1 horizontal; [z] &gt; 0 down or right).</summary>
        public bool Wheel(int direction, int z)
        {
            if (z == 0) return false;
            key(direction == 0 ? (z < 0 ? "Up" : "Down") : (z < 0 ? "Left" : "Right"));
            return true;
        }

        /// <summary>The topmost item whose focus rectangle holds x, y (screen px), or null.</summary>
        IFocusItem ItemAt(float x, float y)
        {
            scratch.Clear();
            items(scratch);
            int px = (int)x, py = (int)y;
            for (int i = scratch.Count - 1; i >= 0; i--)
            {
                var item = scratch[i];
                if (item.View.Opacity <= 0f) continue;
                var r = Screen.RectOf(item);
                if (px >= r.Left && px < r.Right && py >= r.Top && py < r.Bottom) return item;
            }
            return null;
        }
    }
}
