namespace Navi.Stack
{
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
