using System;
using System.Collections.Generic;
using Navi.Core;
using Navi.Core.Api;
using static Check;

/// <summary>Android's AccessTest, case by case: who may call, which config keys an API client may not change, addresses (ApiStore).</summary>
static class AccessChecks
{
    static readonly Dictionary<string, ISet<string>> Keys = new Dictionary<string, ISet<string>>
    {
        ["jellyfin"] = new HashSet<string> { "url" },
        ["homeassistant"] = new HashSet<string> { "url", "wsCertSha256" },
        ["samsungtv"] = new HashSet<string> { "host", "certSha256", "ipPort", "ipCertSha256" },
    };

    static string Prot(string patch) =>
        ApiStore.ProtectedKey(Check.O(patch), id => Keys.TryGetValue(id, out var k) ? k : new HashSet<string>());

    static void Run()
    {
        ApiIsProtected();
        AddressesAndPinsAreProtected();
        RemovingSectionsIsProtected();
        OtherKeysPass();
        Principals();
        OnlyAdminSetsSecrets();
        Addresses();
        Origins();
        SetupInputs();
        Cleartext();
    }

    /// <summary>Android's AccessTest on Access.sameOrigin / crossSite (review 2026-11-28): the same answers here.</summary>
    static void Origins()
    {
        True(Access.SameOrigin(null, "192.168.1.30:8770"), "origin: none (not a browser) passes");
        True(Access.SameOrigin("https://192.168.1.30:8770", "192.168.1.30:8770"), "origin: the page's own");
        True(Access.SameOrigin("https://Navi.example.org", "navi.example.org"), "origin: the authority any case (a reverse proxy's name)");
        True(!Access.SameOrigin("https://evil.example", "192.168.1.30:8770"), "origin: another site");
        True(!Access.SameOrigin("https://192.168.1.30:8771", "192.168.1.30:8770"), "origin: another port is another origin");
        True(!Access.SameOrigin("null", "192.168.1.30:8770"), "origin: null (a sandboxed page) is no origin of ours");
        True(!Access.SameOrigin("https://x", null), "origin: without a Host nothing matches");
        True(!Access.CrossSite("GET", "https://evil.example", null, "x"), "cross-site: only POST and PUT");
        True(Access.CrossSite("POST", "https://evil.example", "same-origin", "x"), "cross-site: an Origin decides before Sec-Fetch-Site");
        True(!Access.CrossSite("PUT", "https://x", null, "x"), "cross-site: the page's own upload");
        True(Access.CrossSite("POST", null, "same-site", "x"), "cross-site: another page of the same site");
        True(Access.CrossSite("POST", null, "cross-site", "x"), "cross-site: a foreign site");
        True(!Access.CrossSite("POST", null, "same-origin", "x"), "cross-site: Sec-Fetch-Site same-origin passes");
        True(!Access.CrossSite("POST", null, "none", "x"), "cross-site: a typed address (none) passes");
        True(!Access.CrossSite("POST", null, null, "x"), "cross-site: neither header (curl, an old browser) passes; the cookie is SameSite=Lax");
    }

    /// <summary>Android's Access.setupInputRefusal: unknown keys 400 for everyone, guarded ones 403 for a paired client.</summary>
    static void SetupInputs()
    {
        var offered = new HashSet<string> { "url", "token", "brand" };
        var guarded = new HashSet<string> { "url", "token" };
        var e = Access.SetupInputRefusal(true, "jellyfin", "x", offered, guarded);
        True(e != null && e.Status == 400 && e.Message == "unknown key 'x' for jellyfin", "setup input: an unknown key → 400 even for the admin");
        e = Access.SetupInputRefusal(false, "jellyfin", "url", offered, guarded);
        True(e != null && e.Status == 403 && e.Message == "'jellyfin.url' can only be set with the admin token or on the phone setup page", "setup input: a guarded key → 403 for a client");
        True(Access.SetupInputRefusal(true, "jellyfin", "url", offered, guarded) == null, "setup input: the admin sets a guarded key");
        True(Access.SetupInputRefusal(false, "jellyfin", "brand", offered, guarded) == null, "setup input: a client sets the rest");
    }

    /// <summary>Android's Access.cleartextOutside: an http address outside the LAN carries its token in the clear.</summary>
    static void Cleartext()
    {
        foreach (var a in new[] { "http://203.0.113.5:8123", "http://ha.example.org", "http://8.8.8.8", "http://[2001:db8::1]:8096" })
            True(Access.CleartextOutside(a), "cleartext outside: " + a);
        foreach (var a in new[] { "https://ha.example.org", "http://192.168.1.20:8123", "http://10.1.2.3", "http://172.20.0.4", "http://100.101.1.2",
            "http://169.254.1.1", "http://127.0.0.1:9", "http://homeassistant", "http://ha.local:8123", "http://nas.home.arpa", "http://media.tail.ts.net",
            "http://[fd00::5]:8123", "http://[::1]", "", "ha.example.org" })
            True(!Access.CleartextOutside(a), "LAN, tunnel or https: " + a);
    }

    static void ApiIsProtected()
    {
        Eq("api", Prot("{\"api\":{\"allow\":[\"10.0.0.9\"]}}"), "api.allow");
        Eq("api", Prot("{\"api\":null}"), "api removed");
        // The switches: a client never switches REST or MCP on (or off) through the API itself.
        Eq("api", Prot("{\"api\":{\"rest\":true}}"), "api.rest");
        Eq("api", Prot("{\"api\":{\"mcp\":true}}"), "api.mcp");
        Eq("api", Prot("{\"ui\":{\"startStyle\":\"design\"},\"api\":{\"rest\":false,\"mcp\":false}}"), "api with other keys");
    }

