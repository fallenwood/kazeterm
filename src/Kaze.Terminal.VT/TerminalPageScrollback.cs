namespace Kaze.Terminal.VT;

using System.Runtime.InteropServices;

internal sealed class TerminalPageScrollback(int limit, int columns) : ITerminalScrollback
{
    private const int PageRows = 64;
    private const int PooledPages = 4;
    private readonly LinkedList<Page> pages = new();
    private readonly Stack<Page> pool = new();
    private Page?[] directory = [];
    private int directoryHead;
    private int pageCount;
    private int firstRow;
    private int count;
    private int limit = TerminalScrollbackModes.NormalizeLimit(limit);
    private int columns = columns;

    public int Count => this.count;
    public int Limit => this.limit;

    public CompactCell GetCompactCell(int index, int column, out int hyperlinkId, out CompactExtendedStyle extendedStyle)
    {
        var (page, row) = this.Locate(index);
        return page.GetCompactCell(row, column, this.columns, out hyperlinkId, out extendedStyle);
    }

    public int GetContentEnd(int index, int maxColumns)
    {
        var (page, row) = this.Locate(index);
        return page.GetContentEnd(row, this.columns, maxColumns);
    }

    public long GetRowId(int index)
    {
        var (page, row) = this.Locate(index);
        return page.GetRowId(row);
    }

    public CompactLine? GetLine(int index)
    {
        var (page, row) = this.Locate(index);
        return page.GetLine(row, this.columns);
    }

    public TerminalLineWrap GetWrap(int index)
    {
        var (page, row) = this.Locate(index);
        return page.GetWrap(row);
    }

    public CompactLine? Add(CompactLine? line, TerminalLineWrap wrap = TerminalLineWrap.None)
    {
        if (this.limit == 0) return line;
        if (this.limit > 0 && this.count == this.limit) this.RemoveOldest(1);
        var position = this.firstRow + this.count;
        if (position == this.pageCount * PageRows) this.AppendPage();
        var page = this.pages.Last!.Value;
        page.Set(position % PageRows, line, wrap, this.columns);
        this.count++;
        return line;
    }

    public void SetLimit(int limit)
    {
        this.limit = TerminalScrollbackModes.NormalizeLimit(limit);
        if (this.limit >= 0 && this.count > this.limit) this.RemoveOldest(this.count - this.limit);
        if (this.limit == 0)
        {
            this.pool.Clear();
            this.directory = [];
        }
    }

    public void Resize(int columns)
    {
        if (this.columns == columns) return;
        foreach (var page in this.pages) page.Resize(this.columns, columns);
        this.pool.Clear();
        this.columns = columns;
    }

    public void Clear()
    {
        while (this.pages.First is { } node)
        {
            var page = node.Value;
            this.pages.RemoveFirst();
            this.Release(page);
        }
        Array.Clear(this.directory);
        this.directoryHead = this.pageCount = this.firstRow = this.count = 0;
    }

    private (Page Page, int Row) Locate(int index)
    {
        var position = this.firstRow + index;
        var pageIndex = (this.directoryHead + position / PageRows) % this.directory.Length;
        return (this.directory[pageIndex]!, position % PageRows);
    }

    private void AppendPage()
    {
        if (this.pageCount == this.directory.Length)
        {
            var resized = new Page?[Math.Max(4, this.directory.Length * 2)];
            for (var index = 0; index < this.pageCount; index++) resized[index] = this.directory[(this.directoryHead + index) % this.directory.Length];
            this.directory = resized;
            this.directoryHead = 0;
        }

        var page = this.pool.TryPop(out var reused) ? reused : new Page();
        var slot = (this.directoryHead + this.pageCount) % this.directory.Length;
        this.directory[slot] = page;
        this.pages.AddLast(page);
        this.pageCount++;
    }

