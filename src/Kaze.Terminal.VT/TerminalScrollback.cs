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
    TerminalCell GetCell(int index, int column);
    TerminalCell[]? GetLine(int index);
    TerminalLineWrap GetWrap(int index);
    TerminalCell[]? Add(TerminalCell[]? line, TerminalLineWrap wrap = TerminalLineWrap.None);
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
    private TerminalCell[]?[] lines = [];
    private TerminalLineWrap[] wraps = [];
    private int head;
    private int count;
    private int limit = TerminalScrollbackModes.NormalizeLimit(limit);

    public int Count => this.count;
    public int Limit => this.limit;

    public TerminalCell GetCell(int index, int column) => this.lines[this.Slot(index)] is { } line
        ? TerminalBuffer.Cell(line, column) : new(string.Empty, default, 1);

    public TerminalCell[]? GetLine(int index) => this.lines[this.Slot(index)];

    public TerminalLineWrap GetWrap(int index) => this.wraps[this.Slot(index)];

    public TerminalCell[]? Add(TerminalCell[]? line, TerminalLineWrap wrap = TerminalLineWrap.None)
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
            var resized = new TerminalCell[]?[Math.Min(this.limit, Math.Max(4, this.lines.Length * 2))];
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
                var resized = new TerminalCell[]?[capacity];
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

    private void CopyTo(TerminalCell[]?[] target)
    {
        if (this.count == 0) return;
        var first = Math.Min(this.count, this.lines.Length - this.head);
        Array.Copy(this.lines, this.head, target, 0, first);
        Array.Copy(this.lines, 0, target, first, this.count - first);
    }
}
