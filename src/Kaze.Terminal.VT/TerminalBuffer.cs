namespace Kaze.Terminal.VT;

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

public readonly record struct TerminalColor(byte R, byte G, byte B)
{
    // Zero denotes an explicit RGB value; indexed colors retain their palette identity internally.
    private readonly ushort paletteIndex;

    internal int PaletteIndex => this.paletteIndex == 0 ? -1 : this.paletteIndex - 1;

    private TerminalColor(byte r, byte g, byte b, int index) : this(r, g, b)
        => this.paletteIndex = index is >= 0 and <= 255 ? (ushort)(index + 1) : (ushort)0;

    internal static TerminalColor Indexed(int index, TerminalColor color) => new(color.R, color.G, color.B, index);

    public bool Equals(TerminalColor other) => this.R == other.R && this.G == other.G && this.B == other.B;
    public override int GetHashCode() => HashCode.Combine(this.R, this.G, this.B);

    public static TerminalColor FromIndex(int index) => index < 16
        ? Ansi[index]
        : index < 232
            ? Indexed(index, new((byte)((index - 16) / 36 * 51), (byte)((index - 16) / 6 % 6 * 51), (byte)((index - 16) % 6 * 51)))
            : Indexed(index, new((byte)(8 + (index - 232) * 10), (byte)(8 + (index - 232) * 10), (byte)(8 + (index - 232) * 10)));

    // Most indexed colors can be reconstructed from their RGB without storing extra metadata in each cell.
    internal static int FindIndex(TerminalColor color)
    {
        for (var index = 0; index < Ansi.Length; index++) if (Ansi[index] == color) return index;
        if (color.R % 51 == 0 && color.G % 51 == 0 && color.B % 51 == 0)
            return 16 + color.R / 51 * 36 + color.G / 51 * 6 + color.B / 51;
        if (color.R == color.G && color.R == color.B && color.R is >= 8 and <= 238 && (color.R - 8) % 10 == 0)
            return 232 + (color.R - 8) / 10;
        return -1;
    }

    internal static TerminalColor Reconstruct(byte r, byte g, byte b, byte metadata)
    {
        var color = new TerminalColor(r, g, b);
        if (metadata == 1) return color;
        if (metadata > 1) return Indexed(metadata - 2, color);
        var index = FindIndex(color);
        return index < 0 ? color : Indexed(index, color);
    }

    public static readonly TerminalColor[] Ansi =
    [
        Indexed(0, new(0, 0, 0)), Indexed(1, new(205, 49, 49)), Indexed(2, new(13, 188, 121)), Indexed(3, new(229, 229, 16)),
        Indexed(4, new(36, 114, 200)), Indexed(5, new(188, 63, 188)), Indexed(6, new(17, 168, 178)), Indexed(7, new(229, 229, 229)),
        Indexed(8, new(102, 102, 102)), Indexed(9, new(241, 76, 76)), Indexed(10, new(35, 209, 139)), Indexed(11, new(245, 245, 67)),
        Indexed(12, new(59, 142, 234)), Indexed(13, new(180, 0, 158)), Indexed(14, new(41, 184, 219)), Indexed(15, new(255, 255, 255))
    ];
}

[Flags]
public enum TerminalAttributes
{
    None = 0, Bold = 1, Dim = 2, Italic = 4, Underline = 8, Inverse = 16,
    Hidden = 32, Strike = 64, Blink = 128, Overline = 256, Faint = Dim
}

public enum TerminalUnderlineStyle : byte
{
    None = 0,
    Single = 1,
    Double = 2,
    Curly = 3,
    Dotted = 4,
    Dashed = 5
}

public enum TerminalCursorStyle : byte
{
    Default = 0,
    BlinkingBlock = 1,
    SteadyBlock = 2,
    BlinkingUnderline = 3,
    SteadyUnderline = 4,
    BlinkingBar = 5,
    SteadyBar = 6
}

