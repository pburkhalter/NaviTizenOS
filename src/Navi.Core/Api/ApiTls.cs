using System;
using System.IO;
using System.Security.Cryptography.X509Certificates;

namespace Navi.Core.Api
{
    /// <summary>
    /// The API's TLS certificate: created once on the device (EC P-256, self-signed, 20 years; the factory lives in the
    /// host because netstandard2.0 has no CertificateRequest: src/NaviService/SelfSigned.cs) and kept in the package's
    /// data folder (api_tls.pfx with the key, readable only by Navi; api_tls.cer, the public part the UI app shows as
    /// its SHA-256 fingerprint). Clients pin that fingerprint (they get it with the pairing answer and from
    /// /api/v1/health), the same trust-on-first-use scheme as the Android app.
    /// </summary>
    public static class ApiTls
    {
        public const string PfxFile = "api_tls.pfx", CertFile = "api_tls.cer";
        // The file is private to the package; the password only satisfies the PKCS#12 format.
        const string Pass = "navi-api";

        public static X509Certificate2 LoadOrCreate(string dataDir, Func<X509Certificate2> create, Action<string> log)
        {
            var pfx = Path.Combine(dataDir, PfxFile);
            var cer = Path.Combine(dataDir, CertFile);
            if (File.Exists(pfx))
            {
                // A failed import is tried once more (a transient one must not change the key every client pinned); a
                // file that stays unreadable is put aside, never overwritten (the repo's rule for files that do not parse).
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        var c = new X509Certificate2(File.ReadAllBytes(pfx), Pass, X509KeyStorageFlags.Exportable);
                        if (c.HasPrivateKey && c.NotAfter > DateTime.Now.AddDays(30))
                        {
                            if (!File.Exists(cer) || !Same(File.ReadAllBytes(cer), c.RawData)) FileSync.WriteBytes(cer, c.RawData);
                            return c;
                        }
                        FileSync.KeepAside(pfx, "unusable (no key or expiring)", log);
                        break;
                    }
                    catch (Exception e)
                    {
                        if (attempt == 0) { System.Threading.Thread.Sleep(200); continue; }
                        FileSync.KeepAside(pfx, "unreadable (" + e.GetType().Name + ")", log);
                        break;
                    }
                }
                FileSync.KeepAside(cer, "belongs to the certificate put aside", log);
                log?.Invoke("tls: creating a new certificate");
            }
            using (var fresh = create())
            {
                var bytes = fresh.Export(X509ContentType.Pfx, Pass);
                FileSync.WriteBytes(pfx, bytes);
                FileSync.WriteBytes(cer, fresh.RawData);
                log?.Invoke("tls: certificate created, SHA-256 " + ApiStore.Colons(Net.Tls.Sha256Hex(fresh.RawData)));
                // Re-imported from PKCS#12: an ephemeral key from CertificateRequest is not usable for a server on every platform.
                return new X509Certificate2(bytes, Pass, X509KeyStorageFlags.Exportable);
            }
        }

        static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }
}
