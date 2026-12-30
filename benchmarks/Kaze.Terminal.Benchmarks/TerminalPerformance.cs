namespace Kaze.Terminal.Benchmarks;

using System.Diagnostics;
using System.Text;
using Kaze.Terminal.VT;

internal static class TerminalPerformance
{
    internal static void Run()
    {
        const int iterations = 1000;
        var buffer = new TerminalBuffer(160, 50, 1000);
        buffer.Write(new string('x', 160 * 50));
        var snapshot = new TerminalBufferSnapshot();
        buffer.Capture(snapshot, 50);
        Measure("per-cell locks (baseline)", () =>
        {
            var checksum = 0;
            for (var row = 0; row < 50; row++)
            for (var column = 0; column < 160; column++) checksum += buffer.GetCell(column, row).Width;
            return checksum;
        }, iterations);
        Measure("snapshot (unchanged viewport)", () =>
        {
            buffer.Capture(snapshot, 50);
            var checksum = 0;
            for (var row = 0; row < 50; row++)
            for (var column = 0; column < 160; column++) checksum += snapshot.GetCell(column, row).Width;
            return checksum;
        }, iterations);
        Measure("snapshot (one dirty row)", () =>
        {
            buffer.Write("\u001b[1;1Hx");
            buffer.Capture(snapshot, 50);
            var checksum = 0;
            for (var row = 0; row < 50; row++)
            for (var column = 0; column < 160; column++) checksum += snapshot.GetCell(column, row).Width;
            return checksum;
        }, iterations);
        var ascii = Encoding.UTF8.GetBytes(new string('x', 4096));
        Measure("VT scanner SIMD", () => TerminalVtScanner.Find(ascii, TerminalVtMode.Ground), iterations);
        Measure("VT scanner scalar", () => TerminalVtScanner.Find(ascii, TerminalVtMode.Ground, true), iterations);
        var styled = Encoding.UTF8.GetBytes("\u001b[38;2;120;170;240m" + new string('x', 4000) + "\u001b[0m");
        var unicode = Encoding.UTF8.GetBytes(new string('界', 1024));
        foreach (var (name, payload) in new[] { ("ASCII", ascii), ("styled ASCII", styled), ("CJK", unicode) })
        {
            var parser = new TerminalBuffer(160, 50, 1000);
            parser.Write(payload);
            Measure($"parse {name}", () => { parser.Write(payload); return parser.CursorX; }, iterations);
            var baseline = new TerminalBuffer(160, 50, 1000);
            baseline.WriteScalar(payload);
            Measure($"parse {name} (scalar baseline)", () => { baseline.WriteScalar(payload); return baseline.CursorX; }, iterations);
        }
    }

    private static void Measure(string name, Func<int> action, int iterations)
    {
        for (var index = 0; index < 100; index++) action();
        var checksum = 0;
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var timer = Stopwatch.StartNew();
        for (var index = 0; index < iterations; index++) checksum += action();
        timer.Stop();
        var bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Console.WriteLine($"{name,-34} {timer.Elapsed.TotalMilliseconds / iterations,9:F4} ms  {bytes / (double)iterations,10:F0} B/op  checksum={checksum}");
    }
}
