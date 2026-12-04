using System;
using System.Collections.Generic;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Kit
{
    /// <summary>
    /// Fills a <see cref="ScrollList"/> in steps (Tizen only; CLAUDE.md → rows from data are built in calm frames, S3's
    /// label budget): Android sets a short list's rows at once, which on the Q60R would make or bind every row of a long
    /// one (Dienste &amp; Zugänge, an apps list, twelve search hits) in one frame. Here the entries that fill the list's first
    /// screen (and one below it, for the next Down) are made at once, the rest one per 40 ms tick of its own timer (not
    /// Ui.Later, which waits for the fairy's calm), appended in order with the scroll kept. An entry is made when it is
    /// reached: its function takes a row from the page's pool (or makes one), binds it and gives its slot. A new
    /// <see cref="Set"/> drops what was still to come.
    /// </summary>
    sealed class ListSteps
    {
        const uint TickMs = 40;
        readonly ScrollList list;
        readonly List<(View view, int slot)> made = new List<(View, int)>();
        IReadOnlyList<Func<(View view, int slot)>> entries = new Func<(View, int)>[0];
        int next;
        Timer timer;

        public ListSteps(ScrollList list) { this.list = list; }

        /// <summary>Every entry is made (no tick pending).</summary>
        public bool Complete => next >= entries.Count;

        /// <summary>
        /// The list's entries in order: those on its first screen at once (at least [atLeast]: a row the focus returns to),
        /// the rest on the ticker; [keepScroll] keeps the list's scroll position (a rebuild in place).
        /// </summary>
        public void Set(IReadOnlyList<Func<(View view, int slot)>> list, bool keepScroll = false, int atLeast = 0)
        {
            timer?.Stop();
            entries = list ?? new Func<(View, int)>[0];
            made.Clear();
            next = 0;
            int height = 0, room = (int)this.list.SizeHeight;
            // The first screen and one entry below it.
            while (next < entries.Count && (next < atLeast || height <= room))
            {
                var e = entries[next++]();
                made.Add(e);
                height += e.slot;
            }
            this.list.Set(made, keepScroll);
            if (Complete) return;
            if (timer == null)
            {
                timer = new Timer(TickMs);
                // An entry that fails is counted as made already: the list goes on with the next (keepOnError).
                timer.Tick += Ui.Tick("list step", Tick, keepOnError: true);
            }
            timer.Start();
        }

        bool Tick()
        {
            // The page went for good (a view retired): nothing more is made.
            if (Complete || !list.HasBody()) return false;
            made.Add(entries[next++]());
            list.Set(made, keepScroll: true);
            return !Complete;
        }
    }
}
