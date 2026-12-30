namespace Kaze.Terminal.VT;

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

public readonly record struct TerminalColor(byte R, byte G, byte B)
{
    public static TerminalColor FromIndex(int index) => index < 16
        ? Ansi[index]
        : index < 232
            ? new((byte)((index - 16) / 36 * 51), (byte)((index - 16) / 6 % 6 * 51), (byte)((index - 16) % 6 * 51))
            : new((byte)(8 + (index - 232) * 10), (byte)(8 + (index - 232) * 10), (byte)(8 + (index - 232) * 10));

    public static readonly TerminalColor[] Ansi =
    [
        new(0, 0, 0), new(205, 49, 49), new(13, 188, 121), new(229, 229, 16),
        new(36, 114, 200), new(188, 63, 188), new(17, 168, 178), new(229, 229, 229),
        new(102, 102, 102), new(241, 76, 76), new(35, 209, 139), new(245, 245, 67),
        new(59, 142, 234), new(180, 0, 158), new(41, 184, 219), new(255, 255, 255)
    ];
}

[Flags]
public enum TerminalAttributes
{
    None = 0, Bold = 1, Dim = 2, Italic = 4, Underline = 8, Inverse = 16,
    Hidden = 32, Strike = 64, Faint = Dim
}

public readonly record struct TerminalStyle(TerminalColor? Foreground = null, TerminalColor? Background = null, TerminalAttributes Attributes = TerminalAttributes.None);

public readonly record struct TerminalCell(string Text, TerminalStyle Style, int Width = 1, string? Hyperlink = null);

public sealed class TerminalBuffer
{
    private readonly object gate = new();
    private readonly Decoder decoder = Encoding.UTF8.GetDecoder();
    private char[] decoded = [];
    private bool pendingUtf8;
    private static readonly string[] Characters = CreateCharacters();
    private readonly Dictionary<char, string> characters = [];
    private readonly CompactStringPool graphemes = new();
    private readonly CompactStringPool hyperlinks = new();
    private string? lastHyperlink;
    private int lastHyperlinkId;
    private ITerminalScrollback scrollback;
    private CompactLine?[] lines;
    private int[] lineVersions = [];
    private long nextRowId = 1;
    private int version;
    private readonly Stack<CompactLine> linePool = new(64);
    private CompactLine?[] savedLines = [];
    private TerminalLineWrap[] lineWraps;
    private TerminalLineWrap[] savedLineWraps = [];
    private TerminalStyle style;
    private TerminalStyle savedStyle;
    private readonly StringBuilder sequence = new(256);
    private readonly StringBuilder osc = new(256);
    private bool escape;
    private bool csi;
    private bool inOsc;
    private bool oscEscape;
    private bool inApc;
    private bool apcEscape;
    private readonly StringBuilder apc = new(256);
    private bool wrapPending;
    private bool autoWrap = true;
    private bool origin;
    private bool insert;
    private bool alternateActive;
    private bool cursorVisible = true;
    private int top;
    private int bottom;
    private int savedX;
    private int savedY;
    private int savedScrollback;
    private int tabSize = 8;
    private int x;
    private int y;
    private int scrollOffset;
    private long scrollbackSequence;
    private int mouseTracking;
    private int sgrMouse;
    private int urxvtMouse;
    private bool joinNext;

    public TerminalBuffer(int columns, int rows, int scrollbackLimit) : this(columns, rows, scrollbackLimit, TerminalScrollbackMode.RingBuffer) { }

    public TerminalBuffer(int columns = 80, int rows = 24, int scrollbackLimit = 10_000, TerminalScrollbackMode scrollbackMode = TerminalScrollbackMode.RingBuffer)
    {
        this.Columns = Math.Clamp(columns, 2, 1000);
        this.Rows = Math.Clamp(rows, 1, 1000);
        this.scrollback = CreateScrollback(scrollbackMode, scrollbackLimit, this.Columns);
        this.SyncGraphicsHistory();
        this.lines = new CompactLine?[this.Rows];
        this.lineVersions = new int[this.Rows];
        this.lineWraps = new TerminalLineWrap[this.Rows];
        this.bottom = this.Rows - 1;
        this.Protocols.Response += value => this.Response?.Invoke(value);
        this.Graphics.Response += value => this.Response?.Invoke(value);
        this.Graphics.Changed += () => this.Changed?.Invoke();
        this.Graphics.CursorMoveBy += (columns, rows) =>
        {
            lock (this.gate)
            {
                this.Touch();
                this.x += Math.Min(columns, this.Columns - 1 - this.x);
                this.wrapPending = false;
                for (var index = 0; index < rows; index++) this.LineFeed();
            }
        };
    }

