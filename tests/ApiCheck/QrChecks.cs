using System;
using System.Diagnostics;
using System.IO;
using Navi.Core.Api;
using static Check;

/// <summary>QR codes from Navi.Core's encoder, decoded by macOS Core Image (qrdecode.swift).</summary>
static class QrChecks
{
    static void Run()
    {
        var dir = Path.Combine(Check.Dir, "qr");
        Directory.CreateDirectory(dir);
        var decoder = Path.Combine(dir, "qrdecode");
        var swiftc = Process.Start(new ProcessStartInfo("swiftc", $"-O \"{Path.Combine(Repo, "tests/ApiCheck/qrdecode.swift")}\" -o \"{decoder}\"")
            { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true });
        swiftc.WaitForExit(180_000);
        if (swiftc.ExitCode != 0) { Console.WriteLine("QR: swiftc failed, decoding skipped: " + swiftc.StandardError.ReadToEnd()); return; }
        var samples = new[]
        {
            "A",
            "https://192.168.1.31:8770/setup?pin=123456",
            "https://navi-bedroom.example.com/setup?pin=987654#spotify",
            "Navi – Fee „Hallo“ äöü",
            new string('x', 100),
        };
        int i = 0;
        foreach (var text in samples)
        {
            var q = QrCode.Encode(text);
            var f = Path.Combine(dir, "q" + i++ + ".png");
            File.WriteAllBytes(f, q.Png(8));
            var p = Process.Start(new ProcessStartInfo(decoder, $"\"{f}\"") { UseShellExecute = false, RedirectStandardOutput = true });
            var outp = p.StandardOutput.ReadToEnd().TrimEnd('\n');
            p.WaitForExit();
            Eq(text, outp, $"QR v{(q.Size - 17) / 4} decodes ({text.Length} chars)");
            // P26: the setup panel's card (Android's QrView geometry, fractional modules in 264 px).
            File.WriteAllBytes(f, q.Card(264));
            p = Process.Start(new ProcessStartInfo(decoder, $"\"{f}\"") { UseShellExecute = false, RedirectStandardOutput = true });
            outp = p.StandardOutput.ReadToEnd().TrimEnd('\n');
            p.WaitForExit();
            Eq(text, outp, $"QR card v{(q.Size - 17) / 4} at 264 px decodes");
        }
        try { QrCode.Encode(new string('x', 107)); Fail("QR: too long accepted"); }
        catch (ArgumentException) { Pass(); }
    }
}
