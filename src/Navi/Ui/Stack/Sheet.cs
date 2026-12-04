using System;
using System.Collections.Generic;
using Navi.Kit;
using FocusDir = Navi.Core.Navigation.FocusDirection;

namespace Navi.Stack
{
    /// <summary>
    /// A sheet over a stack's view (owner 2026-11-29, draft d1; Android's stack/Sheet.kt): the page dimmed except the item it
    /// belongs to, the sheet beside it; the focus stays inside, Back closes it (<see cref="StackScreen.OnBack"/>) and the
    /// focus goes back to the item. Its look is the design's (<see cref="DesignKit.NewSheet"/>; Klar's light
    /// OptionsSheet). Tizen: one per <see cref="StackScreen"/>, built ahead (<see cref="Grow"/>) and bound when it opens,
    /// where Android makes one per opening.
    /// </summary>
    abstract class Sheet : FixedLayer, IFocusMover
    {
        /// <summary>It shows.</summary>
        public abstract bool IsOpen { get; }

        /// <summary>Built ahead (<see cref="StackScreen.BuildAhead"/>): one more part a step; false when all are there.</summary>
        public abstract bool Grow();

        /// <summary>The options of [lit] (d1): [heading] and [line] over [actions] and [links]; [back] puts the focus back when it closes.</summary>
        public abstract void Open(FocusItem lit, string heading, string line, IReadOnlyList<SheetEntry> actions, IReadOnlyList<SheetEntry> links,
            Action<IFocusItem> back);

        /// <summary>A small confirmation beside [lit] (B3): [question], [line], „Abbrechen“ · [confirm]; [onConfirm] after it closed.</summary>
        public abstract void Confirm(FocusItem lit, string question, string line, string confirm, Action onConfirm, Action<IFocusItem> back);

        /// <summary>A long text over the page ([lit]'s „Mehr lesen“): [heading], [text] and „Zurück“.</summary>
        public abstract void ShowText(FocusItem lit, string heading, string text, Action<IFocusItem> back);

        /// <summary>Entry [e] reads [label] now (an entry corrected when its answer came).</summary>
        public abstract void Relabel(SheetEntry e, string label);

        /// <summary>Closes it; [focus]: back to the item it was opened on.</summary>
        public abstract void Close(bool focus);

        public abstract IFocusItem Move(IFocusItem focused, FocusDir dir);

        public abstract bool Owns(IFocusItem item);
    }

    /// <summary>One entry of a sheet (d1): its line icon (null = none), label, a hint at the right („ab 39:10“), a link's ›.</summary>
    sealed class SheetEntry
    {
        public readonly string Icon, Hint;
        public string Label;
        public readonly bool Link;
        public readonly System.Action Run;

        public SheetEntry(string icon, string label, System.Action run, string hint = null, bool link = false)
        {
            Icon = icon; Label = label; Run = run; Hint = hint; Link = link;
        }
    }
}
