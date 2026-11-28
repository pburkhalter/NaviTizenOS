using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Navi.Core.Net
{
    /// <summary>The pieces of an OAuth login with PKCE (RFC 7636) that the account plugins share (Android's core/net/OAuth.kt).</summary>
    public static class OAuth
    {
        public const string Form = "application/x-www-form-urlencoded";

        static readonly RandomNumberGenerator rnd = RandomNumberGenerator.Create();

        /// <summary>URL-safe base64 without padding or line breaks (RFC 4648 §5).</summary>
        public static string B64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        /// <summary>[n] random bytes as <see cref="B64Url"/>: a PKCE verifier (32+ bytes) or a <c>state</c>.</summary>
        public static string Random(int n)
        {
            var b = new byte[n];
            lock (rnd) rnd.GetBytes(b);
            return B64Url(b);
        }

        /// <summary>The S256 challenge of [verifier].</summary>
        public static string Challenge(string verifier)
        {
            using (var sha = SHA256.Create()) return B64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
        }

        /// <summary>A query or form value, percent-encoded.</summary>
        public static string Enc(string v) => Uri.EscapeDataString(v ?? "");

        /// <summary>An <c>application/x-www-form-urlencoded</c> body (<see cref="Form"/>).</summary>
        public static byte[] FormBody(params (string k, string v)[] kv) => Encoding.UTF8.GetBytes(string.Join("&", kv.Select(p => Enc(p.k) + "=" + Enc(p.v))));
    }
}
