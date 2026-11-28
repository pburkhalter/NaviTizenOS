using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Navi.Core.Net;

namespace Navi.Core.Plugins.Spotify
{
    /// <summary>One HTTP exchange; [RetryAfterS] is the <c>Retry-After</c> header in seconds (sent with 429), null when absent.</summary>
    public sealed class Reply
    {
        public int Code { get; }
        public byte[] Body { get; }
        public long? RetryAfterS { get; }

        public Reply(int code, byte[] body, long? retryAfterS = null) { Code = code; Body = body ?? new byte[0]; RetryAfterS = retryAfterS; }

        public bool Ok => Code >= 200 && Code <= 299;

        /// <summary>The body as a JSON object; null when it is something else.</summary>
        public Dictionary<string, object> Json() => Navi.Core.Json.Parse(Encoding.UTF8.GetString(Body)) as Dictionary<string, object>;
    }

    /// <summary>The plugin's HTTP (accounts and Web API), a seam for the checks (Android's Transport.kt).</summary>
    public interface ITransport
    {
        Task<Reply> Request(string method, string url, IDictionary<string, string> headers, byte[] body, string contentType);
    }

    /// <summary>A refused Web API call with its HTTP status (429 also when Navi holds back on its own while a wait lasts).</summary>
    public sealed class SpotifyException : IOException
    {
        public int Code { get; }
        public SpotifyException(int code, string message) : base(message) { Code = code; }
    }

    /// <summary>Core's <see cref="Http"/>; a 429's <c>Retry-After</c> comes from its response headers.</summary>
    public sealed class UrlTransport : ITransport
    {
        public static readonly UrlTransport Instance = new UrlTransport(null);

        readonly Func<string, string> route;

        /// <param name="route">Where a URL goes instead (the checks: Spotify's addresses on a local server); null = where it says.</param>
        internal UrlTransport(Func<string, string> route) { this.route = route; }

        public async Task<Reply> Request(string method, string url, IDictionary<string, string> headers, byte[] body, string contentType)
        {
            var r = await Http.Request(method, route == null ? url : route(url), headers, body, contentType).ConfigureAwait(false);
            var wait = r.Header("Retry-After")?.Trim();
            return new Reply(r.Code, r.Body,
                long.TryParse(wait, NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? (long?)s : null);
        }
    }
}
