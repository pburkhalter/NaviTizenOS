using System;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace NaviService
{
    /// <summary>
    /// The API's self-signed certificate (CertificateRequest: .NET Core 2.0+, so on the TV's runtime but not in
    /// netstandard2.0, hence here). EC P-256 with SHA-256 like the Android app's keystore key, subject "CN=Navi TV",
    /// a server certificate valid for 20 years. RSA 2048 when the platform's crypto cannot make an EC key. Also
    /// compiled into tests/ApiCheck.
    /// </summary>
    static class SelfSigned
    {
        public static X509Certificate2 Create()
        {
            try { return Make(ec: true); }
            catch (Exception) { return Make(ec: false); }
        }

        static X509Certificate2 Make(bool ec)
        {
            var now = DateTimeOffset.UtcNow;
            CertificateRequest req;
            if (ec)
            {
                var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                req = new CertificateRequest("CN=Navi TV", key, HashAlgorithmName.SHA256);
            }
            else
            {
                var key = RSA.Create(2048);
                req = new CertificateRequest("CN=Navi TV", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            }
            req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            req.CertificateExtensions.Add(new X509KeyUsageExtension(
                ec ? X509KeyUsageFlags.DigitalSignature : X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
            req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));
            return req.CreateSelfSigned(now.AddDays(-1), now.AddYears(20));
        }
    }
}
