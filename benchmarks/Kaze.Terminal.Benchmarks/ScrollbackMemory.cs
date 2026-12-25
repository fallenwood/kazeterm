namespace Kaze.Terminal.Benchmarks;

using System.Runtime.CompilerServices;
using Kaze.Terminal.VT;

internal static class ScrollbackMemory
{
    internal static void Run()
    {
        Console.WriteLine("Managed retained bytes: GC.GetTotalMemory(true), median of 5 samples; includes the 24 active rows.");
        Console.WriteLine("Workload\tLimit\tRing bytes\tPage bytes\tPage/Ring");
        foreach (var workload in Enum.GetValues<ScrollbackWorkload>())
        foreach (var limit in new[] { 1_000, 10_000 })
        {
            var payload = ScrollbackData.Payload(workload, limit + ScrollbackData.Rows);
            var ring = new List<long>();
            var page = new List<long>();
            for (var iteration = 0; iteration < 5; iteration++)
            {
                if (iteration % 2 == 0)
                {
                    ring.Add(Measure(TerminalScrollbackMode.RingBuffer, limit, payload));
                    page.Add(Measure(TerminalScrollbackMode.PageBuffer, limit, payload));
                }
                else
                {
                    page.Add(Measure(TerminalScrollbackMode.PageBuffer, limit, payload));
                    ring.Add(Measure(TerminalScrollbackMode.RingBuffer, limit, payload));
                }
            }

            ring.Sort();
            page.Sort();
            Console.WriteLine($"{workload}\t{limit}\t{ring[2]}\t{page[2]}\t{(double)page[2] / ring[2]:F2}");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long Measure(TerminalScrollbackMode mode, int limit, byte[] payload)
    {
        var buffer = new TerminalBuffer(ScrollbackData.Columns, ScrollbackData.Rows, limit, mode);
        var before = GC.GetTotalMemory(true);
        buffer.Write(payload);
        if (buffer.ScrollbackCount != limit) throw new InvalidOperationException("Benchmark history was not filled.");
        var after = GC.GetTotalMemory(true);
        GC.KeepAlive(buffer);
        return after - before;
    }
}
