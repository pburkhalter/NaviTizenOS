namespace Navi.Preview
{
    /// <summary>
    /// What the app gives DALi's event thread to do, counted for the preview's measurements (tools/measure.py → first
    /// openings; docs/measure.md): views and labels created, label texts set to another text (a re-layout of the label
    /// on the TV, spike S3's „text sets“) and pictures set on an image view. The stand-in's times are the Mac's, these
    /// counts are the work the TV would do. The TV has no counterpart: Navi reads them only in the preview build
    /// (<c>Diag</c>, <c>#if PREVIEW</c>). Not in a Tizen namespace, so SurfaceCheck leaves it out. UI thread.
    /// </summary>
    public static class Work
    {
        public static long Views, Labels, Texts, Pictures;
    }
}