public readonly record struct TerminalStyle(
    TerminalColor? Foreground = null,
    TerminalColor? Background = null,
    TerminalAttributes Attributes = TerminalAttributes.None,
    TerminalUnderlineStyle UnderlineStyle = TerminalUnderlineStyle.None,
    TerminalColor? UnderlineColor = null)
{
    internal static bool SameColor(TerminalColor? left, TerminalColor? right)
        => left == right && left?.PaletteIndex == right?.PaletteIndex;

    internal static bool Same(TerminalStyle left, TerminalStyle right)
        => left == right && SameColor(left.Foreground, right.Foreground) && SameColor(left.Background, right.Background) && SameColor(left.UnderlineColor, right.UnderlineColor);

    internal static int ColorIdentity(TerminalColor? color) => color?.PaletteIndex ?? -1;
}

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
    private char charsetDesignate;
    private bool g0DecGraphics;
    private bool g1DecGraphics;
    private bool useG1;
    private bool csi;
    private bool inOsc;
    private bool oscEscape;
    private bool inApc;
    private bool apcEscape;
    private readonly StringBuilder apc = new(256);
    private bool inDcs;
    private bool dcsEscape;
    private readonly StringBuilder dcs = new(256);
    private bool wrapPending;
    private bool autoWrap = true;
    private bool origin;
    private bool insert;
    private bool alternateActive;
    private bool cursorVisible = true;
    private bool cursorBlinking = true;
    private TerminalCursorStyle cursorStyle = TerminalCursorStyle.Default;
    private int top;
    private int bottom;
    private bool leftRightMarginMode;
    private int leftMargin;
    private int rightMargin;
    private int savedX;
    private int savedY;
    private int savedScrollback;
    private int tabSize = 8;
    private bool[] tabStops = [];
    private int x;
    private int y;
    private int scrollOffset;
    private long scrollbackSequence;
    private int mouseTracking;
    private int sgrMouse;
    private int urxvtMouse;
    private int focusReporting;
    private int synchronizedOutput;
    private int graphemeClusterMode;
    private int themeReporting;
    private int modifyOtherKeys;
    private readonly List<TerminalKittyKeyboardFlags> mainKittyKeyboardStack = [];
    private readonly List<TerminalKittyKeyboardFlags> altKittyKeyboardStack = [];
    private bool joinNext;
    private string? lastGraphicText;
    private float cellWidth = 10;
    private float cellHeight = 20;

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
        this.rightMargin = this.Columns - 1;
        this.tabStops = CreateDefaultTabStops(this.Columns, this.tabSize);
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
    public bool CursorBlinking { get { lock (this.gate) return this.cursorBlinking; } }
    public TerminalCursorStyle CursorStyle { get { lock (this.gate) return this.cursorStyle; } }
    public bool ApplicationCursor { get; private set; }
    public bool ApplicationKeypad { get; private set; }
    public bool BracketedPaste { get; private set; }
    public bool FocusReporting => Volatile.Read(ref this.focusReporting) != 0;
    public bool SynchronizedOutput => Volatile.Read(ref this.synchronizedOutput) != 0;
    public bool GraphemeClusterMode => Volatile.Read(ref this.graphemeClusterMode) != 0;
    public bool ThemeReporting => Volatile.Read(ref this.themeReporting) != 0;
    public int ModifyOtherKeys => Volatile.Read(ref this.modifyOtherKeys);
    public TerminalKittyKeyboardFlags KittyKeyboardFlags
    {
        get
        {
            lock (this.gate)
            {
                var stack = this.alternateActive ? this.altKittyKeyboardStack : this.mainKittyKeyboardStack;
                return stack.Count > 0 ? stack[^1] : TerminalKittyKeyboardFlags.None;
            }
        }
    }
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

    public bool JumpToPreviousPrompt()
    {
        lock (this.gate)
        {
            var topAbsolute = this.scrollbackSequence - this.scrollOffset;
            var target = this.Protocols.ShellIntegration.FindPreviousPromptRow(topAbsolute);
            if (target is null) return false;
            var desiredOffset = (int)Math.Clamp(this.scrollbackSequence - target.Value, 0, this.scrollback.Count);
            if (desiredOffset == this.scrollOffset) return false;
            this.scrollOffset = desiredOffset;
            this.Touch();
            return true;
        }
    }

    public bool JumpToNextPrompt()
    {
        lock (this.gate)
        {
            var topAbsolute = this.scrollbackSequence - this.scrollOffset;
            var target = this.Protocols.ShellIntegration.FindNextPromptRow(topAbsolute);
            var desiredOffset = target is null
                ? 0
                : (int)Math.Clamp(this.scrollbackSequence - target.Value, 0, this.scrollback.Count);
            if (desiredOffset == this.scrollOffset) return false;
            this.scrollOffset = desiredOffset;
            this.Touch();
            return true;
        }
    }

    /// <summary>Returns the text and absolute row/column span of the most recent OSC 133 C..D command output block.</summary>
    public bool TryGetLastCommandOutput(out string text, out (int Column, long Row) start, out (int Column, long Row) end)
    {
        lock (this.gate)
        {
            text = string.Empty;
            start = default;
            end = default;
            var block = this.Protocols.ShellIntegration.FindLastOutputBlock();
            if (block?.OutputStartRow is not { } outStart) return false;
            var minRow = this.scrollbackSequence - this.scrollback.Count;
            var maxRow = this.scrollbackSequence + this.Rows - 1;
            var firstRow = Math.Max(outStart, minRow);
            var lastRow = block.OutputEndRow is { } outEnd
                ? Math.Min(outEnd, maxRow)
                : Math.Min(this.scrollbackSequence + this.y, maxRow);
            if (firstRow > lastRow) return false;
            var startCol = firstRow == outStart ? Math.Clamp(block.OutputStartColumn, 0, this.Columns) : 0;
            var endCol = block.OutputEndRow is { } endRow && lastRow == endRow
                ? Math.Clamp(block.OutputEndColumn, 0, this.Columns)
                : this.Columns;
            // If OSC 133;D fired at column 0 of the next line (the new prompt line), exclude that empty trailing prompt row.
            if (block.OutputEndRow is { } dRow && lastRow == dRow && endCol == 0 && lastRow > firstRow)
            {
                lastRow--;
                endCol = this.Columns;
            }
            var sb = new StringBuilder();
            for (var absRow = firstRow; absRow <= lastRow; absRow++)
            {
                var relRow = (int)(absRow - this.scrollbackSequence);
                if (absRow != firstRow)
                {
                    var prevRel = relRow - 1;
                    var prevWrap = prevRel < 0 ? this.scrollback.GetWrap(this.scrollback.Count + prevRel) : this.lineWraps[prevRel];
                    if ((prevWrap & TerminalLineWrap.Wrapped) == 0) sb.Append('\n');
                }
                var left = absRow == firstRow ? startCol : 0;
                var right = absRow == lastRow ? endCol : this.Columns;
                var curWrap = relRow < 0 ? this.scrollback.GetWrap(this.scrollback.Count + relRow) : this.lineWraps[relRow];
                var wrapped = absRow != lastRow && (curWrap & TerminalLineWrap.Wrapped) != 0;
                if (wrapped && (curWrap & TerminalLineWrap.Padding) != 0) right = Math.Min(right, this.Columns - 1);
                var lineBuilder = new StringBuilder();
                for (var col = left; col < Math.Min(right, this.Columns); col++)
                {
                    var cell = this.CellAt(col, relRow);
                    if (cell.Text is { Length: > 0 }) lineBuilder.Append(cell.Text);
                    else if (cell.Width != 0) lineBuilder.Append(' ');
                }
                sb.Append(wrapped ? lineBuilder.ToString() : lineBuilder.ToString().TrimEnd());
            }
            text = sb.ToString();
            start = (startCol, firstRow);
            end = (endCol, lastRow);
            return text.Length > 0;
        }
    }

    /// <summary>
    /// Computes the relative cursor delta (in character cells) to move the shell prompt cursor
    /// to the clicked viewport cell when OSC 133 marks the active command input region.
    /// </summary>
    public bool TryComputePromptClickDelta(int clickColumn, int clickRow, out int delta)
    {
        lock (this.gate)
        {
            delta = 0;
            if (this.alternateActive || this.scrollOffset != 0) return false;
            var block = this.Protocols.ShellIntegration.ActiveBlock;
            if (block is null || block.Completed || block.InputStartRow is not { } inputRow) return false;
            if (!this.Protocols.ShellIntegration.InCommandInput) return false;
            var absClickRow = this.scrollbackSequence + clickRow;
            var absCursorRow = this.scrollbackSequence + this.y;
            if (absClickRow < inputRow || (absClickRow == inputRow && clickColumn < block.InputStartColumn)) return false;
            if (absClickRow > absCursorRow) return false;
            // Compute linear cell index from (inputRow, inputStartColumn) to both click and cursor positions.
            var clickLinear = (int)((absClickRow - inputRow) * this.Columns + (clickColumn - block.InputStartColumn));
            var cursorLinear = (int)((absCursorRow - inputRow) * this.Columns + (this.x - block.InputStartColumn));
            if (clickLinear < 0 || cursorLinear < 0) return false;
            // Clamp clickLinear to the last non-empty cell on the clicked row so clicking past end-of-line stops at line end.
            var relClickRow = (int)(absClickRow - this.scrollbackSequence);
            if (relClickRow >= 0 && relClickRow < this.Rows && this.lines[relClickRow] is { } line)
            {
                var lineEnd = ContentEnd(line.Cells, this.Columns);
                var clampedCol = Math.Min(clickColumn, Math.Max(absClickRow == inputRow ? block.InputStartColumn : 0, lineEnd));
                clickLinear = (int)((absClickRow - inputRow) * this.Columns + (clampedCol - block.InputStartColumn));
            }
            delta = clickLinear - cursorLinear;
            return delta != 0;
        }
    }

    public void SetCellMetrics(float width, float height)
    {
        if (float.IsFinite(width) && width > 0) this.cellWidth = width;
        if (float.IsFinite(height) && height > 0) this.cellHeight = height;
        this.Graphics.SetCellSize(this.cellWidth, this.cellHeight);
    }

    public void ReportFocus(bool focused)
    {
        if (this.FocusReporting) this.Response?.Invoke(focused ? "\u001b[I" : "\u001b[O");
    }

    public void ReportTheme(bool dark)
    {
        if (this.ThemeReporting) this.Response?.Invoke(dark ? "\u001b[?997;1n" : "\u001b[?997;2n");
    }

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
            var packed = this.scrollback.GetCompactCell(this.scrollback.Count + row, column, out var linkId, out var ext);
            return this.Materialize(packed, linkId, ext);
        }
        if (this.lines[row] is not { } line) return new(string.Empty, default, 1);
        var cell = NormalizeCell(line.Cells, column);
        return this.Materialize(cell, cell.HasLink ? line.GetHyperlink(column) : 0, cell.HasExtendedStyle ? line.GetExtendedStyle(column) : default);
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
                    var targetExtended = snapshot.RowExtendedStyles(row);
                    if (absolute < 0)
                    {
                        for (var column = 0; column < this.Columns; column++)
                        {
                            target[column] = this.scrollback.GetCompactCell(scrollIndex, column, out var linkId, out var ext);
                            targetLinks[column] = linkId;
                            targetExtended[column] = ext;
                        }
                    }
                    else if (this.lines[absolute] is { } line)
                    {
                        var cells = line.Cells;
                        for (var column = 0; column < this.Columns; column++) target[column] = NormalizeCell(cells, column);
                        if (line.Hyperlinks is { } links) links.AsSpan(0, this.Columns).CopyTo(targetLinks);
                        else targetLinks.Clear();
                        if (line.ExtendedStyles is { } extStyles) extStyles.AsSpan(0, this.Columns).CopyTo(targetExtended);
                        else targetExtended.Clear();
                    }
                    else
                    {
                        target.Fill(CompactCell.Blank);
                        targetLinks.Clear();
                        targetExtended.Clear();
                    }
                    snapshot.SetRow(row, revision, rowId, absolute);
                }
            }
            snapshot.SetState(this.scrollbackSequence, this.scrollOffset, this.scrollback.Count, this.x, this.y, this.cursorVisible, this.cursorStyle, this.Protocols.CursorColorOverride);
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

    internal TerminalCell Materialize(CompactCell cell, int hyperlinkId, CompactExtendedStyle extendedStyle = default)
    {
        var link = hyperlinkId == 0 ? null : this.hyperlinks.Get(hyperlinkId);
        var style = cell.HasExtendedStyle
            ? cell.GetStyle(extendedStyle)
            : cell.Style;
        return new(this.ResolveText(cell), style, cell.Width, link);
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

            if (this.alternateActive)
            {
                this.wrapPending = false;
                this.lines = ResizeLines(this.lines, oldRows, rows, oldColumns, columns);
                this.lineWraps = ResizeWraps(this.lineWraps, rows, oldColumns != columns);
                if (oldColumns != columns || oldRows != rows)
                {
                    this.ReflowScreen(this.savedLines, this.savedLineWraps, oldColumns, columns, rows, this.savedX, this.savedY, false, this.savedScrollback,
                        out this.savedLines, out this.savedLineWraps, out this.savedX, out this.savedY, out _, out this.savedScrollback);
                }
            }
            else if (oldColumns != columns || oldRows != rows)
            {
                this.ReflowScreen(this.lines, this.lineWraps, oldColumns, columns, rows, this.x, this.y, this.wrapPending, this.scrollOffset,
                    out this.lines, out this.lineWraps, out this.x, out this.y, out this.wrapPending, out this.scrollOffset);
            }

            this.lineVersions = new int[rows];
            this.MarkAll();

            this.Columns = columns;
            this.Rows = rows;
            this.tabStops = CreateDefaultTabStops(columns, this.tabSize);
            this.leftMargin = Math.Min(this.leftMargin, columns - 1);
            this.rightMargin = this.leftRightMarginMode ? Math.Clamp(this.rightMargin, this.leftMargin, columns - 1) : columns - 1;
            this.x = Math.Min(this.x, columns - 1);
            this.y = Math.Min(this.y, rows - 1);
            this.top = Math.Min(this.top, rows - 1);
            this.bottom = oldBottom == oldRows - 1 ? rows - 1 : Math.Min(oldBottom, rows - 1);
            this.scrollOffset = Math.Min(this.scrollOffset, this.scrollback.Count);
        }
    }

    private void ReflowScreen(CompactLine?[] screen, TerminalLineWrap[] wraps, int oldColumns, int columns, int rows,
        int cursorX, int cursorY, bool pending, int offset, out CompactLine?[] nextScreen, out TerminalLineWrap[] nextWraps,
        out int nextX, out int nextY, out bool nextPending, out int nextOffset)
    {
        var history = this.scrollback.Count;
        var oldRows = screen.Length;
        var end = Math.Min(oldRows - 1, cursorY);
        foreach (var placement in this.Graphics.Placements)
            if (placement.Row >= 0) end = Math.Max(end, Math.Min(oldRows - 1, placement.Row + placement.Rows - 1));
        for (var row = oldRows - 1; row > end; row--)
            if (screen[row] is { } line && ReflowContentEnd(line, oldColumns) > 0) { end = row; break; }
        if (end < 0 && oldRows > 0) end = 0;
        var total = history + (oldRows == 0 ? 0 : end + 1);
        var rowPositions = new (int Row, int Column)[total];
        var output = new List<CompactLine?>(total);
        var outputWraps = new List<TerminalLineWrap>(total);
        var cursorPosition = (Row: 0, Column: 0);
        var cursorAfter = false;
        var requests = new Dictionary<int, List<int>>();
        var offsets = new Dictionary<(int Row, int Column), int>();
        var mapped = new Dictionary<(int Row, int Column), (int Row, int Column)>();
        var origin = this.scrollbackSequence - history;
        void Request(long? absolute, int column)
        {
            if (absolute is not { } value || value < origin || value >= origin + total) return;
            var row = (int)(value - origin);
            if (!requests.TryGetValue(row, out var columns)) requests[row] = columns = [];
            if (!columns.Contains(column)) columns.Add(column);
        }
        foreach (var block in this.Protocols.ShellIntegration.Blocks)
        {
            Request(block.PromptRow, block.PromptColumn);
            Request(block.InputStartRow, block.InputStartColumn);
            Request(block.OutputStartRow, block.OutputStartColumn);
            Request(block.OutputEndRow, block.OutputEndColumn);
        }

        CompactLine? Source(int index) => index < history ? this.scrollback.GetLine(index) : screen[index - history];
        TerminalLineWrap Wrap(int index) => index < history ? this.scrollback.GetWrap(index) : wraps[index - history];

        for (var first = 0; first < total;)
        {
            var last = first;
            while (last + 1 < total && (Wrap(last) & TerminalLineWrap.Wrapped) != 0) last++;
            var flat = new List<(CompactCell Cell, int Link, CompactExtendedStyle Extended)>();
            var starts = new int[last - first + 1];
            var groupCursor = -1;
            var firstLine = Source(first);
            var styledBlank = last == first && firstLine is { } blankLine && IsStyledBlank(blankLine, oldColumns);
            for (var physical = first; physical <= last; physical++)
            {
                var local = physical - first;
                starts[local] = flat.Count;
                var line = physical == first ? firstLine : Source(physical);
                var wrapped = physical < last;
                var physicalLimit = line is null ? 0 : wrapped ? (Wrap(physical) & TerminalLineWrap.Padding) != 0 ? oldColumns - 1 : oldColumns : ReflowContentEnd(line, oldColumns);
                var cursor = physical == history + cursorY && oldRows > 0;
                if (cursor && cursorX > physicalLimit && !styledBlank) physicalLimit = Math.Min(oldColumns, cursorX);
                if (requests.TryGetValue(physical, out var requested))
                    foreach (var column in requested) offsets[(physical, column)] = flat.Count;
                for (var column = 0; column < physicalLimit; column++)
                {
                    var cell = line is null ? CompactCell.Blank : NormalizeCell(line.Cells, column);
                    if (cell.Width == 0)
                    {
                        if (requests.TryGetValue(physical, out var trailingColumns) && trailingColumns.Contains(column) && flat.Count > 0) offsets[(physical, column)] = flat.Count - 1;
                        continue;
                    }
                    if (requests.TryGetValue(physical, out var requestedColumns) && requestedColumns.Contains(column)) offsets[(physical, column)] = flat.Count;
                    if (cursor && column == cursorX) groupCursor = flat.Count;
                    flat.Add((cell, cell.HasLink ? line!.GetHyperlink(column) : 0, cell.HasExtendedStyle ? line!.GetExtendedStyle(column) : default));
                }
                if (requests.TryGetValue(physical, out var remaining))
                    foreach (var column in remaining)
                        if (column >= physicalLimit) offsets[(physical, column)] = flat.Count;
                if (cursor && groupCursor < 0) groupCursor = flat.Count;
                if (cursor && pending && cursorX == oldColumns - 1)
                {
                    groupCursor = flat.Count;
                    cursorAfter = true;
                }
            }

            var outputStart = output.Count;
            var outputPositions = new List<int> { 0 };
            CompactLine? current = null;
            var col = 0;
            if (styledBlank)
            {
                var source = firstLine!;
                current = new CompactLine(columns, source.Id != 0 ? source.Id : this.nextRowId++);
                for (var column = 0; column < Math.Min(oldColumns, columns); column++)
                {
                    current.Cells[column] = source.Cells[column];
                    if (source.Cells[column].HasLink) current.SetHyperlink(column, source.GetHyperlink(column));
                    if (source.Cells[column].HasExtendedStyle) current.SetExtendedStyle(column, source.GetExtendedStyle(column));
                }
                if (columns > oldColumns && ReflowContentEnd(source, oldColumns) == oldColumns)
                {
                    var cell = source.Cells[oldColumns - 1];
                    for (var column = oldColumns; column < columns; column++)
                    {
                        current.Cells[column] = cell;
                        if (cell.HasLink) current.SetHyperlink(column, source.GetHyperlink(oldColumns - 1));
                        if (cell.HasExtendedStyle) current.SetExtendedStyle(column, source.GetExtendedStyle(oldColumns - 1));
                    }
                }
            }
            else
            {
                var firstId = firstLine?.Id ?? 0;
                for (var index = 0; index < flat.Count; index++)
                {
                    var entry = flat[index];
                    var width = Math.Max(1, entry.Cell.Width);
                    if (width == 2 && col == columns - 1 || col == columns)
                    {
                        output.Add(current);
                        outputWraps.Add(TerminalLineWrap.Wrapped | (width == 2 && col == columns - 1 ? TerminalLineWrap.Padding : TerminalLineWrap.None));
                        outputPositions.Add(index);
                        current = null;
                        col = 0;
                    }
                    if (current is null) current = new CompactLine(columns, firstId != 0 ? firstId : this.nextRowId++);
                    firstId = 0;
                    current.Cells[col] = entry.Cell;
                    if (entry.Link != 0) current.SetHyperlink(col, entry.Link);
                    if (!entry.Extended.IsDefault) current.SetExtendedStyle(col, entry.Extended);
                    if (width == 2)
                    {
                        var style = entry.Cell.GetStyle(entry.Extended);
                        current.Cells[col + 1] = CompactCell.Empty(in style, 0);
                        if (entry.Cell.HasExtendedStyle) current.SetExtendedStyle(col + 1, entry.Extended);
                    }
                    col += width;
                }
            }
            if (current is not null || flat.Count == 0 || styledBlank)
            {
                output.Add(current);
                outputWraps.Add(TerminalLineWrap.None);
            }

            (int Row, int Column) Position(int index)
            {
                var low = 0;
                var high = outputPositions.Count - 1;
                while (low < high)
                {
                    var middle = (low + high + 1) / 2;
                    if (outputPositions[middle] <= index) low = middle;
                    else high = middle - 1;
                }
                var position = low;
                var start = outputPositions[position];
                var column = 0;
                for (var value = start; value < index; value++) column += Math.Max(1, flat[value].Cell.Width);
                return (outputStart + position, column);
            }
            for (var physical = first; physical <= last; physical++)
            {
                rowPositions[physical] = Position(starts[physical - first]);
                if (requests.TryGetValue(physical, out var requested))
                    foreach (var column in requested)
                    {
                        if (styledBlank) mapped[(physical, column)] = (outputStart, Math.Min(column, columns - 1));
                        else mapped[(physical, column)] = Position(offsets[(physical, column)]);
                    }
            }
            if (groupCursor >= 0) cursorPosition = Position(groupCursor);
            if (styledBlank && groupCursor >= 0) cursorPosition = (outputStart, cursorX);
            first = last + 1;
        }

        var anchor = offset > 0 && history > 0 ? Math.Clamp(history - offset, 0, total - 1) : history;
        var split = history < total ? rowPositions[history].Row : output.Count;
        if (oldRows > 0 && cursorY < oldRows && cursorPosition.Row >= split + rows) split = cursorPosition.Row - rows + 1;
        split = Math.Clamp(split, 0, output.Count);
        nextScreen = new CompactLine?[rows];
        nextWraps = new TerminalLineWrap[rows];
        var available = Math.Min(rows, output.Count - split);
        for (var row = 0; row < available; row++)
        {
            nextScreen[row] = output[split + row];
            nextWraps[row] = outputWraps[split + row];
        }
        var replacement = CreateScrollback(this.CurrentMode, this.scrollback.Limit, columns);
        var limit = replacement.Limit < 0 && this.CurrentMode == TerminalScrollbackMode.RingBuffer ? 0 : replacement.Limit;
        var retained = limit < 0 ? split : Math.Min(split, limit);
        for (var row = split - retained; row < split; row++) replacement.Add(output[row], outputWraps[row]);
        if (oldColumns != columns) this.linePool.Clear();
        this.scrollback = replacement;
        nextX = Math.Clamp(cursorPosition.Column, 0, columns - 1);
        nextY = Math.Clamp(cursorPosition.Row - split, 0, rows - 1);
        nextPending = (pending && cursorAfter || cursorPosition.Column == columns) && this.autoWrap;
        if (offset > 0 && history > 0 && anchor < rowPositions.Length)
            nextOffset = Math.Clamp(split - rowPositions[anchor].Row, 0, retained);
        else nextOffset = 0;
        var shifted = split - history;
        this.Graphics.Reflow(row => row >= -history && row < total - history ? rowPositions[history + row].Row - split : row - shifted);
        this.Protocols.ShellIntegration.Reflow((absolute, column) =>
        {
            if (absolute < origin || absolute >= origin + total) return (absolute + shifted, column);
            var physical = (int)(absolute - origin);
            var position = mapped.GetValueOrDefault((physical, column), rowPositions[physical]);
            return (origin + position.Row, position.Column);
        });
        this.scrollbackSequence += shifted;
        this.Protocols.ShellIntegration.Prune(this.scrollbackSequence - replacement.Count);
    }

    private static bool IsStyledBlank(CompactLine line, int columns)
    {
        var styled = false;
        for (var column = 0; column < columns; column++)
        {
            var cell = line.Cells[column];
            if (cell.Code != 0) return false;
            styled |= (cell.Flags & ~CompactCell.WidthMask) != 0 || cell.Attributes != 0 || !line.GetExtendedStyle(column).IsDefault || line.GetHyperlink(column) != 0;
        }
        return styled;
    }

    private static int ReflowContentEnd(CompactLine line, int columns)
    {
        for (var column = columns - 1; column >= 0; column--)
        {
            var cell = line.Cells[column];
            if (cell.Code != 0 || (cell.Flags & ~CompactCell.WidthMask) != 0 || cell.Attributes != 0 || line.GetHyperlink(column) != 0 || !line.GetExtendedStyle(column).IsDefault) return column + 1;
        }
        return 0;
    }

    public void Write(ReadOnlySpan<byte> bytes) => this.WriteCore(bytes, false);

    internal void WriteScalar(ReadOnlySpan<byte> bytes) => this.WriteCore(bytes, true);

    private void WriteCore(ReadOnlySpan<byte> bytes, bool scalar)
    {
        if (bytes.IsEmpty) return;
        var changed = false;
        var notify = false;
        lock (this.gate)
        {
            var wasSynced = this.synchronizedOutput != 0;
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
            // DEC 2026: suppress redraw notifications while synchronized output is active; notify when leaving sync mode or normal writes.
            notify = changed && (this.synchronizedOutput == 0 || wasSynced && this.synchronizedOutput == 0);
        }
        if (notify) this.Changed?.Invoke();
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

    private bool ActiveDecGraphics => this.useG1 ? this.g1DecGraphics : this.g0DecGraphics;

    private TerminalVtMode? Mode => this.inApc || this.inOsc || this.inDcs ? TerminalVtMode.String : this.csi ? TerminalVtMode.Csi : this.escape || this.charsetDesignate != '\0' ? null : TerminalVtMode.Ground;

    private int ProcessBytes(ReadOnlySpan<byte> data)
    {
        var length = data.Length;
        while (!data.IsEmpty)
        {
            if (data[0] >= 0x80) return length - data.Length;
            var mode = this.Mode;
            if (mode is null || mode == TerminalVtMode.String && (this.oscEscape || this.apcEscape || this.dcsEscape) || mode == TerminalVtMode.Ground && (this.insert || this.joinNext || this.ActiveDecGraphics || this.leftRightMarginMode))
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
            else if (this.inOsc) AppendAscii(this.osc, run, this.OscLimit(run));
            else if (this.inDcs) AppendAscii(this.dcs, run, 4_194_304);
            else AppendAscii(this.apc, run, 16_384);
            data = data[end..];
        }
        return length;
    }

    private int OscLimit(ReadOnlySpan<byte> incoming)
        => this.osc.Length >= 5
            ? (this.osc[0] == '1' && this.osc[1] == '3' && this.osc[2] == '3' && this.osc[3] == '7' && this.osc[4] == ';' ? 4_194_304 : 4096)
            : (this.osc.Length == 0 && incoming.Length >= 5 && incoming[0] == (byte)'1' && incoming[1] == (byte)'3' && incoming[2] == (byte)'3' && incoming[3] == (byte)'7' && incoming[4] == (byte)';' ? 4_194_304 : 4096);

    private int OscLimit(ReadOnlySpan<char> incoming)
        => this.osc.Length >= 5
            ? (this.osc[0] == '1' && this.osc[1] == '3' && this.osc[2] == '3' && this.osc[3] == '7' && this.osc[4] == ';' ? 4_194_304 : 4096)
            : (this.osc.Length == 0 && incoming.Length >= 5 && incoming[0] == '1' && incoming[1] == '3' && incoming[2] == '3' && incoming[3] == '7' && incoming[4] == ';' ? 4_194_304 : 4096);

    private int OscLimit()
        => this.osc.Length >= 5 && this.osc[0] == '1' && this.osc[1] == '3' && this.osc[2] == '3' && this.osc[3] == '7' && this.osc[4] == ';' ? 4_194_304 : 4096;

    private void ProcessChars(ReadOnlySpan<char> data)
    {
        while (!data.IsEmpty)
        {
            var mode = this.Mode;
            if (mode is null || mode == TerminalVtMode.String && (this.oscEscape || this.apcEscape || this.dcsEscape) || mode == TerminalVtMode.Ground && (this.insert || this.joinNext || this.ActiveDecGraphics || this.leftRightMarginMode))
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
            else if (this.inOsc) AppendChars(this.osc, run, this.OscLimit(run));
            else if (this.inDcs) AppendChars(this.dcs, run, 4_194_304);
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
            var extStyle = CompactExtendedStyle.FromStyle(in this.style);
            var cells = line.Cells;
            if (count >= 16 && data[..count].IndexOfAnyExcept(data[0]) < 0)
            {
                cells.AsSpan(this.x, count).Fill(CompactCell.FromAscii(data[0], in this.style, hasLink));
                line.FillHyperlink(this.x, count, linkId);
                line.FillExtendedStyle(this.x, count, extStyle);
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
            line.FillExtendedStyle(this.x, count, extStyle);
            this.lastGraphicText = Characters[data[count - 1]];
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
            var extStyle = CompactExtendedStyle.FromStyle(in this.style);
            var cells = line.Cells;
            if (count >= 16 && data[..count].IndexOfAnyExcept(data[0]) < 0)
            {
                cells.AsSpan(this.x, count).Fill(CompactCell.FromAscii((byte)data[0], in this.style, hasLink));
                line.FillHyperlink(this.x, count, linkId);
                line.FillExtendedStyle(this.x, count, extStyle);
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
            line.FillExtendedStyle(this.x, count, extStyle);
            this.lastGraphicText = Characters[data[count - 1]];
            this.AdvanceAscii(count);
            data = data[count..];
        }
    }

    private void WriteUnicode(ReadOnlySpan<char> data)
    {
        var linkId = this.CurrentHyperlinkId();
        var hasLink = linkId != 0;
        var extStyle = CompactExtendedStyle.FromStyle(in this.style);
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
            if (!extStyle.IsDefault || line.ExtendedStyles is not null) line.SetExtendedStyle(this.x, extStyle);
            if (wide)
            {
                cells[this.x + 1] = trailing;
                if (line.Hyperlinks is not null) line.SetHyperlink(this.x + 1, 0);
                if (line.ExtendedStyles is not null) line.SetExtendedStyle(this.x + 1, default);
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
        if (this.inDcs)
        {
            if (value == '\a' || value == '\\' && this.dcsEscape)
            {
                this.ExecuteDcs();
                this.inDcs = this.dcsEscape = false;
                this.dcs.Clear();
                return;
            }
            if (this.dcsEscape) this.dcs.Append('\u001b');
            this.dcsEscape = value == '\u001b';
            if (!this.dcsEscape && this.dcs.Length < 4_194_304) this.dcs.Append(value);
            return;
        }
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
                this.ExecuteOsc(value == '\a' ? "\a" : "\u001b\\");
                this.inOsc = false;
                this.oscEscape = false;
                return;
            }

            if (this.oscEscape) this.osc.Append('\u001b');
            this.oscEscape = value == '\u001b';
            if (!this.oscEscape && this.osc.Length < this.OscLimit()) this.osc.Append(value);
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

        if (this.charsetDesignate != '\0')
        {
            var slot = this.charsetDesignate;
            this.charsetDesignate = '\0';
            var dec = value == '0';
            if (slot == '(') this.g0DecGraphics = dec;
            else if (slot == ')') this.g1DecGraphics = dec;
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
                case 'P': this.inDcs = true; this.dcs.Clear(); return;
                case '7': this.SaveCursor(); return;
                case '8': this.RestoreCursor(); return;
                case 'D': this.LineFeed(); return;
                case 'E': this.x = this.LeftEdge; this.LineFeed(); return;
                case 'H': this.SetTabStop(this.x); return;
                case 'M': this.ReverseIndex(); return;
                case 'c': this.Reset(); return;
                case '=': this.ApplicationKeypad = true; return;
                case '>': this.ApplicationKeypad = false; return;
                case '(' or ')' or '*' or '+': this.charsetDesignate = value; return;
            }

            return;
        }

        switch (value)
        {
            case '\u001b': this.escape = true; return;
            case '\a': this.Protocols.Ring(); return;
            case '\b': this.x = Math.Max(this.LeftEdge, this.x - 1); this.wrapPending = false; return;
            case '\t': this.x = this.NextTabStop(this.x); return;
            case '\r': this.x = this.LeftEdge; this.wrapPending = false; return;
            case '\n' or '\v' or '\f': this.LineFeed(); return;
            case '\x0e': this.useG1 = true; return;
            case '\x0f': this.useG1 = false; return;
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
                    var originalStyle = line.GetStyle(index);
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
                    var originalStyle = line.GetStyle(index);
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
                        var originalStyle = line.GetStyle(index);
                        cells[index] = CompactCell.FromGrapheme(this.graphemes.Intern(existing + value), in originalStyle, original.Width, original.HasLink);
                        return;
                    }
                }
            }
        }

        if (this.ActiveDecGraphics && value is >= '_' and <= '~')
            value = TerminalVtHelpers.MapDecSpecialGraphics(value);

        var width = IsWide(value) ? 2 : 1;
        var leftEdge = this.LeftEdge;
        var rightEdge = this.RightEdge;
        if (this.wrapPending && this.autoWrap)
        {
            this.x = leftEdge;
            this.LineFeed(TerminalLineWrap.Wrapped);
        }

        if (width == 2 && this.x == rightEdge)
        {
            if (this.autoWrap)
            {
                this.x = leftEdge;
                this.LineFeed(TerminalLineWrap.Wrapped | TerminalLineWrap.Padding);
            }
            else return;
        }

        this.wrapPending = false;
        var targetLine = this.Line(this.y);
        var targetCells = targetLine.Cells;
        var extStyle = CompactExtendedStyle.FromStyle(in this.style);
        if (this.insert)
        {
            var limit = rightEdge + 1;
            if (this.x < limit)
            {
                var shift = Math.Min(width, limit - this.x);
                var tail = limit - this.x - shift;
                if (tail > 0)
                {
                    Array.Copy(targetCells, this.x, targetCells, this.x + shift, tail);
                    if (targetLine.Hyperlinks is { } links) Array.Copy(links, this.x, links, this.x + shift, tail);
                    if (targetLine.ExtendedStyles is { } exts) Array.Copy(exts, this.x, exts, this.x + shift, tail);
                }
                Array.Clear(targetCells, this.x, shift);
                if (targetLine.Hyperlinks is { } clearLinks) Array.Clear(clearLinks, this.x, shift);
                if (targetLine.ExtendedStyles is { } clearExts) Array.Clear(clearExts, this.x, shift);
            }
        }

        var currentLinkId = this.CurrentHyperlinkId();
        targetCells[this.x] = CompactCell.FromCodepoint(value, in this.style, width, currentLinkId != 0);
        targetLine.SetHyperlink(this.x, currentLinkId);
        targetLine.SetExtendedStyle(this.x, extStyle);
        this.lastGraphicText = value < Characters.Length ? Characters[value] : value.ToString();
        if (width == 2 && this.x + 1 <= rightEdge)
        {
            targetCells[this.x + 1] = CompactCell.Empty(in this.style, 0);
            targetLine.SetHyperlink(this.x + 1, 0);
            targetLine.SetExtendedStyle(this.x + 1, default);
        }
        if (this.x + width > rightEdge)
        {
            this.x = rightEdge;
            this.wrapPending = this.autoWrap;
        }
        else this.x += width;
    }

    private int LeftEdge => this.leftRightMarginMode ? this.leftMargin : 0;
    private int RightEdge => this.leftRightMarginMode ? this.rightMargin : this.Columns - 1;

    private static bool[] CreateDefaultTabStops(int columns, int tabSize)
    {
        var stops = new bool[columns];
        for (var col = tabSize; col < columns; col += tabSize) stops[col] = true;
        return stops;
    }

    private void SetTabStop(int column)
    {
        if ((uint)column < (uint)this.tabStops.Length) this.tabStops[column] = true;
    }

    private int NextTabStop(int column)
    {
        var right = this.RightEdge;
        for (var next = column + 1; next <= right && next < this.tabStops.Length; next++)
            if (this.tabStops[next]) return next;
        return right;
    }

    private int PreviousTabStop(int column)
    {
        var left = this.LeftEdge;
        for (var prev = column - 1; prev >= left && prev >= 0; prev--)
            if (this.tabStops[prev]) return prev;
        return left;
    }

    private void ClearTabStops(int mode)
    {
        if (mode == 0)
        {
            if ((uint)this.x < (uint)this.tabStops.Length) this.tabStops[this.x] = false;
        }
        else if (mode == 3)
        {
            Array.Clear(this.tabStops);
        }
    }

    private void ExecuteCsi(char command)
    {
        var seqLength = this.sequence.Length;
        var prefix = seqLength > 0 && this.sequence[0] is '?' or '>' or '<' or '=' ? this.sequence[0] : '\0';
        var paramEnd = seqLength;
        var intermediate = '\0';
        while (paramEnd > (prefix != '\0' ? 1 : 0) && this.sequence[paramEnd - 1] is >= ' ' and <= '/')
        {
            intermediate = this.sequence[paramEnd - 1];
            paramEnd--;
        }

        // Fast path for SGR (CSI ... m) supporting both ';' and ':' subparameters with zero heap allocation.
        if (prefix == '\0' && intermediate == '\0' && command == 'm')
        {
            Span<char> raw = stackalloc char[paramEnd];
            this.sequence.CopyTo(0, raw, paramEnd);
            this.SetStyle(raw);
            return;
        }

        Span<int> storage = stackalloc int[257];
        var count = 0;
        var start = prefix != '\0' ? 1 : 0;
        for (var index = start; index <= paramEnd; index++)
        {
            if (index < paramEnd && this.sequence[index] != ';') continue;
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
        var hasParams = paramEnd > (prefix != '\0' ? 1 : 0);
        var first = count > 0 ? values[0] : 0;
        var second = count > 1 ? values[1] : 0;
        int Value(int index = 0, int fallback = 1) => (index == 0 ? first : second) > 0 ? (index == 0 ? first : second) : fallback;

        // Kitty Keyboard Protocol: CSI > flags u (push), CSI < count u (pop), CSI ? u (query), CSI = flags ; mode u (set)
        if (command == 'u' && intermediate == '\0' && prefix is '>' or '<' or '?' or '=')
        {
            this.HandleKittyKeyboard(prefix, values, hasParams);
            return;
        }

        // Secondary DA (DA2): CSI > c
        if (prefix == '>' && intermediate == '\0' && command == 'c' && (!hasParams || first == 0))
        {
            this.Response?.Invoke("\u001b[>65;500;1c");
            return;
        }

        // XTVERSION: CSI > q
        if (prefix == '>' && intermediate == '\0' && command == 'q' && (!hasParams || first == 0))
        {
            this.Response?.Invoke($"\u001bP>|{TerminalVtHelpers.TerminalName} {TerminalVtHelpers.TerminalVersion}\u001b\\");
            return;
        }

        // modifyOtherKeys: CSI > 4 ; m m  /  CSI > 4 m (reset)
        if (prefix == '>' && intermediate == '\0' && command == 'm')
        {
            if (count >= 1 && values[0] == 4)
            {
                var level = count >= 2 ? Math.Clamp(values[1], 0, 2) : 0;
                Volatile.Write(ref this.modifyOtherKeys, level);
            }
            else if (!hasParams)
            {
                Volatile.Write(ref this.modifyOtherKeys, 0);
            }
            return;
        }

        // Query modifyOtherKeys: CSI ? 4 m
        if (prefix == '?' && intermediate == '\0' && command == 'm' && count >= 1 && values[0] == 4)
        {
            this.Response?.Invoke($"\u001b[>4;{Volatile.Read(ref this.modifyOtherKeys)}m");
            return;
        }

        // DECRQM (Request Mode): CSI ? Ps $ p  or  CSI Ps $ p
        if (intermediate == '$' && command == 'p' && count >= 1)
        {
            var mode = values[0];
            var status = prefix == '?' ? this.QueryDecPrivateMode(mode) : this.QueryAnsiMode(mode);
            this.Response?.Invoke(prefix == '?' ? $"\u001b[?{mode};{status}$y" : $"\u001b[{mode};{status}$y");
            return;
        }

        // DEC Rectangular Area Operations: DECFRA (CSI Pc;Pt;Pl;Pb;Pr $ x), DECERA (CSI Pt;Pl;Pb;Pr $ z), DECCRA (CSI Pts;Pls;Pbs;Prs;Pps;Ptd;Pld;Ppd $ v)
        if (prefix == '\0' && intermediate == '$' && command is 'x' or 'z' or 'v')
        {
            this.HandleRectangularOperation(command, values);
            return;
        }

        // DECSCUSR (Set Cursor Style): CSI Ps SP q
        if (prefix == '\0' && intermediate == ' ' && command == 'q')
        {
            var styleCode = hasParams ? first : 0;
            if (styleCode is >= 0 and <= 6)
            {
                this.cursorStyle = (TerminalCursorStyle)styleCode;
                this.cursorBlinking = styleCode is 0 or 1 or 3 or 5;
            }
            return;
        }

        // Color scheme query (DEC 2031 companion): CSI ? 996 n
        if (prefix == '?' && intermediate == '\0' && command == 'n' && count >= 1 && values[0] == 996)
        {
            var dark = this.Protocols.PaletteProvider?.Invoke().DarkTheme ?? true;
            this.Response?.Invoke(dark ? "\u001b[?997;1n" : "\u001b[?997;2n");
            return;
        }

        if (prefix == '?')
        {
            if (command is 'h' or 'l')
            {
                var enabled = command == 'h';
                foreach (var mode in values)
                {
                    switch (mode)
                    {
                        case 1: this.ApplicationCursor = enabled; break;
                        case 6: this.origin = enabled; this.x = this.LeftEdge; this.y = enabled ? this.top : 0; break;
                        case 7: this.autoWrap = enabled; break;
                        case 12: this.cursorBlinking = enabled; break;
                        case 25: this.cursorVisible = enabled; break;
                        case 47 or 1047 or 1049:
                            if (enabled) this.EnableAlternate(mode == 1049);
                            else this.DisableAlternate(mode == 1049);
                            break;
                        case 69:
                            this.leftRightMarginMode = enabled;
                            if (!enabled) { this.leftMargin = 0; this.rightMargin = this.Columns - 1; }
                            break;
                        case 1004:
                            Volatile.Write(ref this.focusReporting, enabled ? 1 : 0);
                            break;
                        case 1048: if (enabled) this.SaveCursor(); else this.RestoreCursor(); break;
                        case 2004: this.BracketedPaste = enabled; break;
                        case 2026:
                            Volatile.Write(ref this.synchronizedOutput, enabled ? 1 : 0);
                            break;
                        case 2027:
                            Volatile.Write(ref this.graphemeClusterMode, enabled ? 1 : 0);
                            break;
                        case 2031:
                            Volatile.Write(ref this.themeReporting, enabled ? 1 : 0);
                            break;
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
            }

            return;
        }

        if (prefix != '\0' || intermediate != '\0') return;

        // Styling and queries must not cancel delayed wrapping at the right margin.
        if (command is 'A' or 'B' or 'C' or 'D' or 'E' or 'F' or 'G' or '`' or 'd' or 'H' or 'f'
            or 'I' or 'Z' or 'J' or 'K' or 'L' or 'M' or 'P' or '@' or 'X' or 'S' or 'T' or 'r' or 's' or 'u')
            this.wrapPending = false;
        // Repeat preceding graphic character (REP): CSI Ps b
        if (command == 'b' && this.lastGraphicText is { Length: > 0 } repeated)
        {
            var repeatCount = Math.Clamp(Value(), 1, this.Columns * this.Rows);
            this.csi = false;
            this.sequence.Clear();
            for (var r = 0; r < repeatCount; r++)
                foreach (var ch in repeated) this.Process(ch);
            return;
        }

        switch (command)
        {
            case 'A': this.y = Math.Max(this.origin ? this.top : 0, this.y - Value()); break;
            case 'B': this.y = Math.Min(this.origin ? this.bottom : this.Rows - 1, this.y + Value()); break;
            case 'C': this.x = Math.Min(this.RightEdge, this.x + Value()); break;
            case 'D': this.x = Math.Max(this.LeftEdge, this.x - Value()); break;
            case 'E': this.x = this.LeftEdge; this.y = Math.Min(this.origin ? this.bottom : this.Rows - 1, this.y + Value()); break;
            case 'F': this.x = this.LeftEdge; this.y = Math.Max(this.origin ? this.top : 0, this.y - Value()); break;
            case 'G' or '`': this.x = Math.Clamp(Value() - 1 + (this.origin && this.leftRightMarginMode ? this.leftMargin : 0), this.origin ? this.LeftEdge : 0, this.origin ? this.RightEdge : this.Columns - 1); break;
            case 'd': this.y = Math.Clamp(Value() - 1 + (this.origin ? this.top : 0), this.origin ? this.top : 0, this.origin ? this.bottom : this.Rows - 1); break;
            case 'H' or 'f':
                this.y = Math.Clamp(Value() - 1 + (this.origin ? this.top : 0), this.origin ? this.top : 0, this.origin ? this.bottom : this.Rows - 1);
                this.x = Math.Clamp(Value(1) - 1 + (this.origin && this.leftRightMarginMode ? this.leftMargin : 0), this.origin ? this.LeftEdge : 0, this.origin ? this.RightEdge : this.Columns - 1);
                break;
            case 'I':
                for (var i = 0; i < Value(); i++) this.x = this.NextTabStop(this.x);
                break;
            case 'Z':
                for (var i = 0; i < Value(); i++) this.x = this.PreviousTabStop(this.x);
                break;
            case 'g':
                this.ClearTabStops(hasParams ? first : 0);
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
                this.x = this.LeftEdge;
                this.y = this.origin ? this.top : 0;
                break;
            case 's':
                if (this.leftRightMarginMode)
                {
                    var left = Math.Clamp(Value() - 1, 0, this.Columns - 1);
                    var right = Math.Clamp(Value(1, this.Columns) - 1, left, this.Columns - 1);
                    if (left < right)
                    {
                        this.leftMargin = left;
                        this.rightMargin = right;
                        this.x = this.origin ? this.leftMargin : 0;
                        this.y = this.origin ? this.top : 0;
                    }
                }
                else this.SaveCursor();
                break;
            case 'u': this.RestoreCursor(); break;
            case 't': this.HandleXtWinOps(values); break;
            case 'h' when values.Contains(4): this.insert = true; break;
            case 'l' when values.Contains(4): this.insert = false; break;
            case 'n' when values.Contains(6): this.Response?.Invoke($"\u001b[{(this.origin ? this.y - this.top : this.y) + 1};{this.x + 1}R"); break;
            case 'n' when values.Contains(5): this.Response?.Invoke("\u001b[0n"); break;
            case 'c' when !hasParams || first == 0: this.Response?.Invoke("\u001b[?65;1;4;6;18;22c"); break;
        }
    }

    private void HandleKittyKeyboard(char prefix, ReadOnlySpan<int> values, bool hasParams)
    {
        var stack = this.alternateActive ? this.altKittyKeyboardStack : this.mainKittyKeyboardStack;
        switch (prefix)
        {
            case '?':
                var current = stack.Count > 0 ? (int)stack[^1] : 0;
                this.Response?.Invoke($"\u001b[?{current}u");
                break;
            case '>':
                var pushFlags = (TerminalKittyKeyboardFlags)(hasParams && values.Length > 0 ? values[0] & 0x1f : 0);
                if (stack.Count >= 32) stack.RemoveAt(0);
                stack.Add(pushFlags);
                break;
            case '<':
                var popCount = hasParams && values.Length > 0 && values[0] > 0 ? values[0] : 1;
                while (popCount-- > 0 && stack.Count > 0) stack.RemoveAt(stack.Count - 1);
                break;
            case '=':
                var setFlags = (TerminalKittyKeyboardFlags)(hasParams && values.Length > 0 ? values[0] & 0x1f : 0);
                var mode = values.Length >= 2 ? values[1] : 1;
                var existing = stack.Count > 0 ? stack[^1] : TerminalKittyKeyboardFlags.None;
                var next = mode switch
                {
                    2 => existing | setFlags,
                    3 => existing & ~setFlags,
                    _ => setFlags
                };
                if (stack.Count == 0) stack.Add(next);
                else stack[^1] = next;
                break;
        }
    }

    private int QueryDecPrivateMode(int mode) => mode switch
    {
        1 => this.ApplicationCursor ? 1 : 2,
        6 => this.origin ? 1 : 2,
        7 => this.autoWrap ? 1 : 2,
        12 => this.cursorBlinking ? 1 : 2,
        25 => this.cursorVisible ? 1 : 2,
        47 or 1047 or 1049 => this.alternateActive ? 1 : 2,
        69 => this.leftRightMarginMode ? 1 : 2,
        9 => (Volatile.Read(ref this.mouseTracking) & 1) != 0 ? 1 : 2,
        1000 => (Volatile.Read(ref this.mouseTracking) & 2) != 0 ? 1 : 2,
        1002 => (Volatile.Read(ref this.mouseTracking) & 4) != 0 ? 1 : 2,
        1003 => (Volatile.Read(ref this.mouseTracking) & 8) != 0 ? 1 : 2,
        1004 => this.FocusReporting ? 1 : 2,
        1006 => this.SgrMouse ? 1 : 2,
        1015 => this.UrxvtMouse ? 1 : 2,
        2004 => this.BracketedPaste ? 1 : 2,
        2026 => this.SynchronizedOutput ? 1 : 2,
        2027 => this.GraphemeClusterMode ? 1 : 2,
        2031 => this.ThemeReporting ? 1 : 2,
        _ => 0
    };

    private int QueryAnsiMode(int mode) => mode switch
    {
        4 => this.insert ? 1 : 2,
        _ => 0
    };

    private void HandleXtWinOps(ReadOnlySpan<int> values)
    {
        if (values.Length == 0) return;
        switch (values[0])
        {
            case 14: // Text area size in pixels: CSI 4 ; height ; width t
                var pxH = Math.Max(1, (int)MathF.Round(this.Rows * this.cellHeight));
                var pxW = Math.Max(1, (int)MathF.Round(this.Columns * this.cellWidth));
                this.Response?.Invoke($"\u001b[4;{pxH};{pxW}t");
                break;
            case 16: // Character cell size in pixels: CSI 6 ; height ; width t
                this.Response?.Invoke($"\u001b[6;{Math.Max(1, (int)MathF.Round(this.cellHeight))};{Math.Max(1, (int)MathF.Round(this.cellWidth))}t");
                break;
            case 18: // Text area size in characters: CSI 8 ; rows ; cols t
                this.Response?.Invoke($"\u001b[8;{this.Rows};{this.Columns}t");
                break;
        }
    }

    private void SetStyle(ReadOnlySpan<char> raw)
    {
        if (raw.IsEmpty) { this.style = default; return; }
        // Fast path when there are no ':' subparameters (zero allocations)
        if (raw.IndexOf(':') < 0)
        {
            Span<int> values = stackalloc int[64];
            var count = 0;
            var start = 0;
            for (var i = 0; i <= raw.Length; i++)
            {
                if (i < raw.Length && raw[i] != ';') continue;
                var val = 0;
                for (var d = start; d < i; d++)
                {
                    var ch = raw[d];
                    if (ch is < '0' or > '9') { val = 0; break; }
                    if (val < int.MaxValue / 10 || val == int.MaxValue / 10 && ch - '0' <= 7) val = val * 10 + (ch - '0');
                    else { val = 0; break; }
                }
                if (count < values.Length) values[count++] = val;
                start = i + 1;
            }
            for (var index = 0; index < count; index++)
            {
                var value = values[index];
                if (value == 0) this.style = default;
                else if (value == 1) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Bold };
                else if (value == 2) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Dim };
                else if (value == 3) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Italic };
                else if (value == 4) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Underline, UnderlineStyle = TerminalUnderlineStyle.Single };
                else if (value is 5 or 6) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Blink };
                else if (value == 7) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Inverse };
                else if (value == 8) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Hidden };
                else if (value == 9) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Strike };
                else if (value == 21) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Underline, UnderlineStyle = TerminalUnderlineStyle.Double };
                else if (value == 22) this.style = this.style with { Attributes = this.style.Attributes & ~(TerminalAttributes.Bold | TerminalAttributes.Dim) };
                else if (value == 23) this.style = this.style with { Attributes = this.style.Attributes & ~TerminalAttributes.Italic };
                else if (value == 24) this.style = this.style with { Attributes = this.style.Attributes & ~TerminalAttributes.Underline, UnderlineStyle = TerminalUnderlineStyle.None };
                else if (value == 25) this.style = this.style with { Attributes = this.style.Attributes & ~TerminalAttributes.Blink };
                else if (value == 27) this.style = this.style with { Attributes = this.style.Attributes & ~TerminalAttributes.Inverse };
                else if (value == 28) this.style = this.style with { Attributes = this.style.Attributes & ~TerminalAttributes.Hidden };
                else if (value == 29) this.style = this.style with { Attributes = this.style.Attributes & ~TerminalAttributes.Strike };
                else if (value == 53) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Overline };
                else if (value == 55) this.style = this.style with { Attributes = this.style.Attributes & ~TerminalAttributes.Overline };
                else if (value is 38 or 48 or 58)
                {
                    TerminalColor? color = null;
                    if (index + 2 < count && values[index + 1] == 5 && values[index + 2] is >= 0 and <= 255)
                    {
                        color = this.ResolveIndexedColor(values[index + 2]);
                        index += 2;
                    }
                    else if (index + 4 < count && values[index + 1] == 2
                        && values[index + 2] is >= 0 and <= 255 && values[index + 3] is >= 0 and <= 255 && values[index + 4] is >= 0 and <= 255)
                    {
                        color = new((byte)values[index + 2], (byte)values[index + 3], (byte)values[index + 4]);
                        index += 4;
                    }
                    this.ApplyExtendedColor(value, color);
                }
                else if (value == 39) this.style = this.style with { Foreground = null };
                else if (value == 49) this.style = this.style with { Background = null };
                else if (value == 59) this.style = this.style with { UnderlineColor = null };
                else if (value is >= 30 and <= 37 || value is >= 90 and <= 97) this.style = this.style with { Foreground = this.ResolveIndexedColor(value < 38 ? value - 30 : value - 90 + 8) };
                else if (value is >= 40 and <= 47 || value is >= 100 and <= 107) this.style = this.style with { Background = this.ResolveIndexedColor(value < 48 ? value - 40 : value - 100 + 8) };
            }
            return;
        }

        var segments = raw.ToString().Split(';');
        for (var index = 0; index < segments.Length; index++)
        {
            var segment = segments[index];
            if (segment.Length == 0) { this.style = default; continue; }

            var colon = segment.IndexOf(':');
            if (colon >= 0)
            {
                this.ApplyColonStyle(segment);
                continue;
            }

            if (!int.TryParse(segment, out var value)) value = 0;
            if (value == 0) this.style = default;
            else if (value == 1) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Bold };
            else if (value == 2) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Dim };
            else if (value == 3) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Italic };
            else if (value == 4) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Underline, UnderlineStyle = TerminalUnderlineStyle.Single };
            else if (value is 5 or 6) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Blink };
            else if (value == 7) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Inverse };
            else if (value == 8) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Hidden };
            else if (value == 9) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Strike };
            else if (value == 21) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Underline, UnderlineStyle = TerminalUnderlineStyle.Double };
            else if (value == 22) this.style = this.style with { Attributes = this.style.Attributes & ~(TerminalAttributes.Bold | TerminalAttributes.Dim) };
            else if (value == 23) this.style = this.style with { Attributes = this.style.Attributes & ~TerminalAttributes.Italic };
            else if (value == 24) this.style = this.style with { Attributes = this.style.Attributes & ~TerminalAttributes.Underline, UnderlineStyle = TerminalUnderlineStyle.None };
            else if (value == 25) this.style = this.style with { Attributes = this.style.Attributes & ~TerminalAttributes.Blink };
            else if (value == 27) this.style = this.style with { Attributes = this.style.Attributes & ~TerminalAttributes.Inverse };
            else if (value == 28) this.style = this.style with { Attributes = this.style.Attributes & ~TerminalAttributes.Hidden };
            else if (value == 29) this.style = this.style with { Attributes = this.style.Attributes & ~TerminalAttributes.Strike };
            else if (value == 53) this.style = this.style with { Attributes = this.style.Attributes | TerminalAttributes.Overline };
            else if (value == 55) this.style = this.style with { Attributes = this.style.Attributes & ~TerminalAttributes.Overline };
            else if (value is 38 or 48 or 58)
            {
                TerminalColor? color = null;
                if (index + 2 < segments.Length && int.TryParse(segments[index + 1], out var kind))
                {
                    if (kind == 5 && int.TryParse(segments[index + 2], out var paletteIdx) && paletteIdx is >= 0 and <= 255)
                    {
                        color = this.ResolveIndexedColor(paletteIdx);
                        index += 2;
                    }
                    else if (kind == 2 && index + 4 < segments.Length
                        && int.TryParse(segments[index + 2], out var r) && r is >= 0 and <= 255
                        && int.TryParse(segments[index + 3], out var g) && g is >= 0 and <= 255
                        && int.TryParse(segments[index + 4], out var b) && b is >= 0 and <= 255)
                    {
                        color = new((byte)r, (byte)g, (byte)b);
                        index += 4;
                    }
                }
                this.ApplyExtendedColor(value, color);
            }
            else if (value == 39) this.style = this.style with { Foreground = null };
            else if (value == 49) this.style = this.style with { Background = null };
            else if (value == 59) this.style = this.style with { UnderlineColor = null };
            else if (value is >= 30 and <= 37 || value is >= 90 and <= 97) this.style = this.style with { Foreground = this.ResolveIndexedColor(value < 38 ? value - 30 : value - 90 + 8) };
            else if (value is >= 40 and <= 47 || value is >= 100 and <= 107) this.style = this.style with { Background = this.ResolveIndexedColor(value < 48 ? value - 40 : value - 100 + 8) };
        }
    }

    private void ApplyColonStyle(string segment)
    {
        var parts = segment.Split(':');
        if (!int.TryParse(parts[0], out var code)) return;
        if (code == 4)
        {
            var sub = parts.Length > 1 && int.TryParse(parts[1], out var parsed) ? parsed : 1;
            var underlineStyle = sub switch
            {
                0 => TerminalUnderlineStyle.None,
                1 => TerminalUnderlineStyle.Single,
                2 => TerminalUnderlineStyle.Double,
                3 => TerminalUnderlineStyle.Curly,
                4 => TerminalUnderlineStyle.Dotted,
                5 => TerminalUnderlineStyle.Dashed,
                _ => TerminalUnderlineStyle.Single
            };
            var attrs = underlineStyle == TerminalUnderlineStyle.None
                ? this.style.Attributes & ~TerminalAttributes.Underline
                : this.style.Attributes | TerminalAttributes.Underline;
            this.style = this.style with { Attributes = attrs, UnderlineStyle = underlineStyle };
            return;
        }
        if (code is 38 or 48 or 58 && parts.Length >= 3 && int.TryParse(parts[1], out var kind))
        {
            TerminalColor? color = null;
            if (kind == 5 && int.TryParse(parts[2], out var idx) && idx is >= 0 and <= 255)
            {
                color = this.ResolveIndexedColor(idx);
            }
            else if (kind == 2)
            {
                // ITU T.416 allows either 38:2:CS:R:G:B (6+ parts) or 38:2:R:G:B (5 parts)
                var offset = parts.Length >= 6 ? 3 : 2;
                if (parts.Length >= offset + 3
                    && int.TryParse(parts[offset], out var r) && r is >= 0 and <= 255
                    && int.TryParse(parts[offset + 1], out var g) && g is >= 0 and <= 255
                    && int.TryParse(parts[offset + 2], out var b) && b is >= 0 and <= 255)
                {
                    color = new((byte)r, (byte)g, (byte)b);
                }
            }
            this.ApplyExtendedColor(code, color);
        }
    }

    private void ApplyExtendedColor(int code, TerminalColor? color)
    {
        if (code == 38) this.style = this.style with { Foreground = color };
        else if (code == 48) this.style = this.style with { Background = color };
        else if (code == 58) this.style = this.style with { UnderlineColor = color };
    }

    private TerminalColor ResolveIndexedColor(int index)
        => this.Protocols.TryGetPaletteOverride(index, out var overridden) ? TerminalColor.Indexed(index, overridden) : TerminalColor.FromIndex(index);

    private static int RectParam(ReadOnlySpan<int> values, int index, int fallback)
        => index < values.Length && values[index] > 0 ? values[index] : fallback;

    private void HandleRectangularOperation(char command, ReadOnlySpan<int> values)
    {
        var baseTop = this.origin ? this.top : 0;
        var baseBottom = this.origin ? this.bottom : this.Rows - 1;
        var baseLeft = this.origin ? this.LeftEdge : 0;
        var baseRight = this.origin ? this.RightEdge : this.Columns - 1;

        if (command == 'x') // DECFRA: CSI Pc ; Pt ; Pl ; Pb ; Pr $ x
        {
            var fillCode = values.Length > 0 ? values[0] : 32;
            if (fillCode is < 32 or > 126 && fillCode is < 160 or > 255) return;
            var fillChar = (char)fillCode;
            var pt = Math.Clamp(baseTop + RectParam(values, 1, 1) - 1, baseTop, baseBottom);
            var pl = Math.Clamp(baseLeft + RectParam(values, 2, 1) - 1, baseLeft, baseRight);
            var pb = Math.Clamp(baseTop + RectParam(values, 3, baseBottom - baseTop + 1) - 1, baseTop, baseBottom);
            var pr = Math.Clamp(baseLeft + RectParam(values, 4, baseRight - baseLeft + 1) - 1, baseLeft, baseRight);
            if (pt > pb || pl > pr) return;
            var ext = CompactExtendedStyle.FromStyle(in this.style);
            for (var r = pt; r <= pb; r++)
            {
                var line = this.Line(r);
                for (var c = pl; c <= pr; c++)
                {
                    line.Cells[c] = CompactCell.FromCodepoint(fillChar, in this.style, 1, false);
                    line.SetHyperlink(c, 0);
                    line.SetExtendedStyle(c, ext);
                }
            }
            return;
        }

        if (command == 'z') // DECERA: CSI Pt ; Pl ; Pb ; Pr $ z
        {
            var pt = Math.Clamp(baseTop + RectParam(values, 0, 1) - 1, baseTop, baseBottom);
            var pl = Math.Clamp(baseLeft + RectParam(values, 1, 1) - 1, baseLeft, baseRight);
            var pb = Math.Clamp(baseTop + RectParam(values, 2, baseBottom - baseTop + 1) - 1, baseTop, baseBottom);
            var pr = Math.Clamp(baseLeft + RectParam(values, 3, baseRight - baseLeft + 1) - 1, baseLeft, baseRight);
            if (pt > pb || pl > pr) return;
            for (var r = pt; r <= pb; r++)
            {
                var line = this.Line(r);
                for (var c = pl; c <= pr; c++)
                {
                    line.Cells[c] = CompactCell.Empty(in this.style, 1);
                    line.SetHyperlink(c, 0);
                    line.SetExtendedStyle(c, default);
                }
            }
            return;
        }

        if (command == 'v') // DECCRA: CSI Pts ; Pls ; Pbs ; Prs ; Pps ; Ptd ; Pld ; Ppd $ v
        {
            var pts = Math.Clamp(baseTop + RectParam(values, 0, 1) - 1, baseTop, baseBottom);
            var pls = Math.Clamp(baseLeft + RectParam(values, 1, 1) - 1, baseLeft, baseRight);
            var pbs = Math.Clamp(baseTop + RectParam(values, 2, baseBottom - baseTop + 1) - 1, baseTop, baseBottom);
            var prs = Math.Clamp(baseLeft + RectParam(values, 3, baseRight - baseLeft + 1) - 1, baseLeft, baseRight);
            var ptd = Math.Clamp(baseTop + RectParam(values, 5, 1) - 1, baseTop, baseBottom);
            var pld = Math.Clamp(baseLeft + RectParam(values, 6, 1) - 1, baseLeft, baseRight);
            if (pts > pbs || pls > prs) return;
            var rectH = pbs - pts + 1;
            var rectW = prs - pls + 1;
            var copied = new (CompactCell Cell, int Link, CompactExtendedStyle Ext)[rectH * rectW];
            for (var r = 0; r < rectH; r++)
            {
                var srcLine = this.lines[pts + r];
                for (var c = 0; c < rectW; c++)
                {
                    if (srcLine is null) copied[r * rectW + c] = default;
                    else copied[r * rectW + c] = (srcLine.Cells[pls + c], srcLine.GetHyperlink(pls + c), srcLine.GetExtendedStyle(pls + c));
                }
            }
            for (var r = 0; r < rectH && ptd + r <= baseBottom; r++)
            {
                var dstLine = this.Line(ptd + r);
                for (var c = 0; c < rectW && pld + c <= baseRight; c++)
                {
                    var item = copied[r * rectW + c];
                    dstLine.Cells[pld + c] = item.Cell;
                    dstLine.SetHyperlink(pld + c, item.Link);
                    dstLine.SetExtendedStyle(pld + c, item.Ext);
                }
            }
        }
    }

    private void HandleDecrqss(string query)
    {
        switch (query)
        {
            case " q": // DECSCUSR
                this.Response?.Invoke($"\u001bP1$r{(int)this.cursorStyle} q\u001b\\");
                break;
            case "r": // DECSTBM
                this.Response?.Invoke($"\u001bP1$r{this.top + 1};{this.bottom + 1}r\u001b\\");
                break;
            case "s": // DECSLRM
                this.Response?.Invoke($"\u001bP1$r{this.leftMargin + 1};{this.rightMargin + 1}s\u001b\\");
                break;
            case "m": // SGR
                this.Response?.Invoke($"\u001bP1$r{this.FormatCurrentSgr()}m\u001b\\");
                break;
            default:
                this.Response?.Invoke("\u001bP0$r\u001b\\");
                break;
        }
    }

    private string FormatCurrentSgr()
    {
        var sb = new StringBuilder("0");
        var attrs = this.style.Attributes;
        if ((attrs & TerminalAttributes.Bold) != 0) sb.Append(";1");
        if ((attrs & TerminalAttributes.Dim) != 0) sb.Append(";2");
        if ((attrs & TerminalAttributes.Italic) != 0) sb.Append(";3");
        if ((attrs & TerminalAttributes.Underline) != 0) sb.Append(";4");
        if ((attrs & TerminalAttributes.Blink) != 0) sb.Append(";5");
        if ((attrs & TerminalAttributes.Inverse) != 0) sb.Append(";7");
        if ((attrs & TerminalAttributes.Hidden) != 0) sb.Append(";8");
        if ((attrs & TerminalAttributes.Strike) != 0) sb.Append(";9");
        if ((attrs & TerminalAttributes.Overline) != 0) sb.Append(";53");
        if (this.style.Foreground is { } fg) sb.Append($";38;2;{fg.R};{fg.G};{fg.B}");
        if (this.style.Background is { } bg) sb.Append($";48;2;{bg.R};{bg.G};{bg.B}");
        return sb.ToString();
    }

    private void ExecuteDcs()
    {
        if (this.dcs.Length == 0) return;
        var payload = this.dcs.ToString();
        if (payload.StartsWith("+q", StringComparison.Ordinal))
        {
            TerminalVtHelpers.HandleXtgettcap(payload[2..], value => this.Response?.Invoke(value));
            return;
        }
        // DECRQSS (Request Status String): DCS $ q Pt ST
        if (payload.StartsWith("$q", StringComparison.Ordinal))
        {
            this.HandleDecrqss(payload[2..]);
            return;
        }
        // Sixel image: DCS [P1;P2;P3] q ... ST
        var qIndex = payload.IndexOf('q');
        if (qIndex >= 0 && IsSixelHeader(payload.AsSpan(0, qIndex)))
        {
            if (TerminalSixelDecoder.TryDecode(payload, out var width, out var height, out var pixels))
                this.Graphics.AddImagePlacement(width, height, pixels, this.x, this.y);
        }
    }

    private static bool IsSixelHeader(ReadOnlySpan<char> header)
    {
        for (var i = 0; i < header.Length; i++)
            if (header[i] is not (>= '0' and <= '9' or ';')) return false;
        return true;
    }

    private void ExecuteOsc(string terminator = "\u001b\\")
    {
        var separator = 0;
        while (separator < this.osc.Length && this.osc[separator] != ';') separator++;
        if (separator == 0) return;
        var code = 0;
        var valid = true;
        for (var index = 0; index < separator; index++)
        {
            var value = this.osc[index];
            if (value is < '0' or > '9' || code > int.MaxValue / 10) { valid = false; break; }
            code = code * 10 + value - '0';
        }
        if (separator == this.osc.Length)
        {
            if (valid) this.Protocols.Handle(this.osc.ToString(), terminator, this.scrollbackSequence + this.y, this.x);
            return;
        }
        if (valid && code is 0 or 2) this.Title = this.osc.ToString(separator + 1, this.osc.Length - separator - 1);
        else if (valid && code == 1337)
        {
            var data = this.osc.ToString(separator + 1, this.osc.Length - separator - 1);
            if (TerminalVtHelpers.TryParseITerm2Image(data, out var rawBytes, out var cols, out var rows)
                && this.Graphics.TryDecodePng(rawBytes, out var width, out var height, out var pixels))
            {
                this.Graphics.AddImagePlacement(width, height, pixels, this.x, this.y, cols, rows);
            }
        }
        else this.Protocols.Handle(this.osc.ToString(), terminator, this.scrollbackSequence + this.y, this.x);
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
        if (this.leftRightMarginMode && (this.leftMargin > 0 || this.rightMargin < this.Columns - 1))
        {
            var left = this.leftMargin;
            var width = this.rightMargin - left + 1;
            var blank = CompactCell.Empty(in this.style, 1);
            for (var row = top; row < bottom; row++)
            {
                var dest = this.Line(row);
                var src = this.lines[row + 1];
                if (src is not null)
                {
                    Array.Copy(src.Cells, left, dest.Cells, left, width);
                    if (src.Hyperlinks is { } sl) { dest.Hyperlinks ??= new int[this.Columns]; Array.Copy(sl, left, dest.Hyperlinks, left, width); }
                    else if (dest.Hyperlinks is not null) Array.Clear(dest.Hyperlinks, left, width);
                    if (src.ExtendedStyles is { } se) { dest.ExtendedStyles ??= new CompactExtendedStyle[this.Columns]; Array.Copy(se, left, dest.ExtendedStyles, left, width); }
                    else if (dest.ExtendedStyles is not null) Array.Clear(dest.ExtendedStyles, left, width);
                }
                else
                {
                    dest.Cells.AsSpan(left, width).Fill(blank);
                    dest.FillHyperlink(left, width, 0);
                    dest.FillExtendedStyle(left, width, default);
                }
            }
            var last = this.Line(bottom);
            last.Cells.AsSpan(left, width).Fill(blank);
            last.FillHyperlink(left, width, 0);
            last.FillExtendedStyle(left, width, default);
            return;
        }

        if (record && top == 0 && bottom == this.Rows - 1 && !this.alternateActive)
        {
            this.scrollbackSequence++;
            this.Recycle(this.scrollback.Add(this.lines[top], this.lineWraps[top]));
            this.Protocols.ShellIntegration.Prune(this.scrollbackSequence - this.scrollback.Count);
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
        if (this.leftRightMarginMode && (this.leftMargin > 0 || this.rightMargin < this.Columns - 1))
        {
            var left = this.leftMargin;
            var width = this.rightMargin - left + 1;
            var blank = CompactCell.Empty(in this.style, 1);
            for (var row = bottom; row > top; row--)
            {
                var dest = this.Line(row);
                var src = this.lines[row - 1];
                if (src is not null)
                {
                    Array.Copy(src.Cells, left, dest.Cells, left, width);
                    if (src.Hyperlinks is { } sl) { dest.Hyperlinks ??= new int[this.Columns]; Array.Copy(sl, left, dest.Hyperlinks, left, width); }
                    else if (dest.Hyperlinks is not null) Array.Clear(dest.Hyperlinks, left, width);
                    if (src.ExtendedStyles is { } se) { dest.ExtendedStyles ??= new CompactExtendedStyle[this.Columns]; Array.Copy(se, left, dest.ExtendedStyles, left, width); }
                    else if (dest.ExtendedStyles is not null) Array.Clear(dest.ExtendedStyles, left, width);
                }
                else
                {
                    dest.Cells.AsSpan(left, width).Fill(blank);
                    dest.FillHyperlink(left, width, 0);
                    dest.FillExtendedStyle(left, width, default);
                }
            }
            var first = this.Line(top);
            first.Cells.AsSpan(left, width).Fill(blank);
            first.FillHyperlink(left, width, 0);
            first.FillExtendedStyle(left, width, default);
            return;
        }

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
        var right = this.RightEdge + 1;
        if (this.x < this.LeftEdge || this.x >= right) return;
        var line = this.Line(this.y);
        var cells = line.Cells;
        count = Math.Min(count, right - this.x);
        var tail = right - this.x - count;
        if (tail > 0)
        {
            Array.Copy(cells, this.x, cells, this.x + count, tail);
            if (line.Hyperlinks is { } links) Array.Copy(links, this.x, links, this.x + count, tail);
            if (line.ExtendedStyles is { } exts) Array.Copy(exts, this.x, exts, this.x + count, tail);
        }
        Array.Clear(cells, this.x, count);
        if (line.Hyperlinks is { } cl) Array.Clear(cl, this.x, count);
        if (line.ExtendedStyles is { } ce) Array.Clear(ce, this.x, count);
    }

    private void DeleteCells(int count)
    {
        var right = this.RightEdge + 1;
        if (this.x < this.LeftEdge || this.x >= right) return;
        var line = this.Line(this.y);
        var cells = line.Cells;
        count = Math.Min(count, right - this.x);
        var tail = right - this.x - count;
        if (tail > 0)
        {
            Array.Copy(cells, this.x + count, cells, this.x, tail);
            if (line.Hyperlinks is { } links) Array.Copy(links, this.x + count, links, this.x, tail);
            if (line.ExtendedStyles is { } exts) Array.Copy(exts, this.x + count, exts, this.x, tail);
        }
        Array.Clear(cells, right - count, count);
        if (line.Hyperlinks is { } cl) Array.Clear(cl, right - count, count);
        if (line.ExtendedStyles is { } ce) Array.Clear(ce, right - count, count);
    }

    private void EraseCells(int start, int count)
    {
        var line = this.Line(this.y);
        var cells = line.Cells;
        var blank = CompactCell.Empty(in this.style, 1);
        var extStyle = CompactExtendedStyle.FromStyle(in this.style);
        var end = Math.Min(this.Columns, start + count);
        for (var index = start; index < end; index++) cells[index] = blank;
        line.FillHyperlink(start, Math.Max(0, end - start), 0);
        line.FillExtendedStyle(start, Math.Max(0, end - start), extStyle);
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
        this.leftRightMarginMode = false;
        this.leftMargin = 0;
        this.rightMargin = this.Columns - 1;
        this.tabStops = CreateDefaultTabStops(this.Columns, this.tabSize);
        this.charsetDesignate = '\0';
        this.g0DecGraphics = this.g1DecGraphics = this.useG1 = false;
        this.inDcs = this.dcsEscape = false;
        this.dcs.Clear();
        this.autoWrap = true;
        this.origin = this.insert = this.wrapPending = this.alternateActive = false;
        this.cursorVisible = true;
        this.cursorBlinking = true;
        this.cursorStyle = TerminalCursorStyle.Default;
        this.joinNext = false;
        this.ApplicationCursor = this.ApplicationKeypad = this.BracketedPaste = false;
        Volatile.Write(ref this.mouseTracking, 0);
        Volatile.Write(ref this.sgrMouse, 0);
        Volatile.Write(ref this.urxvtMouse, 0);
        Volatile.Write(ref this.focusReporting, 0);
        Volatile.Write(ref this.synchronizedOutput, 0);
        Volatile.Write(ref this.graphemeClusterMode, 0);
        Volatile.Write(ref this.themeReporting, 0);
        Volatile.Write(ref this.modifyOtherKeys, 0);
        this.mainKittyKeyboardStack.Clear();
        this.altKittyKeyboardStack.Clear();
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
        if (line.ExtendedStyles is { } extStyles)
        {
            resized.ExtendedStyles = new CompactExtendedStyle[columns];
            Array.Copy(extStyles, resized.ExtendedStyles, copy);
        }
        if (columns < line.Cells.Length && resized.Cells[^1].Width == 2)
        {
            resized.Cells[^1] = default;
            if (resized.Hyperlinks is not null) resized.Hyperlinks[^1] = 0;
            if (resized.ExtendedStyles is not null) resized.ExtendedStyles[^1] = default;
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
