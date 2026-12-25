namespace Kaze.Terminal.Benchmarks;

using System.Text;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using Kaze.Terminal.VT;

public enum ScrollbackWorkload
{
    Blank,
    Plain,
    Styled
}

internal static class ScrollbackData
{
    internal const int Columns = 80;
    internal const int Rows = 24;
    internal const int Limit = 10_000;
    internal const int AppendRows = 256;
    internal const int Reads = 4_096;

    internal static byte[] Payload(ScrollbackWorkload workload, int rows)
    {
        var line = workload switch
        {
            ScrollbackWorkload.Blank => "\r\n",
            ScrollbackWorkload.Plain => "terminal output: 0123456789 abcdefghijklmnopqrstuvwxyz\r\n",
            ScrollbackWorkload.Styled => "\u001b[38;2;120;170;240m\u001b]8;;https://example.test/scrollback\u001b\\terminal output: 0123456789 abcdefghijklmnopqrstuvwxyz\u001b]8;;\u001b\\\u001b[0m\r\n",
            _ => throw new ArgumentOutOfRangeException(nameof(workload), workload, null)
        };
        var builder = new StringBuilder(line.Length * rows);
        for (var index = 0; index < rows; index++) builder.Append(line);
        return Encoding.UTF8.GetBytes(builder.ToString());
    }

    internal static TerminalBuffer Fill(TerminalScrollbackMode mode, ScrollbackWorkload workload, int limit, byte[] payload)
    {
        var buffer = new TerminalBuffer(Columns, Rows, limit, mode);
        buffer.Write(payload);
        if (buffer.ScrollbackCount != limit) throw new InvalidOperationException("Benchmark history was not filled.");
        return buffer;
    }

    internal static int Read(TerminalBuffer buffer, (int Row, int Column)[] positions)
    {
        var result = 0;
        foreach (var (row, column) in positions)
        {
            var cell = buffer.GetCellAt(column, row);
            result += cell.Width + (cell.Text?.Length ?? 0);
            if (cell.Style.Foreground is { } foreground) result += foreground.R;
            if (cell.Hyperlink is { } hyperlink) result += hyperlink.Length;
        }
        return result;
    }
}

[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class TerminalScrollbackBenchmarks
{
    private byte[] append = [];
    private byte[] fill = [];
    private (int Row, int Column)[] positions = [];
    private TerminalBuffer? ring;
    private TerminalBuffer? page;

    [Params(ScrollbackWorkload.Blank, ScrollbackWorkload.Plain, ScrollbackWorkload.Styled)]
    public ScrollbackWorkload Workload { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        this.ring = this.page = null;
        this.append = ScrollbackData.Payload(this.Workload, ScrollbackData.AppendRows);
        this.fill = ScrollbackData.Payload(this.Workload, ScrollbackData.Limit + ScrollbackData.Rows);
        this.positions = new (int Row, int Column)[ScrollbackData.Reads];
        var random = new Random(42);
        for (var index = 0; index < this.positions.Length; index++)
            this.positions[index] = (-1 - random.Next(ScrollbackData.Limit), random.Next(ScrollbackData.Columns));
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = ScrollbackData.AppendRows)]
    [BenchmarkCategory("Append")]
    public int RingAppend() => this.Append(this.Ring());

    [Benchmark(OperationsPerInvoke = ScrollbackData.AppendRows)]
    [BenchmarkCategory("Append")]
    public int PageAppend() => this.Append(this.Page());

    [Benchmark(Baseline = true, OperationsPerInvoke = ScrollbackData.Reads)]
    [BenchmarkCategory("Read")]
    public int RingRead() => ScrollbackData.Read(this.Ring(), this.positions);

    [Benchmark(OperationsPerInvoke = ScrollbackData.Reads)]
    [BenchmarkCategory("Read")]
    public int PageRead() => ScrollbackData.Read(this.Page(), this.positions);

    [Benchmark(Baseline = true)]
    [BenchmarkCategory("Switch")]
    public int RingSwitch() => Switch(this.Ring(), TerminalScrollbackMode.PageBuffer);

    [Benchmark]
    [BenchmarkCategory("Switch")]
    public int PageSwitch() => Switch(this.Page(), TerminalScrollbackMode.RingBuffer);

    private TerminalBuffer Ring() => this.ring ??= ScrollbackData.Fill(TerminalScrollbackMode.RingBuffer, this.Workload, ScrollbackData.Limit, this.fill);

    private TerminalBuffer Page() => this.page ??= ScrollbackData.Fill(TerminalScrollbackMode.PageBuffer, this.Workload, ScrollbackData.Limit, this.fill);

    private int Append(TerminalBuffer buffer)
    {
        buffer.Write(this.append);
        return buffer.ScrollbackCount;
    }

    private static int Switch(TerminalBuffer buffer, TerminalScrollbackMode target)
    {
        var original = buffer.ScrollbackMode;
        buffer.SetScrollbackMode(target);
        buffer.SetScrollbackMode(original);
        return buffer.ScrollbackCount;
    }
}
