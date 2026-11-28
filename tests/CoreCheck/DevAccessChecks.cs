using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using Navi.Core.Api;
using Navi.Core.Net;
using static Check;

/// <summary>
/// The developer server's door (security review 2026-11-28, blocker B1): only a build with a developer token has one,
/// and every request carries the token, from the TV or its developer host, without an Origin, to an IP Host.
/// </summary>
static class DevAccessChecks
{
    static void Run()
    {
        const string token = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        var hash = Tls.Sha256Hex(Encoding.UTF8.GetBytes(token));
        var V = DevAccess.Verdict.Allowed;
        Eq(V, DevAccess.Check(hash, true, "127.0.0.1:8765", null, token), "the token from the TV itself");
        Eq(V, DevAccess.Check(hash.ToUpperInvariant(), true, "192.168.1.20:8765", null, " " + token + " "), "the token from the developer host (case, spaces)");
        Eq(V, DevAccess.Check(hash, true, "[::1]:8765", null, token), "an IPv6 Host");
        Eq(DevAccess.Verdict.Unauthorized, DevAccess.Check(hash, true, "127.0.0.1:8765", null, null), "loopback without the token");
        Eq(DevAccess.Verdict.Unauthorized, DevAccess.Check(hash, true, "127.0.0.1:8765", null, ""), "an empty token");
        Eq(DevAccess.Verdict.Unauthorized, DevAccess.Check(hash, true, "127.0.0.1:8765", null, token.Substring(1) + "0"), "a wrong token");
        Eq(DevAccess.Verdict.Unauthorized, DevAccess.Check(hash, true, "127.0.0.1:8765", null, hash), "the hash itself is no token");
        Eq(DevAccess.Verdict.Forbidden, DevAccess.Check(null, true, "127.0.0.1:8765", null, token), "a build without a token: nobody");
        Eq(DevAccess.Verdict.Forbidden, DevAccess.Check("", true, "127.0.0.1:8765", null, token), "an empty hash: nobody");
        Eq(DevAccess.Verdict.Forbidden, DevAccess.Check(hash, false, "127.0.0.1:8765", null, token), "another LAN address, even with the token");
        Eq(DevAccess.Verdict.Forbidden, DevAccess.Check(hash, true, "127.0.0.1:8765", "http://evil.example", token), "a web page (Origin)");
        Eq(DevAccess.Verdict.Forbidden, DevAccess.Check(hash, true, "127.0.0.1:8765", "null", token), "a sandboxed page (Origin null)");
        Eq(DevAccess.Verdict.Forbidden, DevAccess.Check(hash, true, "evil.example:8765", null, token), "a DNS name as Host (rebinding)");
        Eq(DevAccess.Verdict.Forbidden, DevAccess.Check(hash, true, "", null, token), "no Host");
        True(DevAccess.IpHost("localhost:8765") && DevAccess.IpHost("10.0.0.2") && !DevAccess.IpHost("[::1") && !DevAccess.IpHost("a.b:1"), "Host forms");

        Eq(null, DevAccess.HashOf(typeof(DevAccessChecks).Assembly), "an assembly without the metadata has no developer server");
        Eq(hash, DevAccess.HashOf(With(hash.ToUpperInvariant())), "the metadata's hash, lower case");
        Eq(null, DevAccess.HashOf(With("not-a-hash")), "metadata that is no SHA-256 is none");
    }

    /// <summary>An assembly that carries [value] as the build's token hash (what MSBuild's AssemblyAttribute writes).</summary>
    static Assembly With(string value)
    {
        var ctor = typeof(AssemblyMetadataAttribute).GetConstructor(new[] { typeof(string), typeof(string) });
        var attr = new CustomAttributeBuilder(ctor, new object[] { DevAccess.MetadataKey, value });
        return AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("DevTokenProbe" + value.Length), AssemblyBuilderAccess.Run, new[] { attr });
    }
}