    public int Columns { get; private set; }
    public int Rows { get; private set; }
    public int CursorX { get { lock (this.gate) return this.x; } }
    public int CursorY { get { lock (this.gate) return this.y; } }
    public int ScrollbackCount { get { lock (this.gate) return this.scrollback.Count; } }
    public TerminalScrollbackMode ScrollbackMode { get { lock (this.gate) return this.CurrentMode; } }
    private TerminalScrollbackMode CurrentMode => this.scrollback is TerminalPageScrollback ? TerminalScrollbackMode.PageBuffer : TerminalScrollbackMode.RingBuffer;
    public int ScrollOffset { get { lock (this.gate) return this.scrollOffset; } }
    // The sequence advances on full-screen scrolling even when old history is evicted or disabled.
    internal (long Sequence, int Offset, int Count) ScrollbackPosition { get { lock (this.gate) return (this.scrollbackSequence, this.scrollOffset, this.scrollback.Count); } }
    public bool CursorVisible { get { lock (this.gate) return this.cursorVisible; } }
    public bool ApplicationCursor { get; private set; }
    public bool ApplicationKeypad { get; private set; }
    public bool BracketedPaste { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public bool ApplicationMouse => this.MouseTracking != 0;
    public int MouseMode => this.SgrMouse ? 1006 : this.MouseTracking;
    public int MouseTracking
    {
        get
        {
            var tracking = Volatile.Read(ref this.mouseTracking);
            return (tracking & 8) != 0 ? 1003 : (tracking & 4) != 0 ? 1002 : (tracking & 2) != 0 ? 1000 : (tracking & 1) != 0 ? 9 : 0;
        }
    }
    public bool SgrMouse => Volatile.Read(ref this.sgrMouse) != 0;
    internal bool UrxvtMouse => Volatile.Read(ref this.urxvtMouse) != 0;
    public TerminalProtocols Protocols { get; } = new();
    public TerminalGraphics Graphics { get; } = new();
    public event Action<string>? Response;
    public event Action? Changed;

    public TerminalCell GetCell(int column, int row)
    {
        lock (this.gate)
        {
            if (column < 0 || column >= this.Columns || row < 0 || row >= this.Rows) return default;
            return this.CellAt(column, row - this.scrollOffset);
        }
    }

    public TerminalCell GetCellAt(int column, int row)
    {
        lock (this.gate) return this.CellAt(column, row);
    }

    public int SampleLineEnds(Span<int> destination, int maxColumns)
    {
        lock (this.gate)
        {
            var count = destination.Length;
            if (count == 0) return this.version;
            var history = this.scrollback.Count;
            var total = (long)history + this.Rows;
            var limit = Math.Min(maxColumns, this.Columns);
            for (var index = 0; index < count; index++)
            {
                var line = (int)Math.Min(total - 1, index * total / count) - history;
                if (line < 0)
                {
                    destination[index] = this.scrollback.GetContentEnd(history + line, limit);
                }
                else if (line < this.Rows && this.lines[line] is { } active)
                {
                    destination[index] = ContentEnd(active.Cells, limit);
                }
                else
                {
                    destination[index] = 0;
                }
            }
            return this.version;
        }
    }

    public int Version { get { lock (this.gate) return this.version; } }

    internal static int ContentEnd(CompactCell[] cells, int maxColumns)
    {
        var limit = Math.Min(cells.Length, maxColumns);
        for (var column = limit - 1; column >= 0; column--)
        {
            var cell = cells[column];
            if (cell.Code is not (0 or ' ' or '\t') || (cell.Flags & CompactCell.HasBackground) != 0) return column + 1;
        }
        return 0;
    }

    private TerminalCell CellAt(int column, int row)
    {
        if (column < 0 || column >= this.Columns || row < -this.scrollback.Count || row >= this.Rows) return default;
        if (row < 0)
        {
            var packed = this.scrollback.GetCompactCell(this.scrollback.Count + row, column, out var linkId);
            return this.Materialize(packed, linkId);
        }
        if (this.lines[row] is not { } line) return new(string.Empty, default, 1);
        var cell = NormalizeCell(line.Cells, column);
        return this.Materialize(cell, cell.HasLink ? line.GetHyperlink(column) : 0);
    }

    public void Capture(TerminalBufferSnapshot snapshot, int rows)
    {
        lock (this.gate)
        {
            rows = Math.Clamp(rows, 0, this.Rows);
            if (snapshot.Prepare(this, this.Columns, rows, this.version))
            {
                for (var row = 0; row < rows; row++)
                {
                    var absolute = row - this.scrollOffset;
                    var scrollIndex = this.scrollback.Count + absolute;
                    var rowId = absolute < 0 ? this.scrollback.GetRowId(scrollIndex) : this.lines[absolute]?.Id ?? 0;
                    var revision = absolute < 0 ? 0 : this.lineVersions[absolute];
                    if (snapshot.SameRow(row, revision, rowId, absolute)) continue;
                    var target = snapshot.RowCells(row);
                    var targetLinks = snapshot.RowHyperlinks(row);
                    if (absolute < 0)
                    {
                        for (var column = 0; column < this.Columns; column++)
                        {
                            target[column] = this.scrollback.GetCompactCell(scrollIndex, column, out var linkId);
                            targetLinks[column] = linkId;
                        }
                    }
                    else if (this.lines[absolute] is { } line)
                    {
                        var cells = line.Cells;
                        for (var column = 0; column < this.Columns; column++) target[column] = NormalizeCell(cells, column);
                        if (line.Hyperlinks is { } links) links.AsSpan(0, this.Columns).CopyTo(targetLinks);
                        else targetLinks.Clear();
                    }
                    else
                    {
                        target.Fill(CompactCell.Blank);
                        targetLinks.Clear();
                    }
                    snapshot.SetRow(row, revision, rowId, absolute);
                }
            }
            snapshot.SetState(this.scrollbackSequence, this.scrollOffset, this.scrollback.Count, this.x, this.y, this.cursorVisible);
        }
    }

    public (bool Wrapped, bool Padding) GetLineWrap(int row)
    {
        lock (this.gate)
        {
            if (row < -this.scrollback.Count || row >= this.Rows) return default;
            var wrap = row < 0 ? this.scrollback.GetWrap(this.scrollback.Count + row) : this.lineWraps[row];
            return ((wrap & TerminalLineWrap.Wrapped) != 0, (wrap & TerminalLineWrap.Padding) != 0);
        }
    }

    internal static CompactCell NormalizeCell(CompactCell[] line, int column)
        => NormalizeCell(line[column], column > 0 && line[column - 1].Width == 2);

    internal static CompactCell NormalizeCell(CompactCell cell, bool previousWide)
    {
        if (cell.Width == 0 && !previousWide)
        {
            var normalized = cell;
            normalized.Code = 0;
            normalized.Flags = (byte)((cell.Flags & ~CompactCell.WidthMask) | 1);
            return normalized;
        }
        return cell;
    }

    internal string ResolveText(CompactCell cell)
    {
        if (cell.Code == 0) return string.Empty;
        if (cell.IsGrapheme) return this.graphemes.Get(cell.GraphemeId);
        if (cell.Code < Characters.Length) return Characters[cell.Code];
        if (cell.Code <= char.MaxValue) return this.Character((char)cell.Code);
        return char.ConvertFromUtf32((int)cell.Code);
    }

    internal TerminalCell Materialize(CompactCell cell, int hyperlinkId)
    {
        var link = hyperlinkId == 0 ? null : this.hyperlinks.Get(hyperlinkId);
        return new(this.ResolveText(cell), cell.Style, cell.Width, link);
    }

    private int CurrentHyperlinkId()
    {
        var link = this.Protocols.Hyperlink;
        if (link is null) return 0;
        if (ReferenceEquals(link, this.lastHyperlink)) return this.lastHyperlinkId;
        this.lastHyperlink = link;
        return this.lastHyperlinkId = this.hyperlinks.Intern(link);
    }

    public void SetScrollbackMode(TerminalScrollbackMode mode)
    {
        lock (this.gate)
        {
            if (mode is not (TerminalScrollbackMode.RingBuffer or TerminalScrollbackMode.PageBuffer))
            {
                throw new ArgumentOutOfRangeException(nameof(mode), mode, null);
            }
            if (this.CurrentMode == mode) return;
            this.Touch();
            var replacement = CreateScrollback(mode, this.scrollback.Limit, this.Columns);
            if (mode == TerminalScrollbackMode.PageBuffer || replacement.Limit > 0)
            {
                for (var index = 0; index < this.scrollback.Count; index++) replacement.Add(this.scrollback.GetLine(index), this.scrollback.GetWrap(index));
            }
            this.scrollback = replacement;
            this.scrollOffset = Math.Min(this.scrollOffset, this.scrollback.Count);
            this.SyncGraphicsHistory();
        }
    }

    private static ITerminalScrollback CreateScrollback(TerminalScrollbackMode mode, int limit, int columns) => mode switch
    {
        TerminalScrollbackMode.RingBuffer => new TerminalRingScrollback(limit),
        TerminalScrollbackMode.PageBuffer => new TerminalPageScrollback(limit, columns),
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null)
    };

    public void Scroll(int delta)
    {
        lock (this.gate)
        {
            var offset = (int)Math.Clamp((long)this.scrollOffset + delta, 0, this.scrollback.Count);
            if (offset != this.scrollOffset) { this.Touch(); this.scrollOffset = offset; }
        }
    }

    public void ScrollTo(int offset)
    {
        lock (this.gate)
        {
            var value = Math.Clamp(offset, 0, this.scrollback.Count);
            if (value != this.scrollOffset) { this.Touch(); this.scrollOffset = value; }
        }
    }

    public void SetScrollbackLimit(int limit)
    {
        lock (this.gate)
        {
            if (this.scrollback.Limit == TerminalScrollbackModes.NormalizeLimit(limit)) return;
            this.Touch();
            this.scrollback.SetLimit(limit);
            this.scrollOffset = Math.Min(this.scrollOffset, this.scrollback.Count);
            this.SyncGraphicsHistory();
        }
    }