    private void RemoveOldest(int amount)
    {
        while (amount > 0)
        {
            var page = this.pages.First!.Value;
            var removed = Math.Min(amount, Math.Min(this.count, PageRows - this.firstRow));
            for (var row = this.firstRow; row < this.firstRow + removed; row++) page.ClearRow(row, this.columns);
            this.firstRow += removed;
            this.count -= removed;
            amount -= removed;
            if (this.firstRow == PageRows || this.count == 0)
            {
                this.pages.RemoveFirst();
                this.directory[this.directoryHead] = null;
                this.directoryHead = (this.directoryHead + 1) % this.directory.Length;
                this.pageCount--;
                this.firstRow = 0;
                if (this.pageCount == 0) this.directoryHead = 0;
                this.Release(page);
            }
        }
    }

    private void Release(Page page)
    {
        page.Clear(this.columns);
        if (this.pool.Count < PooledPages) this.pool.Push(page);
    }

    private readonly record struct PackedStyle(TerminalStyle Style, int HyperlinkId, int ForegroundIndex, int BackgroundIndex, int UnderlineIndex);

    private sealed class Page
    {
        private PackedCell[]? cells;
        private long[]? rowIds;
        private ulong present;
        private ulong wrapped;
        private ulong padded;
        private Table<PackedStyle>? styles;

        public TerminalLineWrap GetWrap(int row) => ((this.wrapped & (1UL << row)) != 0 ? TerminalLineWrap.Wrapped : TerminalLineWrap.None)
            | ((this.padded & (1UL << row)) != 0 ? TerminalLineWrap.Padding : TerminalLineWrap.None);

        public long GetRowId(int row) => this.rowIds is not null ? this.rowIds[row] : 0;

        public int GetContentEnd(int row, int columns, int maxColumns)
        {
            if (!this.HasRow(row) || this.cells is null) return 0;
            var limit = Math.Min(columns, maxColumns);
            var start = row * columns;
            for (var column = limit - 1; column >= 0; column--)
            {
                var packed = this.cells[start + column];
                if (packed.Code is not (0 or ' ' or '\t')) return column + 1;
                if (packed.Style != 0 && this.styles!.Get(packed.Style).Style.Background is not null) return column + 1;
            }
            return 0;
        }

        public CompactCell GetCompactCell(int row, int column, int columns, out int hyperlinkId, out CompactExtendedStyle extendedStyle)
        {
            hyperlinkId = 0;
            extendedStyle = default;
            if (!this.HasRow(row)) return CompactCell.Blank;
            var index = row * columns + column;
            var packed = this.cells![index];
            var cell = this.Decode(packed, out hyperlinkId, out extendedStyle);
            return TerminalBuffer.NormalizeCell(cell, column > 0 && this.cells[index - 1].Width == 2);
        }

        public CompactLine? GetLine(int row, int columns)
        {
            if (!this.HasRow(row)) return null;
            var line = new CompactLine(columns, this.GetRowId(row));
            var start = row * columns;
            for (var column = 0; column < columns; column++)
            {
                line.Cells[column] = this.Decode(this.cells![start + column], out var linkId, out var ext);
                if (linkId != 0) line.SetHyperlink(column, linkId);
                if (!ext.IsDefault) line.SetExtendedStyle(column, ext);
            }
            return line;
        }

        public void Set(int row, CompactLine? line, TerminalLineWrap wrap, int columns)
        {
            var bit = 1UL << row;
            if ((wrap & TerminalLineWrap.Wrapped) != 0) this.wrapped |= bit;
            else this.wrapped &= ~bit;
            if ((wrap & TerminalLineWrap.Padding) != 0) this.padded |= bit;
            else this.padded &= ~bit;
            if (line is null) return;
            this.cells ??= new PackedCell[PageRows * columns];
            this.rowIds ??= new long[PageRows];
            this.rowIds[row] = line.Id;
            this.present |= bit;
            var start = row * columns;
            for (var column = 0; column < columns; column++)
            {
                var cell = line.Cells[column];
                var style = line.GetStyle(column);
                var linkId = cell.HasLink ? line.GetHyperlink(column) : 0;
                var styleId = style == default && linkId == 0 ? 0 : (this.styles ??= new()).Add(new(style, linkId,
                    TerminalStyle.ColorIdentity(style.Foreground), TerminalStyle.ColorIdentity(style.Background), TerminalStyle.ColorIdentity(style.UnderlineColor)));
                this.cells[start + column] = new(cell.Code, styleId, cell.Width, linkId != 0);
            }
        }

