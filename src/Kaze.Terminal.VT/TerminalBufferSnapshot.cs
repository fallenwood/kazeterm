namespace Kaze.Terminal.VT;

/// <summary>A reusable, consistent copy of the visible terminal cells.</summary>
public sealed class TerminalBufferSnapshot
{
    private TerminalCell[] cells = [];
    private int[] revisions = [];
    private int[] sources = [];
    private int version = int.MinValue;
    private int columns;

    public int Columns => this.columns;
    public int Rows => this.revisions.Length;
    public long Sequence { get; private set; }
    public int ScrollOffset { get; private set; }
    public int ScrollbackCount { get; private set; }
    public int CursorX { get; private set; }
    public int CursorY { get; private set; }
    public bool CursorVisible { get; private set; }

    public TerminalCell GetCell(int column, int row) => (uint)column < (uint)this.Columns && (uint)row < (uint)this.Rows
        ? this.cells[row * this.Columns + column] : default;

    public long RowVersion(int row) => ((long)this.revisions[row] << 32) | (uint)this.sources[row];

    public void Reset()
    {
        this.version = int.MinValue;
        Array.Fill(this.revisions, int.MinValue);
        Array.Fill(this.sources, int.MinValue);
    }

    internal Span<TerminalCell> Row(int row) => this.cells.AsSpan(row * this.Columns, this.Columns);

    internal bool SameRow(int row, int revision, int source) => this.revisions[row] == revision && this.sources[row] == source;

    internal void SetRow(int row, int revision, int source) { this.revisions[row] = revision; this.sources[row] = source; }

    internal bool Prepare(int columns, int rows, int revision)
    {
        if (this.columns != columns || this.Rows != rows)
        {
            this.columns = columns;
            this.cells = new TerminalCell[columns * rows];
            this.revisions = new int[rows];
            this.sources = new int[rows];
            Array.Fill(this.revisions, int.MinValue);
            Array.Fill(this.sources, int.MinValue);
            this.version = int.MinValue;
        }
        if (this.version == revision) return false;
        this.version = revision;
        return true;
    }

    internal void SetState(long sequence, int offset, int count, int x, int y, bool cursor)
    {
        this.Sequence = sequence;
        this.ScrollOffset = offset;
        this.ScrollbackCount = count;
        this.CursorX = x;
        this.CursorY = y;
        this.CursorVisible = cursor;
    }
}