    private void SyncGraphicsHistory()
    {
        var limit = this.scrollback.Limit;
        this.Graphics.SetHistoryLimit(limit < 0 && this.CurrentMode == TerminalScrollbackMode.RingBuffer ? 0 : limit);
    }

    private void ClearScrollback()
    {
        this.Touch();
        this.scrollback.Clear();
        this.scrollOffset = this.savedScrollback = 0;
        this.Graphics.ClearHistory();
    }

    public void Clear()
    {
        lock (this.gate)
        {
            this.Touch();
            for (var row = 0; row < this.Rows; row++) this.ReleaseLine(row);
            Array.Clear(this.lineWraps);
            this.MarkAll();
            this.ClearScrollback();
            this.Graphics.Clear();
            this.x = this.y = 0;
            this.wrapPending = false;
        }

        this.Changed?.Invoke();
    }

    public void Resize(int columns, int rows)
    {
        lock (this.gate)
        {
            columns = Math.Clamp(columns, 2, 1000);
            rows = Math.Clamp(rows, 1, 1000);
            if (columns == this.Columns && rows == this.Rows)
            {
                return;
            }

            this.Touch();
            if (this.Columns != columns) this.linePool.Clear();
            var oldColumns = this.Columns;
            var oldRows = this.Rows;
            var oldBottom = this.bottom;
            this.lines = ResizeLines(this.lines, oldRows, rows, oldColumns, columns);
            this.lineVersions = new int[rows];
            this.MarkAll();
            this.savedLines = ResizeLines(this.savedLines, this.savedLines.Length, rows, oldColumns, columns);
            this.lineWraps = ResizeWraps(this.lineWraps, rows, oldColumns != columns);
            this.savedLineWraps = ResizeWraps(this.savedLineWraps, rows, oldColumns != columns);
            if (oldColumns != columns)
            {
                this.scrollback.Resize(columns);
            }

            this.Columns = columns;
            this.Rows = rows;
            this.x = Math.Min(this.x, columns - 1);
            this.y = Math.Min(this.y, rows - 1);
            this.top = Math.Min(this.top, rows - 1);
            this.bottom = oldBottom == oldRows - 1 ? rows - 1 : Math.Min(oldBottom, rows - 1);
            this.scrollOffset = Math.Min(this.scrollOffset, this.scrollback.Count);
            this.wrapPending = false;
        }
    }

    public void Write(ReadOnlySpan<byte> bytes) => this.WriteCore(bytes, false);

    internal void WriteScalar(ReadOnlySpan<byte> bytes) => this.WriteCore(bytes, true);

    private void WriteCore(ReadOnlySpan<byte> bytes, bool scalar)
    {
        if (bytes.IsEmpty) return;
        var changed = false;
        lock (this.gate)
        {
            this.Touch();
            if (scalar && !this.pendingUtf8 && System.Text.Ascii.IsValid(bytes))
            {
                foreach (var value in bytes) this.Process((char)value);
                changed = true;
            }
            else
            {
                var consumed = 0;
                if (!scalar && !this.pendingUtf8)
                {
                    consumed = this.ProcessBytes(bytes);
                    changed = consumed > 0;
                }
                if (consumed < bytes.Length)
                {
                    var remaining = bytes[consumed..];
                    var size = Encoding.UTF8.GetMaxCharCount(remaining.Length) + 2;
                    if (this.decoded.Length < size) this.decoded = new char[size];
                    var count = this.decoder.GetChars(remaining, this.decoded, false);
                    if (scalar) for (var index = 0; index < count; index++) this.Process(this.decoded[index]);
                    else this.ProcessChars(this.decoded.AsSpan(0, count));
                    changed |= count > 0;
                    this.pendingUtf8 = bytes[^1] >= 0x80;
                }
                else this.pendingUtf8 = false;
            }
        }
        if (changed) this.Changed?.Invoke();
    }

    public void Write(string text)
    {
        var size = Encoding.UTF8.GetByteCount(text);
        if (size <= 512)
        {
            Span<byte> bytes = stackalloc byte[size];
            Encoding.UTF8.GetBytes(text, bytes);
            this.Write(bytes);
            return;
        }
        var rented = ArrayPool<byte>.Shared.Rent(size);
        try
        {
            var count = Encoding.UTF8.GetBytes(text, rented);
            this.Write(rented.AsSpan(0, count));
        }
        finally { ArrayPool<byte>.Shared.Return(rented); }
    }

    public string GetText(int startRow = 0, int endRow = -1)
    {
        lock (this.gate)
        {
            var end = endRow < 0 ? this.Rows - 1 : Math.Min(endRow, this.Rows - 1);
            var builder = new StringBuilder();
            for (var row = Math.Max(0, startRow); row <= end; row++)
            {
                if (row > startRow) builder.Append('\n');
                for (var column = 0; column < this.Columns; column++)
                {
                    var cell = this.CellAt(column, row - this.scrollOffset);
                    if (cell.Text is { Length: > 0 }) builder.Append(cell.Text);
                    else if (cell.Width != 0) builder.Append(' ');
                }
            }

            return builder.ToString();
        }
    }

    private TerminalVtMode? Mode => this.inApc || this.inOsc ? TerminalVtMode.String : this.csi ? TerminalVtMode.Csi : this.escape ? null : TerminalVtMode.Ground;

    private int ProcessBytes(ReadOnlySpan<byte> data)
    {
        var length = data.Length;
        while (!data.IsEmpty)
        {
            if (data[0] >= 0x80) return length - data.Length;
            var mode = this.Mode;
            if (mode is null || mode == TerminalVtMode.String && (this.oscEscape || this.apcEscape) || mode == TerminalVtMode.Ground && (this.insert || this.joinNext))
            {
                this.Process((char)data[0]);
                data = data[1..];
                continue;
            }
            var first = data[0];
            if (mode == TerminalVtMode.Ground && (first < 0x20 || first >= 0x7f) || mode == TerminalVtMode.Csi && (first < 0x20 || first >= 0x40) || mode == TerminalVtMode.String && first is 7 or 27)
            {
                this.Process((char)first);
                data = data[1..];
                continue;
            }
            var scanMode = mode == TerminalVtMode.String ? TerminalVtMode.RawString : mode.Value;
            var end = TerminalVtScanner.Find(data, scanMode);
            if (end == 0)
            {
                this.Process((char)data[0]);
                data = data[1..];
                continue;
            }
            var run = data[..end];
            if (mode == TerminalVtMode.Ground) this.WriteAscii(run);
            else if (mode == TerminalVtMode.Csi) AppendAscii(this.sequence, run, 256);
            else if (this.inOsc) AppendAscii(this.osc, run, 4096);
            else AppendAscii(this.apc, run, 16_384);
            data = data[end..];
        }
        return length;
    }

