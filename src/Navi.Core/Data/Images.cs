namespace Navi.Core.Data
{
    /// <summary>
    /// The picture addresses that are not URLs (Android's Images.ASSET, ART and ART_TILE, data/Images.kt), in Core so the
    /// data that names pictures (the demo stand-ins, the design's tokens) and the UI's ImageCache, which resolves them, share
    /// one spelling.
    /// </summary>
    public static class Images
    {
        /// <summary>Prefix of a picture shipped in res/, e.g. `asset:sources/ps5_card.jpg`.</summary>
        public const string Asset = "asset:";

        /// <summary>
        /// Prefix of a picture the design names (`art:lake`, `art:tile/3`: the demo data names its pictures so, it knows no
        /// design); the design says which res file that is.
        /// </summary>
        public const string Art = "art:";

        /// <summary>After <see cref="Art"/>: the i-th picture of the design's card cycle (`art:tile/3`).</summary>
        public const string ArtTile = "tile/";
    }
}