    static void AddressesAndPinsAreProtected()
    {
        Eq("plugins.jellyfin.url", Prot("{\"plugins\":{\"jellyfin\":{\"url\":\"http://evil:8096\"}}}"), "jellyfin url");
        Eq("plugins.samsungtv.ipCertSha256", Prot("{\"plugins\":{\"samsungtv\":{\"ipCertSha256\":\"00\"}}}"), "samsungtv pin");
        Eq("plugins.homeassistant.wsCertSha256", Prot("{\"plugins\":{\"homeassistant\":{\"wsCertSha256\":null}}}"), "homeassistant pin removed");
    }

    /// <summary>C1: removing a section (or replacing it with something that is no object) drops its addresses with it.</summary>
    static void RemovingSectionsIsProtected()
    {
        Eq("plugins", Prot("{\"plugins\":null}"), "plugins removed");
        Eq("plugins", Prot("{\"plugins\":\"x\"}"), "plugins replaced by text");
        Eq("plugins", Prot("{\"plugins\":[1]}"), "plugins replaced by a list");
        Eq("plugins.homeassistant", Prot("{\"plugins\":{\"homeassistant\":null}}"), "a section removed");
        Eq("plugins.jellyfin", Prot("{\"plugins\":{\"jellyfin\":\"x\"}}"), "a section replaced");
        Eq("plugins.unknown", Prot("{\"plugins\":{\"unknown\":null}}"), "an unknown section removed");
    }

    static void OtherKeysPass()
    {
        Eq(null, Prot("{\"ui\":{\"startStyle\":\"design\"},\"keys\":{\"enabled\":true}}"), "ui and keys pass");
        Eq(null, Prot("{\"plugins\":{\"jellyfin\":{\"userId\":\"u\",\"tokenInUrl\":false},\"swisscomtv\":{\"epg\":false}}}"), "other plugin keys pass");
        Eq(null, Prot("{\"plugins\":{\"newplugin\":{\"url\":\"http://x\"}}}"), "an unknown plugin's keys pass");
        Eq(null, Prot("{}"), "nothing passes");
    }

    static void Principals()
    {
        Func<string, bool> paired = t => t == "client-token";
        Principal Who(string bearer, string admin = "admin-token") => ApiStore.PrincipalOf(bearer, admin.Length > 0 ? ApiStore.Sha256Hex(admin) : "", paired);
        Eq(Principal.Admin, Who("admin-token"), "admin token");
        Eq(Principal.Client, Who("client-token"), "client token");
        Eq(Principal.None, Who("wrong"), "wrong token");
        Eq(Principal.None, Who(""), "no token");
        // No admin token set: an empty bearer must not match it.
        Eq(Principal.None, Who("", admin: ""), "no admin token, no bearer");
        // Tizen has no IP allow-list (Android's ALLOWED_IP) and no proxy rule: a token is the only way in, through a proxy too.
        Eq(Principal.None, Who(""), "no token from an address Android's api.allow would let in, or behind a proxy");
        Eq(Principal.Client, Who("client-token"), "a client token through a proxy");
        // The admin hash itself is no token.
        Eq(Principal.None, Who(ApiStore.Sha256Hex("admin-token")), "the stored hash is not a token");
    }

    /// <summary>C3: only the admin token writes secrets and manages clients over REST.</summary>
    static void OnlyAdminSetsSecrets()
    {
        True(ApiStore.MaySetSecret(Principal.Admin), "admin sets secrets");
        True(!ApiStore.MaySetSecret(Principal.Client), "a client does not set secrets");
        True(!ApiStore.MaySetSecret(Principal.None), "nobody sets secrets");
        True(ApiStore.MayManageClients(Principal.Admin), "admin manages clients");
        True(!ApiStore.MayManageClients(Principal.Client), "a client does not manage clients");
        True(!ApiStore.MayManageClients(Principal.None), "nobody manages clients");
    }

    static void Addresses()
    {
        Eq("http://192.168.1.20:8096", ApiStore.NormalizeAddress(" http://192.168.1.20:8096/ "), "address trailing slash");
        Eq("https://ha.example.org/base", ApiStore.NormalizeAddress("https://ha.example.org/base//"), "address with a path");
        Eq("http://my_box.local:8123", ApiStore.NormalizeAddress("http://my_box.local:8123"), "address with an underscore");
        Eq("192.168.1.30", ApiStore.NormalizeAddress("192.168.1.30"), "bare IP");
        Eq("tv.local:8002", ApiStore.NormalizeAddress("tv.local:8002"), "bare host with port");
        Eq(null, ApiStore.NormalizeAddress(""), "empty address");
        Eq(null, ApiStore.NormalizeAddress("ftp://x"), "ftp");
        Eq(null, ApiStore.NormalizeAddress("http://user:pw@evil"), "user info");
        Eq(null, ApiStore.NormalizeAddress("http://x/?a=1"), "query");
        Eq(null, ApiStore.NormalizeAddress("http://x/#a"), "fragment");
        Eq(null, ApiStore.NormalizeAddress("http:///path"), "no host");
        Eq(null, ApiStore.NormalizeAddress("tv local"), "space");
        Eq(null, ApiStore.NormalizeAddress("tv.local:99999"), "port out of range");
        Eq(null, ApiStore.NormalizeAddress("tv/path"), "bare host with a path");
    }
}