    private void ProcessChars(ReadOnlySpan<char> data)
    {
        while (!data.IsEmpty)
        {
            var mode = this.Mode;
            if (mode is null || mode == TerminalVtMode.String && (this.oscEscape || this.apcEscape) || mode == TerminalVtMode.Ground && (this.insert || this.joinNext))
            {
                this.Process(data[0]);
                data = data[1..];
                continue;
            }
            var first = data[0];
            if (mode == TerminalVtMode.Ground && first >= 0x7f && data.Length >= 16)
            {
                var ascii = data.IndexOfAnyInRange('\0', '~');
                var unicode = ascii < 0 ? data.Length : ascii;
                this.WriteUnicode(data[..unicode]);
                data = data[unicode..];
                continue;
            }
            if (mode == TerminalVtMode.Ground && (first < 0x20 || first >= 0x7f) || mode == TerminalVtMode.Csi && (first < 0x20 || first >= 0x40) || mode == TerminalVtMode.String && first is '\a' or '\u001b')
            {
                this.Process(first);
                data = data[1..];
                continue;
            }
            var end = TerminalVtScanner.Find(data, mode.Value);
            if (end == 0)
            {
                this.Process(data[0]);
                data = data[1..];
                continue;
            }
            var run = data[..end];
            if (mode == TerminalVtMode.Ground) this.WriteAscii(run);
            else if (mode == TerminalVtMode.Csi) AppendChars(this.sequence, run, 256);
            else if (this.inOsc) AppendChars(this.osc, run, 4096);
            else AppendChars(this.apc, run, 16_384);
            data = data[end..];
        }
    }

    private static void AppendAscii(StringBuilder target, ReadOnlySpan<byte> data, int maximum)
    {
        var length = Math.Min(data.Length, maximum - target.Length);
        for (var index = 0; index < length; index++) target.Append((char)data[index]);
    }

    private static void AppendChars(StringBuilder target, ReadOnlySpan<char> data, int maximum)
    {
        var length = Math.Min(data.Length, maximum - target.Length);
        if (length > 0) target.Append(data[..length]);
    }

    private void WriteAscii(ReadOnlySpan<byte> data)
    {
        while (!data.IsEmpty)
        {
            if (this.wrapPending && this.autoWrap) { this.x = 0; this.LineFeed(TerminalLineWrap.Wrapped); }
            if (!this.autoWrap && this.x == this.Columns - 1)
            {
                foreach (var value in data) this.Process((char)value);
                return;
            }
            var count = Math.Min(data.Length, this.Columns - this.x);
            var line = this.Line(this.y);
            var linkId = this.CurrentHyperlinkId();
            var hasLink = linkId != 0;
            var cells = line.Cells;
            if (count >= 16 && data[..count].IndexOfAnyExcept(data[0]) < 0)
            {
                cells.AsSpan(this.x, count).Fill(CompactCell.FromAscii(data[0], in this.style, hasLink));
                line.FillHyperlink(this.x, count, linkId);
                this.AdvanceAscii(count);
                data = data[count..];
                continue;
            }
            var template = CompactCell.FromAscii(0, in this.style, hasLink);
            ref var source = ref MemoryMarshal.GetReference(data);
            ref var destination = ref cells[this.x];
            for (var index = 0; index < count; index++)
            {
                var cell = template;
                cell.Code = Unsafe.Add(ref source, index);
                Unsafe.Add(ref destination, index) = cell;
            }
            line.FillHyperlink(this.x, count, linkId);
            this.AdvanceAscii(count);
            data = data[count..];
        }
    }

    private void WriteAscii(ReadOnlySpan<char> data)
    {
        while (!data.IsEmpty)
        {
            if (this.wrapPending && this.autoWrap) { this.x = 0; this.LineFeed(TerminalLineWrap.Wrapped); }
            if (!this.autoWrap && this.x == this.Columns - 1)
            {
                foreach (var value in data) this.Process(value);
                return;
            }
            var count = Math.Min(data.Length, this.Columns - this.x);
            var line = this.Line(this.y);
            var linkId = this.CurrentHyperlinkId();
            var hasLink = linkId != 0;
            var cells = line.Cells;
            if (count >= 16 && data[..count].IndexOfAnyExcept(data[0]) < 0)
            {
                cells.AsSpan(this.x, count).Fill(CompactCell.FromAscii((byte)data[0], in this.style, hasLink));
                line.FillHyperlink(this.x, count, linkId);
                this.AdvanceAscii(count);
                data = data[count..];
                continue;
            }
            var template = CompactCell.FromAscii(0, in this.style, hasLink);
            ref var source = ref MemoryMarshal.GetReference(data);
            ref var destination = ref cells[this.x];
            for (var index = 0; index < count; index++)
            {
                var cell = template;
                cell.Code = Unsafe.Add(ref source, index);
                Unsafe.Add(ref destination, index) = cell;
            }
            line.FillHyperlink(this.x, count, linkId);
            this.AdvanceAscii(count);
            data = data[count..];
        }
    }

    private void WriteUnicode(ReadOnlySpan<char> data)
    {
        var linkId = this.CurrentHyperlinkId();
        var hasLink = linkId != 0;
        var template = CompactCell.Empty(in this.style, 2);
        if (hasLink) template.Flags |= CompactCell.HasHyperlink;
        var trailing = CompactCell.Empty(in this.style, 0);
        var index = 0;
        while (index < data.Length)
        {
            var value = data[index];
            if (this.insert || this.joinNext || char.IsSurrogate(value) || char.IsControl(value)
                || value is '\u200c' or '\u200d' or >= '\ufe00' and <= '\ufe0f')
            {
                this.Process(value);
                index++;
                continue;
            }
            var wide = IsWide(value);
            if (!wide && value >= '\u0300' && char.GetUnicodeCategory(value) is System.Globalization.UnicodeCategory.NonSpacingMark
                or System.Globalization.UnicodeCategory.SpacingCombiningMark or System.Globalization.UnicodeCategory.EnclosingMark)
            {
                this.Process(value);
                index++;
                continue;
            }
            if (this.wrapPending && this.autoWrap)
            {
                this.x = 0;
                this.LineFeed(TerminalLineWrap.Wrapped);
            }
            if (wide && this.x == this.Columns - 1)
            {
                if (this.autoWrap)
                {
                    this.x = 0;
                    this.LineFeed(TerminalLineWrap.Wrapped | TerminalLineWrap.Padding);
                }
                else { index++; continue; }
            }
            this.wrapPending = false;
            var line = this.Line(this.y);
            var cells = line.Cells;
            var width = wide ? 2 : 1;
            var cell = template;
            cell.Code = value;
            if (!wide) cell.Flags = (byte)((cell.Flags & ~CompactCell.WidthMask) | 1);
            cells[this.x] = cell;
            if (hasLink || line.Hyperlinks is not null) line.SetHyperlink(this.x, linkId);
            if (wide)
            {
                cells[this.x + 1] = trailing;
                if (line.Hyperlinks is not null) line.SetHyperlink(this.x + 1, 0);
            }
            if (this.x + width >= this.Columns)
            {
                this.x = this.Columns - 1;
                this.wrapPending = this.autoWrap;
            }
            else this.x += width;
            index++;
        }
    }

    private void AdvanceAscii(int count)
    {
        this.wrapPending = false;
        if (this.x + count >= this.Columns)
        {
            this.x = this.Columns - 1;
            this.wrapPending = this.autoWrap;
        }
        else this.x += count;
    }

