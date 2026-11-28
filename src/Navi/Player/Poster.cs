using System;

namespace Navi.Playback
{
    /// <summary>
    /// The backdrop the player shows until the first frame (Android's player/Poster.kt): loaded at the size asked for (the
    /// player asks for half the screen) through <see cref="ImageCache"/> — the pages' crop and disk cache, so the details
    /// page's backdrop of a moment before is there — and shown by one view whose picture goes with the first frame (DALi
    /// keeps no texture of it then).
    /// </summary>
    static class Poster
    {
        /// <summary>[cb] gets [url] cropped to [w] × [h] px as a local file on the main thread (null on failure); cancel through the request.</summary>
        public static ImageCache.Request Load(string url, int w, int h, Action<string> cb) => ImageCache.Load(url, w, h, false, cb);
    }
}