        public void Resize(int oldColumns, int columns)
        {
            this.padded = 0;
            if (this.cells is not { } old) return;
            var resized = new PackedCell[PageRows * columns];
            for (var row = 0; row < PageRows; row++)
            {
                if (!this.HasRow(row)) continue;
                var start = row * oldColumns;
                var target = row * columns;
                var copy = Math.Min(oldColumns, columns);
                Array.Copy(old, start, resized, target, copy);
                for (var column = copy; column < oldColumns; column++) this.Release(old[start + column]);
                if (columns < oldColumns && resized[target + columns - 1].Width == 2)
                {
                    var last = target + columns - 1;
                    this.Release(resized[last]);
                    resized[last] = default;
                }
            }
            this.cells = resized;
        }

        public void ClearRow(int row, int columns)
        {
            var bit = 1UL << row;
            this.wrapped &= ~bit;
            this.padded &= ~bit;
            if (this.rowIds is not null) this.rowIds[row] = 0;
            if (!this.HasRow(row)) return;
            var start = row * columns;
            for (var column = 0; column < columns; column++)
            {
                var index = start + column;
                this.Release(this.cells![index]);
                this.cells[index] = default;
            }
            this.present &= ~bit;
        }

        public void Clear(int columns)
        {
            for (var row = 0; row < PageRows; row++) this.ClearRow(row, columns);
            this.styles = null;
        }

        private bool HasRow(int row) => (this.present & (1UL << row)) != 0;

        private CompactCell Decode(PackedCell packed, out int hyperlinkId, out CompactExtendedStyle extendedStyle)
        {
            if (packed.Style == 0)
            {
                hyperlinkId = 0;
                extendedStyle = default;
                var plain = default(CompactCell);
                plain.Code = packed.Code;
                plain.Flags = (byte)(packed.Width & CompactCell.WidthMask);
                return plain;
            }
            var entry = this.styles!.Get(packed.Style);
            hyperlinkId = entry.HyperlinkId;
            var cell = default(CompactCell);
            cell.Code = packed.Code;
            var style = entry.Style;
            cell.SetStyle(in style, packed.Width, hyperlinkId != 0);
            extendedStyle = CompactExtendedStyle.FromStyle(in style);
            return cell;
        }

        private void Release(PackedCell cell)
        {
            if (cell.Style != 0) this.styles!.Release(cell.Style);
        }
    }

    // 8-byte pure unmanaged value type (zero GC pointers per cell).
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private readonly struct PackedCell(uint code, int style, int width, bool hasLink)
    {
        private const int StyleMask = 0x1fffffff;
        private const int LinkBit = 0x20000000;
        public readonly uint Code = code;
        private readonly int meta = (style & StyleMask) | (hasLink ? LinkBit : 0) | ((width & 0x3) << 30);

        public int Style => this.meta & StyleMask;
        public bool HasLink => (this.meta & LinkBit) != 0;
        public int Width => (int)((uint)this.meta >> 30);
    }

    private sealed class Table<T>(IEqualityComparer<T>? comparer = null) where T : notnull
    {
        private readonly Dictionary<T, int> ids = new(comparer);
        private readonly List<(T Value, int References)> entries = [];
        private readonly Stack<int> free = new();

        public int Add(T value)
        {
            if (this.ids.TryGetValue(value, out var id))
            {
                var entry = this.entries[id - 1];
                this.entries[id - 1] = (entry.Value, entry.References + 1);
                return id;
            }

            if (this.free.TryPop(out var index)) this.entries[index] = (value, 1);
            else { index = this.entries.Count; this.entries.Add((value, 1)); }
            id = index + 1;
            this.ids.Add(value, id);
            return id;
        }

        public T Get(int id) => this.entries[id - 1].Value;

        public void Release(int id)
        {
            var index = id - 1;
            var (value, references) = this.entries[index];
            if (references > 1)
            {
                this.entries[index] = (value, references - 1);
                return;
            }

            this.ids.Remove(value);
            this.entries[index] = default;
            this.free.Push(index);
        }
    }
}
