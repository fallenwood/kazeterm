namespace Kaze.Terminal.VT;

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

    public TerminalCell GetCell(int index, int column)
    {
        var (page, row) = this.Locate(index);
        return page.GetCell(row, column, this.columns);
    }

    public TerminalCell[]? GetLine(int index)
    {
        var (page, row) = this.Locate(index);
        return page.GetLine(row, this.columns);
    }

    public TerminalLineWrap GetWrap(int index)
    {
        var (page, row) = this.Locate(index);
        return page.GetWrap(row);
    }

    public TerminalCell[]? Add(TerminalCell[]? line, TerminalLineWrap wrap = TerminalLineWrap.None)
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

    private sealed class Page
    {
        private PackedCell[]? cells;
        private ulong present;
        private ulong wrapped;
        private ulong padded;
        private Table<TerminalStyle>? styles;
        private Table<string>? hyperlinks;

        public TerminalLineWrap GetWrap(int row) => ((this.wrapped & (1UL << row)) != 0 ? TerminalLineWrap.Wrapped : TerminalLineWrap.None)
            | ((this.padded & (1UL << row)) != 0 ? TerminalLineWrap.Padding : TerminalLineWrap.None);

        public TerminalCell GetCell(int row, int column, int columns)
        {
            if (!this.HasRow(row)) return new(string.Empty, default, 1);
            var index = row * columns + column;
            var cell = this.Decode(this.cells![index]);
            return TerminalBuffer.Cell(cell, column > 0 && this.cells[index - 1].Width == 2);
        }

        public TerminalCell[]? GetLine(int row, int columns)
        {
            if (!this.HasRow(row)) return null;
            var result = new TerminalCell[columns];
            for (var column = 0; column < columns; column++) result[column] = this.Decode(this.cells![row * columns + column]);
            return result;
        }

        public void Set(int row, TerminalCell[]? line, TerminalLineWrap wrap, int columns)
        {
            var bit = 1UL << row;
            if ((wrap & TerminalLineWrap.Wrapped) != 0) this.wrapped |= bit;
            else this.wrapped &= ~bit;
            if ((wrap & TerminalLineWrap.Padding) != 0) this.padded |= bit;
            else this.padded &= ~bit;
            if (line is null) return;
            this.cells ??= new PackedCell[PageRows * columns];
            this.present |= bit;
            for (var column = 0; column < columns; column++)
            {
                var cell = line[column];
                var style = cell.Style == default ? 0 : (this.styles ??= new()).Add(cell.Style);
                var hyperlink = cell.Hyperlink is null ? 0 : (this.hyperlinks ??= new(StringComparer.Ordinal)).Add(cell.Hyperlink);
                this.cells[row * columns + column] = new(cell.Text, style, cell.Width, hyperlink);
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
                var copy = Math.Min(oldColumns, columns);
                Array.Copy(old, start, resized, row * columns, copy);
                for (var column = copy; column < oldColumns; column++) this.Release(old[start + column]);
                if (columns < oldColumns && resized[row * columns + columns - 1].Width == 2)
                {
                    var last = row * columns + columns - 1;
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
            this.hyperlinks = null;
        }

        private bool HasRow(int row) => (this.present & (1UL << row)) != 0;

        private TerminalCell Decode(PackedCell cell)
        {
            var style = cell.Style == 0 ? default : this.styles!.Get(cell.Style);
            var hyperlink = cell.Hyperlink == 0 ? null : this.hyperlinks!.Get(cell.Hyperlink);
            return new(cell.Text!, style, cell.Width, hyperlink);
        }

        private void Release(PackedCell cell)
        {
            if (cell.Style != 0) this.styles!.Release(cell.Style);
            if (cell.Hyperlink != 0) this.hyperlinks!.Release(cell.Hyperlink);
        }
    }

    private struct PackedCell(string? text, int style, int width, int hyperlink)
    {
        private const int StyleMask = 0x3fffffff;
        public string? Text = text;
        private readonly int styleAndWidth = style | (width << 30);
        public int Hyperlink = hyperlink;

        public int Style => this.styleAndWidth & StyleMask;
        public int Width => (int)((uint)this.styleAndWidth >> 30);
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