    private void Process(char value)
    {
        if (this.inApc)
        {
            if (value == '\a' || value == '\\' && this.apcEscape)
            {
                if (this.apc.Length > 0 && this.apc[0] == 'G') this.Graphics.Command(this.apc.ToString(1, this.apc.Length - 1), this.x, this.y);
                this.inApc = this.apcEscape = false; this.apc.Clear();
                return;
            }
            if (this.apcEscape) this.apc.Append('\u001b');
            this.apcEscape = value == '\u001b';
            if (!this.apcEscape && this.apc.Length < 16_384) this.apc.Append(value);
            return;
        }
        if (this.inOsc)
        {
            if (value == '\a' || value == '\\' && this.oscEscape)
            {
                this.ExecuteOsc();
                this.inOsc = false;
                this.oscEscape = false;
                return;
            }

            if (this.oscEscape) this.osc.Append('\u001b');
            this.oscEscape = value == '\u001b';
            if (!this.oscEscape && this.osc.Length < 4096) this.osc.Append(value);
            return;
        }

        if (this.csi)
        {
            if (value is >= '@' and <= '~')
            {
                this.ExecuteCsi(value);
                this.csi = false;
                this.sequence.Clear();
            }
            else if (value is >= ' ' and <= '?' && this.sequence.Length < 256)
            {
                this.sequence.Append(value);
            }
            else if (value == '\u001b')
            {
                this.csi = false;
                this.escape = true;
            }

            return;
        }

        if (this.escape)
        {
            this.escape = false;
            switch (value)
            {
                case '[': this.csi = true; this.sequence.Clear(); return;
                case ']': this.inOsc = true; this.osc.Clear(); return;
                case '_': this.inApc = true; this.apc.Clear(); return;
                case '7': this.SaveCursor(); return;
                case '8': this.RestoreCursor(); return;
                case 'D': this.LineFeed(); return;
                case 'E': this.x = 0; this.LineFeed(); return;
                case 'M': this.ReverseIndex(); return;
                case 'c': this.Reset(); return;
                case '=': this.ApplicationKeypad = true; return;
                case '>': this.ApplicationKeypad = false; return;
                case '(' or ')' or '*' or '+': this.escape = true; return;
                case '0' or 'A' or 'B': return;
            }

            return;
        }

        switch (value)
        {
            case '\u001b': this.escape = true; return;
            case '\a': this.Protocols.Ring(); return;
            case '\b': this.x = Math.Max(0, this.x - 1); this.wrapPending = false; return;
            case '\t': this.x = Math.Min(this.Columns - 1, (this.x / this.tabSize + 1) * this.tabSize); return;
            case '\r': this.x = 0; this.wrapPending = false; return;
            case '\n' or '\v' or '\f': this.LineFeed(); return;
            case '\0': return;
        }

        if (char.IsControl(value) || char.IsSurrogate(value) && char.IsLowSurrogate(value))
        {
            if (char.IsLowSurrogate(value) && (this.x > 0 || this.wrapPending))
            {
                var line = this.Line(this.y);
                var cells = line.Cells;
                var position = this.wrapPending ? this.x : this.x - 1;
                var index = cells[position].Width == 0 ? position - 1 : position;
                var text = index >= 0 ? this.ResolveText(cells[index]) : null;
                if (text is { Length: > 0 } && char.IsHighSurrogate(text[^1]))
                {
                    var codepoint = char.ConvertToUtf32(text[^1], value);
                    var wide = codepoint is >= 0x1f300 and <= 0x1faff or >= 0x20000 and <= 0x3fffd;
                    var original = cells[index];
                    var originalStyle = original.Style;
                    var originalLink = original.HasLink ? line.GetHyperlink(index) : 0;
                    if (text.Length > 1 && text[^2] == '\u200d')
                    {
                        cells[index] = CompactCell.FromGrapheme(this.graphemes.Intern(text + value), in originalStyle, original.Width, originalLink != 0);
                        return;
                    }
                    if (Rune.GetUnicodeCategory(new Rune(codepoint)) is System.Globalization.UnicodeCategory.NonSpacingMark
                        or System.Globalization.UnicodeCategory.SpacingCombiningMark or System.Globalization.UnicodeCategory.EnclosingMark)
                    {
                        cells[index] = CompactCell.FromGrapheme(this.graphemes.Intern(text + value), in originalStyle, original.Width, originalLink != 0);
                        return;
                    }
                    if (wide && index == this.Columns - 1)
                    {
                        if (!this.autoWrap) { cells[index] = default; line.SetHyperlink(index, 0); return; }
                        cells[index] = default;
                        line.SetHyperlink(index, 0);
                        this.x = 0;
                        this.LineFeed(TerminalLineWrap.Wrapped | TerminalLineWrap.Padding);
                        line = this.Line(this.y);
                        cells = line.Cells;
                        index = 0;
                    }
                    var combined = text.Length == 1
                        ? CompactCell.FromCodepoint((uint)codepoint, in originalStyle, wide ? 2 : 1, originalLink != 0)
                        : CompactCell.FromGrapheme(this.graphemes.Intern(text + value), in originalStyle, wide ? 2 : 1, originalLink != 0);
                    cells[index] = combined;
                    line.SetHyperlink(index, originalLink);
                    if (wide && index + 1 < this.Columns && (cells[index + 1].IsEmpty || index == 0 && this.x == 0))
                    {
                        cells[index + 1] = CompactCell.Empty(in this.style, 0);
                        line.SetHyperlink(index + 1, 0);
                        if (index == 0 && this.x == 0 || index + 1 == this.x) this.x = Math.Min(this.Columns - 1, index + 2);
                    }
                    if (wide && index + 2 >= this.Columns) this.wrapPending = this.autoWrap;
                }
            }

            return;
        }

        if (value is '\u200c' or '\u200d' or >= '\ufe00' and <= '\ufe0f' || (value >= '\u0300' && !IsWide(value) && char.GetUnicodeCategory(value) is System.Globalization.UnicodeCategory.NonSpacingMark
            or System.Globalization.UnicodeCategory.SpacingCombiningMark
            or System.Globalization.UnicodeCategory.EnclosingMark))
        {
            if (this.x > 0 || this.wrapPending)
            {
                var line = this.Line(this.y);
                var cells = line.Cells;
                var position = this.wrapPending ? this.x : this.x - 1;
                var index = cells[position].Width == 0 ? position - 1 : position;
                if (index >= 0 && !cells[index].IsEmpty)
                {
                    var original = cells[index];
                    var originalStyle = original.Style;
                    var combined = this.ResolveText(original) + value;
                    var widthNow = original.Width;
                    if (value == '\ufe0f' && widthNow == 1 && index + 1 < this.Columns && combined.Length > 1)
                    {
                        var previous = combined[^2];
                        if (previous is '\u2764' or '\u263a' or '\u2639' or >= '\u2600' and <= '\u27bf' && cells[index + 1].IsEmpty)
                        {
                            widthNow = 2;
                            cells[index + 1] = CompactCell.Empty(in this.style, 0);
                            line.SetHyperlink(index + 1, 0);
                            if (this.x == index + 1) this.x = Math.Min(this.Columns - 1, index + 2);
                            if (index + 2 >= this.Columns) this.wrapPending = this.autoWrap;
                        }
                    }
                    cells[index] = CompactCell.FromGrapheme(this.graphemes.Intern(combined), in originalStyle, widthNow, original.HasLink);
                }
            }
            if (value == '\u200d') this.joinNext = true;
            return;
        }

        if (this.joinNext)
        {
            this.joinNext = false;
            if (this.x > 0 || this.wrapPending)
            {
                var line = this.Line(this.y);
                var cells = line.Cells;
                var position = this.wrapPending ? this.x : this.x - 1;
                var index = cells[position].Width == 0 ? position - 1 : position;
                if (index >= 0 && !cells[index].IsEmpty)
                {
                    var existing = this.ResolveText(cells[index]);
                    if (existing.Length > 0 && existing[^1] == '\u200d')
                    {
                        var original = cells[index];
                        var originalStyle = original.Style;
                        cells[index] = CompactCell.FromGrapheme(this.graphemes.Intern(existing + value), in originalStyle, original.Width, original.HasLink);
                        return;
                    }
                }
            }
        }

        var width = IsWide(value) ? 2 : 1;
        if (this.wrapPending && this.autoWrap)
        {
            this.x = 0;
            this.LineFeed(TerminalLineWrap.Wrapped);
        }

        if (width == 2 && this.x == this.Columns - 1)
        {
            if (this.autoWrap)
            {
                this.x = 0;
                this.LineFeed(TerminalLineWrap.Wrapped | TerminalLineWrap.Padding);
            }
            else return;
        }

        this.wrapPending = false;
        var targetLine = this.Line(this.y);
        var targetCells = targetLine.Cells;
        if (this.insert)
        {
            Array.Copy(targetCells, this.x, targetCells, Math.Min(this.Columns - 1, this.x + width), this.Columns - this.x - width);
            Array.Clear(targetCells, this.x, width);
            if (targetLine.Hyperlinks is { } links)
            {
                Array.Copy(links, this.x, links, Math.Min(this.Columns - 1, this.x + width), this.Columns - this.x - width);
                Array.Clear(links, this.x, width);
            }
        }

        var currentLinkId = this.CurrentHyperlinkId();
        targetCells[this.x] = CompactCell.FromCodepoint(value, in this.style, width, currentLinkId != 0);
        targetLine.SetHyperlink(this.x, currentLinkId);
        if (width == 2)
        {
            targetCells[this.x + 1] = CompactCell.Empty(in this.style, 0);
            targetLine.SetHyperlink(this.x + 1, 0);
        }
        if (this.x + width >= this.Columns)
        {
            this.x = this.Columns - 1;
            this.wrapPending = this.autoWrap;
        }
        else this.x += width;
    }

