using System;
using System.Net.Security;
using System.Threading.Tasks;
using Navi.Core;
using Navi.Core.Net;
using Navi.Core.Plugins.HomeAssistant;
using static Check;

/// <summary>
/// Home Assistant over https (both apps): the system's validation first, trust on first use only for a certificate the
/// system does not trust. The validating case is the callback itself (no CA here); the self-signed case runs against a
/// local TLS Home Assistant that refuses the token, so the socket's handshake is what is checked.
/// </summary>
static class HaTlsChecks
{
    static async Task RunAsync()
    {
        var a = NetFakes.Certificate();
        var b = NetFakes.OtherCertificate();
        string fa = Tls.Sha256Hex(a), fb = Tls.Sha256Hex(b);

        // The rule itself.
        string seen = null;
        var tofu = Tls.SystemOrPinned(null, fp => seen = fp);
        True(tofu(null, a, null, SslPolicyErrors.None), "ha tls: a certificate the system trusts is taken");
        Eq(null, seen, "ha tls: a trusted certificate is never pinned");
        bool trusted = false;
        True(Tls.SystemOrPinned(fb, null, () => trusted = true)(null, a, null, SslPolicyErrors.None), "ha tls: a trusted certificate is not compared with an old pin (renewal)");
        True(trusted, "ha tls: … and says so (the plugin clears the old pin, Android d620795)");
        trusted = false;
        Tls.SystemOrPinned(fb, null, () => trusted = true)(null, a, null, SslPolicyErrors.RemoteCertificateChainErrors);
        True(!trusted, "ha tls: an untrusted one does not count as trusted");
        True(tofu(null, a, null, SslPolicyErrors.RemoteCertificateChainErrors), "ha tls: an untrusted one is taken on first use");
        Eq(fa, seen, "ha tls: … and reported for the pin");
        True(Tls.SystemOrPinned(fa)(null, a, null, SslPolicyErrors.RemoteCertificateChainErrors), "ha tls: the pinned self-signed certificate");
        True(!Tls.SystemOrPinned(fa)(null, b, null, SslPolicyErrors.RemoteCertificateChainErrors), "ha tls: another self-signed certificate is refused");
        True(!Tls.SystemOrPinned(fa)(null, b, null, SslPolicyErrors.RemoteCertificateNameMismatch), "ha tls: a wrong name is not trusted either");
        True(!Tls.SystemOrPinned(null)(null, null, null, SslPolicyErrors.RemoteCertificateNotAvailable), "ha tls: no certificate, no connection");

        // A self-signed Home Assistant: its socket pins it on first use, then refuses a replaced one.
        using (var ha = new NetFakes.Server(_ => (401, "{}"), RefusingHa, tls: true, cert: a))
        using (var replaced = new NetFakes.Server(_ => (401, "{}"), RefusingHa, tls: true, cert: b))
        {
            var host = new AccountFakes.Host();
            host.Settings("homeassistant")["url"] = "https://127.0.0.1:" + ha.Port;
            host.Secrets["homeassistant.token"] = "token-test";
            var p = new HomeAssistantPlugin();
            p.Init(host);
            await Throws(() => p.Rooms(), "", "ha tls: the refusing Home Assistant answers");
            Eq(fa, host.Settings("homeassistant").StrOrNull("wsCertSha256"), "ha tls: the self-signed certificate is pinned on first use");

            host.Settings("homeassistant")["url"] = "https://127.0.0.1:" + replaced.Port;
            var q = new HomeAssistantPlugin();
            q.Init(host);
            try { await q.Rooms(); Fail("ha tls: a replaced self-signed certificate was accepted"); }
            catch (AuthExpired) { Fail("ha tls: a replaced self-signed certificate reached the login"); }
            catch (Exception) { Pass(); }
            Eq(fa, host.Settings("homeassistant").StrOrNull("wsCertSha256"), "ha tls: the pin stays");
        }
    }

    static void RefusingHa(System.IO.Stream s)
    {
        NetFakes.Frame(s, "{\"type\":\"auth_required\"}");
        NetFakes.SkipFrame(s);
        NetFakes.Frame(s, "{\"type\":\"auth_invalid\",\"message\":\"Invalid access token\"}");
    }
}
