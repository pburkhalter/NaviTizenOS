using System;
using System.Linq;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Navi.Core.Net
{
    /// <summary>
    /// TLS to LAN devices with a self-signed certificate (Samsung TV; an https Home Assistant the system does not
    /// trust, <see cref="SystemOrPinned"/>): pinned by SHA-256, trust on first use (the port of Android's core/net/Tls.kt; .NET takes a validation callback instead of a
    /// trust manager).
    /// </summary>
    public static class Tls
    {
        /// <summary>Lowercase hex SHA-256 of [bytes]; of a certificate's DER encoding it is the pin (the format of every pin in the config).</summary>
        public static string Sha256Hex(byte[] bytes)
        {
            using (var sha = SHA256.Create())
            {
                var h = sha.ComputeHash(bytes);
                var sb = new StringBuilder(64);
                foreach (var b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        public static string Sha256Hex(X509Certificate cert) => Sha256Hex(cert.GetRawCertData());

        /// <summary>"AB:CD:…" or "abcd…" → "abcd…"; "" when it is not a SHA-256 (a test seam: the API checks pin their server with it).</summary>
        public static string NormalizePin(string pin)
        {
            var p = (pin ?? "").Replace(":", "").Trim().ToLowerInvariant();
            return p.Length == 64 && p.All(Uri.IsHexDigit) ? p : "";
        }

        /// <summary>
        /// Android's PinningTrustManager as a validation callback: accepts only the server certificate whose SHA-256 is
        /// [pin] (hex, any case); any certificate while [pin] is null or empty (pairing). [onCertificate] gets the
        /// fingerprint of every certificate seen, so the caller can pin it.
        /// </summary>
        public static RemoteCertificateValidationCallback Pinning(string pin, Action<string> onCertificate = null) => (sender, cert, chain, errors) =>
        {
            if (cert == null) return false;
            var fp = Sha256Hex(cert);
            onCertificate?.Invoke(fp);
            return string.IsNullOrEmpty(pin) || string.Equals(pin, fp, StringComparison.OrdinalIgnoreCase);
        };

        /// <summary>
        /// Home Assistant's rule (both apps): a certificate the system trusts (chain and host name, no [errors]) is taken
        /// as it is — never pinned or compared, so a renewed public certificate (Let's Encrypt, Nabu Casa) keeps working;
        /// only one the system does not trust (self-signed on the LAN) is pinned on first use: any while [pin] is empty
        /// ([onUntrusted] gets its fingerprint to store), then only that one. [onTrusted] runs when the system trusted it
        /// (Android d620795: a certificate that validates clears an old pin).
        /// </summary>
        public static RemoteCertificateValidationCallback SystemOrPinned(string pin, Action<string> onUntrusted = null, Action onTrusted = null) =>
            (sender, cert, chain, errors) =>
        {
            if (cert == null) return false;
            if (errors == SslPolicyErrors.None) { onTrusted?.Invoke(); return true; }
            var fp = Sha256Hex(cert);
            if (string.IsNullOrEmpty(pin)) { onUntrusted?.Invoke(fp); return true; }
            return string.Equals(pin, fp, StringComparison.OrdinalIgnoreCase);
        };
    }
}