    private void ExecuteCsi(char command)
    {
        var privateMode = this.sequence.Length > 0 && this.sequence[0] is '?' or '>' or '<' or '=';
        Span<int> storage = stackalloc int[257];
        var count = 0;
        var start = privateMode ? 1 : 0;
        for (var index = start; index <= this.sequence.Length; index++)
        {
            if (index < this.sequence.Length && this.sequence[index] != ';') continue;
            var value = 0;
            for (var digit = start; digit < index; digit++)
            {
                var current = this.sequence[digit];
                if (current is < '0' or > '9') { value = 0; break; }
                if (value < int.MaxValue / 10 || value == int.MaxValue / 10 && current - '0' <= 7) value = value * 10 + current - '0';
                else { value = 0; break; }
            }
            storage[count++] = value;
            start = index + 1;
        }
        var values = storage[..count];

        var first = count > 0 ? values[0] : 0;
        var second = count > 1 ? values[1] : 0;
        int Value(int index = 0, int fallback = 1) => (index == 0 ? first : second) > 0 ? (index == 0 ? first : second) : fallback;
        if (privateMode)
        {
            foreach (var mode in values)
            {
                var enabled = command == 'h';
                switch (mode)
                {
                    case 1: this.ApplicationCursor = enabled; break;
                    case 6: this.origin = enabled; this.x = 0; this.y = enabled ? this.top : 0; break;
                    case 7: this.autoWrap = enabled; break;
                    case 12: this.cursorVisible = enabled; break;
                    case 25: this.cursorVisible = enabled; break;
                    case 47 or 1047 or 1049:
                        if (enabled) this.EnableAlternate(mode == 1049);
                        else this.DisableAlternate(mode == 1049);
                        break;
                    case 1048: if (enabled) this.SaveCursor(); else this.RestoreCursor(); break;
                    case 2004: this.BracketedPaste = enabled; break;
                    case 9 or 1000 or 1002 or 1003:
                        var tracking = mode == 9 ? 1 : mode == 1000 ? 2 : mode == 1002 ? 4 : 8;
                        Volatile.Write(ref this.mouseTracking, enabled ? this.mouseTracking | tracking : this.mouseTracking & ~tracking);
                        break;
                    case 1006:
                        Volatile.Write(ref this.sgrMouse, enabled ? 1 : 0);
                        break;
                    case 1015:
                        Volatile.Write(ref this.urxvtMouse, enabled ? 1 : 0);
                        break;
                }
            }

            return;
        }

        // Styling and queries must not cancel delayed wrapping at the right margin.
        if (command is 'A' or 'B' or 'C' or 'D' or 'E' or 'F' or 'G' or '`' or 'd' or 'H' or 'f'
            or 'J' or 'K' or 'L' or 'M' or 'P' or '@' or 'X' or 'S' or 'T' or 'r' or 's' or 'u')
            this.wrapPending = false;
        switch (command)
        {
            case 'A': this.y = Math.Max(this.origin ? this.top : 0, this.y - Value()); break;
            case 'B': this.y = Math.Min(this.origin ? this.bottom : this.Rows - 1, this.y + Value()); break;
            case 'C': this.x = Math.Min(this.Columns - 1, this.x + Value()); break;
            case 'D': this.x = Math.Max(0, this.x - Value()); break;
            case 'E': this.x = 0; this.y = Math.Min(this.origin ? this.bottom : this.Rows - 1, this.y + Value()); break;
            case 'F': this.x = 0; this.y = Math.Max(this.origin ? this.top : 0, this.y - Value()); break;
            case 'G' or '`': this.x = Math.Clamp(Value() - 1, 0, this.Columns - 1); break;
            case 'd': this.y = Math.Clamp(Value() - 1 + (this.origin ? this.top : 0), this.origin ? this.top : 0, this.origin ? this.bottom : this.Rows - 1); break;
            case 'H' or 'f':
                this.y = Math.Clamp(Value() - 1 + (this.origin ? this.top : 0), this.origin ? this.top : 0, this.origin ? this.bottom : this.Rows - 1);
                this.x = Math.Clamp(Value(1) - 1, 0, this.Columns - 1);
                break;
            case 'J': this.EraseDisplay(values.Length == 0 ? 0 : values[0]); break;
            case 'K': this.EraseLine(values.Length == 0 ? 0 : values[0]); break;
            case 'L': this.InsertLines(Value()); break;
            case 'M': this.DeleteLines(Value()); break;
            case 'P': this.DeleteCells(Value()); break;
            case '@': this.InsertCells(Value()); break;
            case 'X': this.EraseCells(this.x, Value()); break;
            case 'S': for (var i = 0; i < Value(); i++) this.ScrollUp(this.top, this.bottom); break;
            case 'T': for (var i = 0; i < Value(); i++) this.ScrollDown(this.top, this.bottom); break;
            case 'r':
                this.top = Math.Clamp(Value() - 1, 0, this.Rows - 1);
                this.bottom = Math.Clamp(Value(1, this.Rows) - 1, this.top, this.Rows - 1);
                this.x = 0;
                this.y = this.origin ? this.top : 0;
                break;
            case 's': this.SaveCursor(); break;
            case 'u': this.RestoreCursor(); break;
            case 'm': this.SetStyle(values); break;
            case 'h' when values.Contains(4): this.insert = true; break;
            case 'l' when values.Contains(4): this.insert = false; break;
            case 'n' when values.Contains(6): this.Response?.Invoke($"\u001b[{(this.origin ? this.y - this.top : this.y) + 1};{this.x + 1}R"); break;
            case 'n' when values.Contains(5): this.Response?.Invoke("\u001b[0n"); break;
            case 'c' when values.Length == 0 || values[0] == 0: this.Response?.Invoke("\u001b[?1;2c"); break;
        }
    }

