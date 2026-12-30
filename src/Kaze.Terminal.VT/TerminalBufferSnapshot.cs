namespace Kaze.Terminal.VT;

/// <summary>A reusable, consistent copy of the visible terminal cells.</summary>
public sealed class TerminalBufferSnapshot
{
    private CompactCell[] cells = [];
    private int[] hyperlinks = [];
    private CompactExtendedStyle[] extendedStyles = [];
    private int[] revisions = [];
    private long[] rowIds = [];
    private int[] sources = [];
    private int version = int.MinValue;
    private int columns;
    private TerminalBuffer? owner;

    public int Columns => this.columns;
    public int Rows => this.revisions.Length;
    public long Sequence { get; private set; }
    public int ScrollOffset { get; private set; }
    public int ScrollbackCount { get; private set; }
    public int CursorX { get; private set; }
    public int CursorY { get; private set; }
    public bool CursorVisible { get; private set; }
    public TerminalCursorStyle CursorStyle { get; private set; }
    public TerminalColor? CursorColor { get; private set; }

    public TerminalCell GetCell(int column, int row)
    {
        if ((uint)column >= (uint)this.Columns || (uint)row >= (uint)this.Rows || this.owner is null) return default;
        var index = row * this.Columns + column;
        return this.owner.Materialize(this.cells[index], this.hyperlinks[index], this.extendedStyles[index]);
    }

    internal CompactCell GetCompactCell(int column, int row)
        => (uint)column < (uint)this.Columns && (uint)row < (uint)this.Rows ? this.cells[row * this.Columns + column] : default;

    internal TerminalStyle GetStyle(int column, int row)
    {
        if ((uint)column >= (uint)this.Columns || (uint)row >= (uint)this.Rows) return default;
        var index = row * this.Columns + column;
        var cell = this.cells[index];
        if (!cell.HasExtendedStyle) return cell.Style;
        var ext = this.extendedStyles[index];
        return cell.GetStyle(ext.UnderlineColor, ext.UnderlineStyle, ext.ExtendedAttributes);
    }

    internal string ResolveText(CompactCell cell) => this.owner is not null ? this.owner.ResolveText(cell) : string.Empty;

    /// <summary>Stable content key for row-cache reuse across scroll shifts.</summary>
    public long RowVersion(int row)
    {
        var id = this.rowIds[row];
        var rev = this.revisions[row];
        return id != 0 ? (id << 20) ^ (uint)rev : ((long)rev << 32) | (uint)this.sources[row];
    }

    public long RowIdentity(int row) => this.rowIds[row];

    public void Reset()
    {
        this.version = int.MinValue;
        this.owner = null;
        Array.Fill(this.revisions, int.MinValue);
        Array.Fill(this.rowIds, 0);
        Array.Fill(this.sources, int.MinValue);
    }

    internal Span<CompactCell> RowCells(int row) => this.cells.AsSpan(row * this.Columns, this.Columns);
    internal Span<int> RowHyperlinks(int row) => this.hyperlinks.AsSpan(row * this.Columns, this.Columns);
    internal Span<CompactExtendedStyle> RowExtendedStyles(int row) => this.extendedStyles.AsSpan(row * this.Columns, this.Columns);

    internal bool SameRow(int row, int revision, long rowId, int source)
        => this.revisions[row] == revision && this.rowIds[row] == rowId && this.sources[row] == source;

    internal void SetRow(int row, int revision, long rowId, int source)
    {
        this.revisions[row] = revision;
        this.rowIds[row] = rowId;
        this.sources[row] = source;
    }

    internal bool Prepare(TerminalBuffer buffer, int columns, int rows, int revision)
    {
        var ownerChanged = !ReferenceEquals(this.owner, buffer);
        this.owner = buffer;
        if (this.columns != columns || this.Rows != rows)
        {
            this.columns = columns;
            this.cells = new CompactCell[columns * rows];
            this.hyperlinks = new int[columns * rows];
            this.extendedStyles = new CompactExtendedStyle[columns * rows];
            this.revisions = new int[rows];
            this.rowIds = new long[rows];
            this.sources = new int[rows];
            Array.Fill(this.revisions, int.MinValue);
            Array.Fill(this.sources, int.MinValue);
            this.version = int.MinValue;
        }
        else if (ownerChanged)
        {
            Array.Fill(this.revisions, int.MinValue);
            Array.Fill(this.rowIds, 0);
            Array.Fill(this.sources, int.MinValue);
            this.version = int.MinValue;
        }
        if (this.version == revision) return false;
        this.version = revision;
        return true;
    }

    internal void SetState(long sequence, int offset, int count, int x, int y, bool cursor, TerminalCursorStyle cursorStyle = TerminalCursorStyle.Default, TerminalColor? cursorColor = null)
    {
        this.Sequence = sequence;
        this.ScrollOffset = offset;
        this.ScrollbackCount = count;
        this.CursorX = x;
        this.CursorY = y;
        this.CursorVisible = cursor;
        this.CursorStyle = cursorStyle;
        this.CursorColor = cursorColor;
    }
}
