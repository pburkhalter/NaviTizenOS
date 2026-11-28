using System.Threading.Tasks;

/// <summary>
/// Checks of the Samsung TV's API on the Mac (offline, 127.0.0.1 only):
///   dotnet run                      all checks (config/secrets between two processes, QR codes decoded by macOS, the
///                                   HTTPS server with pairing, auth, limits, REST, MCP and the phone setup page)
///   dotnet run serve [port]         a server with a fake TV for a browser (prints the setup URL with its PIN)
/// The TV side (UI commands, apps) is a fake host that records what the API asked for. One `static class *Checks` per
/// area (tests/Check.cs runs them).
/// </summary>
static class Program
{
    static Task<int> Main(string[] args) => Check.RunAll(args, "apicheck");
}