    private void SetStyle(ReadOnlySpan<int> values)
    {
        if (values.Length == 0) { this.style = default; return; }
        for (var index = 0; index < values.Length; index++)
        {
            var value = values[index];
            if (value == 0) this.style = default;
            else if (value == 1) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Bold };
            else if (value == 2) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Dim };
            else if (value == 3) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Italic };
            else if (value == 4) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Underline };
            else if (value == 7) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Inverse };
            else if (value == 8) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Hidden };
            else if (value == 9) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Strike };
            else if (value == 22) this.style = this.style with { Attributes = this.style.Attributes & ~(TerminalAttributes.Bold | TerminalAttributes.Dim) };
            else if (value == 23) this.style = this.style with { Attributes = this.style.Attributes & ~TerminalAttributes.Italic };
            else if (value == 24) this.style = this.style with { Attributes = this.style.Attributes & ~TerminalAttributes.Underline };
            else if (value == 27) this.style = this.style with { Attributes = this.style.Attributes & ~TerminalAttributes.Inverse };
            else if (value == 28) this.style = this.style with { Attributes = this.style.Attributes & ~TerminalAttributes.Hidden };
            else if (value == 29) this.style = this.style with { Attributes = this.style.Attributes & ~TerminalAttributes.Strike };
            else if (value is 38 or 48)
            {
                TerminalColor? color = null;
                if (index + 2 < values.Length && values[index + 1] == 5 && values[index + 2] is >= 0 and <= 255)
                {
                    color = TerminalColor.FromIndex(values[index + 2]);
                    index += 2;
                }
                else if (index + 4 < values.Length && values[index + 1] == 2
                    && values[index + 2] is >= 0 and <= 255 && values[index + 3] is >= 0 and <= 255 && values[index + 4] is >= 0 and <= 255)
                {
                    color = new((byte)values[index + 2], (byte)values[index + 3], (byte)values[index + 4]);
                    index += 4;
                }

                if (value == 38) this.style = this.style with { Foreground = color };
                else this.style = this.style with { Background = color };
            }
            else if (value == 39) this.style = this.style with { Foreground = null };
            else if (value == 49) this.style = this.style with { Background = null };
            else if (value is >= 30 and <= 37 || value is >= 90 and <= 97) this.style = this.style with { Foreground = TerminalColor.FromIndex(value < 38 ? value - 30 : value - 90 + 8) };
            else if (value is >= 40 and <= 47 || value is >= 100 and <= 107) this.style = this.style with { Background = TerminalColor.FromIndex(value < 48 ? value - 40 : value - 100 + 8) };
        }
    }

    private void ExecuteOsc()
    {
        var separator = 0;
        while (separator < this.osc.Length && this.osc[separator] != ';') separator++;
        if (separator == 0 || separator == this.osc.Length) return;
        var code = 0;
        var valid = true;
        for (var index = 0; index < separator; index++)
        {
            var value = this.osc[index];
            if (value is < '0' or > '9' || code > int.MaxValue / 10) { valid = false; break; }
            code = code * 10 + value - '0';
        }
        if (valid && code is 0 or 2) this.Title = this.osc.ToString(separator + 1, this.osc.Length - separator - 1);
        else this.Protocols.Handle(this.osc.ToString());
    }

    private CompactLine Line(int row)
    {
        this.Mark(row);
        if (this.lines[row] is { } existing) return existing;
        var id = this.nextRowId++;
        CompactLine line;
        if (this.linePool.TryPop(out var pooled) && pooled.Cells.Length == this.Columns)
        {
            pooled.Id = id;
            line = pooled;
        }
        else line = new CompactLine(this.Columns, id);
        return this.lines[row] = line;
    }

    private void Recycle(CompactLine? line)
    {
        if (line is null || this.linePool.Count >= 64 || line.Cells.Length != this.Columns) return;
        line.Clear();
        this.linePool.Push(line);
    }

    private void ReleaseLine(int row)
    {
        this.Recycle(this.lines[row]);
        this.lines[row] = null;
        this.Mark(row);
    }

    private void Touch() => this.version++;

    private void Mark(int row) => this.lineVersions[row] = this.version;

    private void MarkAll() => Array.Fill(this.lineVersions, this.version);

    private static string[] CreateCharacters()
    {
        var result = new string[256];
        for (var index = 0; index < result.Length; index++) result[index] = ((char)index).ToString();
        return result;
    }

    private string Character(char value)
    {
        if (value < Characters.Length) return Characters[value];
        if (this.characters.TryGetValue(value, out var text)) return text;
        text = value.ToString();
        if (this.characters.Count < 4096) this.characters.Add(value, text);
        return text;
    }

    private void LineFeed(TerminalLineWrap wrap = TerminalLineWrap.None)
    {
        this.wrapPending = false;
        this.joinNext = false;
        this.lineWraps[this.y] = wrap;
        if (this.y == this.bottom) this.ScrollUp(this.top, this.bottom);
        else if (this.y < this.Rows - 1) this.y++;
    }

    private void ReverseIndex()
    {
        if (this.y == this.top) this.ScrollDown(this.top, this.bottom);
        else if (this.y > 0) this.y--;
    }

    private void ScrollUp(int top, int bottom, bool record = true)
    {
        if (record && top == 0 && bottom == this.Rows - 1 && !this.alternateActive)
        {
            this.scrollbackSequence++;
            this.Recycle(this.scrollback.Add(this.lines[top], this.lineWraps[top]));
            if (this.scrollOffset > 0 && this.scrollOffset < this.scrollback.Count) this.scrollOffset++;
        }
        else this.Recycle(this.lines[top]);

        for (var row = top; row < bottom; row++)
        {
            this.lines[row] = this.lines[row + 1];
            this.lineWraps[row] = this.lineWraps[row + 1];
            this.lineVersions[row] = this.lineVersions[row + 1];
        }
        this.lines[bottom] = null;
        this.lineWraps[bottom] = TerminalLineWrap.None;
        this.Mark(bottom);
        if (record && top == 0 && bottom == this.Rows - 1 && !this.alternateActive) this.Graphics.Scroll(1);
    }

    private void ScrollDown(int top, int bottom)
    {
        this.Recycle(this.lines[bottom]);
        for (var row = bottom; row > top; row--)
        {
            this.lines[row] = this.lines[row - 1];
            this.lineWraps[row] = this.lineWraps[row - 1];
            this.lineVersions[row] = this.lineVersions[row - 1];
        }
        this.lines[top] = null;
        this.lineWraps[top] = TerminalLineWrap.None;
        this.Mark(top);
    }

    private void InsertLines(int count)
    {
        if (this.y < this.top || this.y > this.bottom) return;
        for (var index = 0; index < Math.Min(count, this.bottom - this.y + 1); index++) this.ScrollDown(this.y, this.bottom);
    }

    private void DeleteLines(int count)
    {
        if (this.y < this.top || this.y > this.bottom) return;
        for (var index = 0; index < Math.Min(count, this.bottom - this.y + 1); index++) this.ScrollUp(this.y, this.bottom, false);
    }

    private void InsertCells(int count)
    {
        var line = this.Line(this.y);
        var cells = line.Cells;
        count = Math.Min(count, this.Columns - this.x);
        Array.Copy(cells, this.x, cells, this.x + count, this.Columns - this.x - count);
        Array.Clear(cells, this.x, count);
        if (line.Hyperlinks is { } links)
        {
            Array.Copy(links, this.x, links, this.x + count, this.Columns - this.x - count);
            Array.Clear(links, this.x, count);
        }
    }

    private void DeleteCells(int count)
    {
        var line = this.Line(this.y);
        var cells = line.Cells;
        count = Math.Min(count, this.Columns - this.x);
        Array.Copy(cells, this.x + count, cells, this.x, this.Columns - this.x - count);
        Array.Clear(cells, this.Columns - count, count);
        if (line.Hyperlinks is { } links)
        {
            Array.Copy(links, this.x + count, links, this.x, this.Columns - this.x - count);
            Array.Clear(links, this.Columns - count, count);
        }
    }

    private void EraseCells(int start, int count)
    {
        var line = this.Line(this.y);
        var cells = line.Cells;
        var blank = CompactCell.Empty(in this.style, 1);
        var end = Math.Min(this.Columns, start + count);
        for (var index = start; index < end; index++) cells[index] = blank;
        line.FillHyperlink(start, Math.Max(0, end - start), 0);
    }

    private void EraseLine(int mode)
    {
        if (mode == 0) this.EraseCells(this.x, this.Columns - this.x);
        else if (mode == 1) this.EraseCells(0, this.x + 1);
        else if (mode == 2) this.ReleaseLine(this.y);
        if (mode == 2 || mode == 0 && this.x == 0 || mode == 1 && this.x == this.Columns - 1) this.lineWraps[this.y] = TerminalLineWrap.None;
    }

    private void EraseDisplay(int mode)
    {
        if (mode == 0)
        {
            this.EraseLine(0);
            for (var row = this.y + 1; row < this.Rows; row++) { this.ReleaseLine(row); this.lineWraps[row] = TerminalLineWrap.None; }
        }
        else if (mode == 1)
        {
            this.EraseLine(1);
            for (var row = 0; row < this.y; row++) { this.ReleaseLine(row); this.lineWraps[row] = TerminalLineWrap.None; }
        }
        else if (mode == 2 || mode == 3)
        {
            if (mode == 3) this.ClearScrollback();
            for (var row = 0; row < this.Rows; row++) { this.ReleaseLine(row); this.lineWraps[row] = TerminalLineWrap.None; }
            this.Graphics.Clear();
        }
    }

    private void SaveCursor()
    {
        this.savedX = this.x;
        this.savedY = this.y;
        this.savedStyle = this.style;
    }

    private void RestoreCursor()
    {
        this.x = Math.Min(this.savedX, this.Columns - 1);
        this.y = Math.Min(this.savedY, this.Rows - 1);
        this.style = this.savedStyle;
        this.wrapPending = false;
    }

    private void EnableAlternate(bool save)
    {
        if (this.alternateActive) return;
        if (save) this.SaveCursor();
        this.savedLines = this.lines;
        this.savedLineWraps = this.lineWraps;
        this.savedScrollback = this.scrollOffset;
        this.lines = new CompactLine?[this.Rows];
        this.lineWraps = new TerminalLineWrap[this.Rows];
        this.MarkAll();
        this.alternateActive = true;
        this.scrollOffset = 0;
        this.x = this.y = 0;
        this.wrapPending = false;
    }

    private void DisableAlternate(bool restore)
    {
        if (!this.alternateActive) return;
        this.lines = this.savedLines;
        this.lineWraps = this.savedLineWraps;
        this.savedLines = [];
        this.savedLineWraps = [];
        this.MarkAll();
        this.alternateActive = false;
        this.scrollOffset = Math.Min(this.savedScrollback, this.scrollback.Count);
        if (restore) this.RestoreCursor();
    }

    private void Reset()
    {
        for (var row = 0; row < this.Rows; row++) this.ReleaseLine(row);
        Array.Clear(this.lineWraps);
        this.MarkAll();
        this.ClearScrollback();
        this.graphemes.Clear();
        this.hyperlinks.Clear();
        this.lastHyperlink = null;
        this.lastHyperlinkId = 0;
        this.style = default;
        this.x = this.y = this.top = 0;
        this.bottom = this.Rows - 1;
        this.autoWrap = true;
        this.origin = this.insert = this.wrapPending = this.alternateActive = false;
        this.cursorVisible = true;
        this.joinNext = false;
        this.ApplicationCursor = this.ApplicationKeypad = this.BracketedPaste = false;
        Volatile.Write(ref this.mouseTracking, 0);
        Volatile.Write(ref this.sgrMouse, 0);
        Volatile.Write(ref this.urxvtMouse, 0);
        this.Protocols.Reset();
        this.Graphics.Clear(true);
    }

    private static CompactLine?[] ResizeLines(CompactLine?[] source, int oldRows, int rows, int oldColumns, int columns)
    {
        var result = new CompactLine?[rows];
        for (var index = 0; index < Math.Min(oldRows, rows); index++)
        {
            if (source[index] is { } line) result[index] = ResizeLine(line, columns);
        }

        return result;
    }

    internal static CompactLine ResizeLine(CompactLine line, int columns)
    {
        if (line.Cells.Length == columns) return line;
        var resized = new CompactLine(columns, line.Id);
        var copy = Math.Min(line.Cells.Length, columns);
        Array.Copy(line.Cells, resized.Cells, copy);
        if (line.Hyperlinks is { } links)
        {
            resized.Hyperlinks = new int[columns];
            Array.Copy(links, resized.Hyperlinks, copy);
        }
        if (columns < line.Cells.Length && resized.Cells[^1].Width == 2)
        {
            resized.Cells[^1] = default;
            if (resized.Hyperlinks is not null) resized.Hyperlinks[^1] = 0;
        }
        return resized;
    }

    private static TerminalLineWrap[] ResizeWraps(TerminalLineWrap[] source, int rows, bool columnsChanged)
    {
        var result = new TerminalLineWrap[rows];
        Array.Copy(source, result, Math.Min(source.Length, rows));
        if (columnsChanged) for (var index = 0; index < result.Length; index++) result[index] &= ~TerminalLineWrap.Padding;
        return result;
    }

    private static bool IsWide(char value)
        => value is >= '\u1100' and <= '\u115f' or >= '\u2e80' and <= '\ua4cf' or >= '\uac00' and <= '\ud7a3'
            or >= '\uf900' and <= '\ufaff' or >= '\ufe10' and <= '\ufe19' or >= '\ufe30' and <= '\ufe6f'
            or >= '\uff01' and <= '\uff60' or >= '\uffe0' and <= '\uffe6';
}
