using System.Threading.Tasks;

/// <summary>
/// Checks of Navi.Core without the TV: `dotnet run` (offline: parsing of sample JSON, config and secrets, registry
/// choice, local routing, setup inputs) and `dotnet run -- live` (adds read-only checks in the LAN: Jellyfin's public
/// info, Samsung IP Control's TLS and JSON-RPC without a token). Uses fake tokens only against unreachable addresses;
/// never signs in anywhere and never changes a device. One `static class *Checks` per area (tests/Check.cs runs them).
/// </summary>
static class Program
{
    static Task<int> Main(string[] args) => Check.RunAll(args, "corecheck");
}
