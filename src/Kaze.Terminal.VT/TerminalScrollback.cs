namespace Kaze.Terminal.VT;

public enum TerminalScrollbackMode
{
    RingBuffer,
    PageBuffer
}

internal static class TerminalScrollbackModes
{
    public static string Name(TerminalScrollbackMode mode) => mode == TerminalScrollbackMode.PageBuffer ? "page" : "ring";

    public static int NormalizeLimit(int limit) => Math.Min(limit, 100_000);

    public static bool TryParse(string? name, out TerminalScrollbackMode mode)
    {
        switch (name?.ToLowerInvariant())
        {
            case "ring" or "ring-buffer" or "ringbuffer": mode = TerminalScrollbackMode.RingBuffer; return true;
            case "page" or "page-buffer" or "pagebuffer": mode = TerminalScrollbackMode.PageBuffer; return true;
            default: mode = TerminalScrollbackMode.RingBuffer; return false;
        }
    }
}

internal interface ITerminalScrollback
{
    int Count { get; }
    int Limit { get; }
    CompactCell GetCompactCell(int index, int column, out int hyperlinkId, out CompactExtendedStyle extendedStyle);
    int GetContentEnd(int index, int maxColumns);
    long GetRowId(int index);
    CompactLine? GetLine(int index);
    TerminalLineWrap GetWrap(int index);
    CompactLine? Add(CompactLine? line, TerminalLineWrap wrap = TerminalLineWrap.None);
    void SetLimit(int limit);
    void Resize(int columns);
    void Clear();
}

[Flags]
internal enum TerminalLineWrap : byte
{
    None = 0, Wrapped = 1, Padding = 2
}

internal sealed class TerminalRingScrollback(int limit) : ITerminalScrollback
{
    private CompactLine?[] lines = [];
    private TerminalLineWrap[] wraps = [];
    private int head;
    private int count;
    private int limit = TerminalScrollbackModes.NormalizeLimit(limit);

    public int Count => this.count;
    public int Limit => this.limit;

    public CompactCell GetCompactCell(int index, int column, out int hyperlinkId, out CompactExtendedStyle extendedStyle)
    {
        var line = this.lines[this.Slot(index)];
        if (line is null) { hyperlinkId = 0; extendedStyle = default; return CompactCell.Blank; }
        hyperlinkId = line.GetHyperlink(column);
        extendedStyle = line.GetExtendedStyle(column);
        return TerminalBuffer.NormalizeCell(line.Cells, column);
    }

    public int GetContentEnd(int index, int maxColumns)
    {
        var line = this.lines[this.Slot(index)];
        return line is null ? 0 : TerminalBuffer.ContentEnd(line.Cells, maxColumns);
    }

    public long GetRowId(int index) => this.lines[this.Slot(index)]?.Id ?? 0;

    public CompactLine? GetLine(int index) => this.lines[this.Slot(index)];

    public TerminalLineWrap GetWrap(int index) => this.wraps[this.Slot(index)];

    public CompactLine? Add(CompactLine? line, TerminalLineWrap wrap = TerminalLineWrap.None)
    {
        if (this.limit <= 0) return line;
        if (this.count == this.limit)
        {
            var previous = this.lines[this.head];
            this.lines[this.head] = line;
            this.wraps[this.head] = wrap;
            this.head = (this.head + 1) % this.lines.Length;
            return previous;
        }

        if (this.count == this.lines.Length)
        {
            var resized = new CompactLine?[Math.Min(this.limit, Math.Max(4, this.lines.Length * 2))];
            this.CopyTo(resized);
            var resizedWraps = new TerminalLineWrap[resized.Length];
            if (this.count > 0) for (var index = 0; index < this.count; index++) resizedWraps[index] = this.wraps[this.Slot(index)];
            this.lines = resized;
            this.wraps = resizedWraps;
            this.head = 0;
        }

        this.lines[this.Slot(this.count)] = line;
        this.wraps[this.Slot(this.count)] = wrap;
        this.count++;
        return null;
    }

    public void SetLimit(int limit)
    {
        this.limit = TerminalScrollbackModes.NormalizeLimit(limit);
        var capacity = Math.Max(0, this.limit);
        while (this.count > capacity)
        {
            this.lines[this.head] = null;
            this.wraps[this.head] = TerminalLineWrap.None;
            this.head = (this.head + 1) % this.lines.Length;
            this.count--;
        }

        if (this.lines.Length > capacity)
        {
            if (this.count == 0)
            {
                this.lines = [];
                this.wraps = [];
            }
            else
            {
                var resized = new CompactLine?[capacity];
                this.CopyTo(resized);
                var resizedWraps = new TerminalLineWrap[capacity];
                for (var index = 0; index < this.count; index++) resizedWraps[index] = this.wraps[this.Slot(index)];
                this.lines = resized;
                this.wraps = resizedWraps;
            }

            this.head = 0;
        }
    }

    public void Resize(int columns)
    {
        for (var index = 0; index < this.count; index++)
        {
            var slot = this.Slot(index);
            if (this.lines[slot] is { } line) this.lines[slot] = TerminalBuffer.ResizeLine(line, columns);
            this.wraps[slot] &= ~TerminalLineWrap.Padding;
        }
    }

    public void Clear()
    {
        Array.Clear(this.lines);
        Array.Clear(this.wraps);
        this.head = this.count = 0;
    }

    private int Slot(int index) => (this.head + index) % this.lines.Length;

    private void CopyTo(CompactLine?[] target)
    {
        for (var index = 0; index < this.count; index++) target[index] = this.lines[this.Slot(index)];
    }
}
