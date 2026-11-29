using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Navi.Core.Content
{
    /// <summary>
    /// A title's trailers on the web (E4; <see cref="MediaDetails.TrailerUrls"/>, https only): the YouTube video a TV's
    /// YouTube app can open. Android hands the URL to whatever opens it; Tizen gives the YouTube app the video's id.
    /// </summary>
    public static class WebTrailers
    {
        static readonly Regex VideoId = new Regex("^[A-Za-z0-9_-]{11}$", RegexOptions.CultureInvariant);

        /// <summary>
        /// The video id of a YouTube address (youtube.com/watch?v=, youtu.be/, /embed/, /shorts/, youtube-nocookie.com, the
        /// m. and www. hosts), null for anything else.
        /// </summary>
        public static string YouTubeId(string url)
        {
            if (!Uri.TryCreate(url ?? "", UriKind.Absolute, out var u) || u.Scheme != "https" && u.Scheme != "http") return null;
            var host = u.Host.ToLowerInvariant();
            if (host.StartsWith("www.", StringComparison.Ordinal) || host.StartsWith("m.", StringComparison.Ordinal)) host = host.Substring(host.IndexOf('.') + 1);
            var path = u.AbsolutePath.Trim('/');
            string id = null;
            if (host == "youtu.be") id = path;
            else if (host == "youtube.com" || host == "youtube-nocookie.com")
            {
                if (path == "watch")
                {
                    foreach (var kv in u.Query.TrimStart('?').Split('&'))
                        if (kv.StartsWith("v=", StringComparison.Ordinal)) { id = Uri.UnescapeDataString(kv.Substring(2)); break; }
                }
                else if (path.StartsWith("embed/", StringComparison.Ordinal) || path.StartsWith("shorts/", StringComparison.Ordinal) || path.StartsWith("v/", StringComparison.Ordinal))
                    id = path.Substring(path.IndexOf('/') + 1);
            }
            return id != null && VideoId.IsMatch(id) ? id : null;
        }

        /// <summary>The first of [urls] that is a YouTube video, as its id; null when none is.</summary>
        public static string FirstYouTube(IEnumerable<string> urls)
        {
            if (urls == null) return null;
            foreach (var url in urls) if (YouTubeId(url) is string id) return id;
            return null;
        }
    }
}
