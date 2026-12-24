namespace Kaze.Terminal.VT;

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
    private ITerminalScrollback scrollback;
    private TerminalCell[]?[] lines;
    private TerminalCell[]?[] savedLines = [];
    private TerminalLineWrap[] lineWraps;
    private TerminalLineWrap[] savedLineWraps = [];
    private TerminalStyle style;
    private TerminalStyle savedStyle;
    private string sequence = string.Empty;
    private string osc = string.Empty;
    private bool escape;
    private bool csi;
    private bool inOsc;
    private bool oscEscape;
    private bool inApc;
    private bool apcEscape;
    private string apc = string.Empty;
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

    public TerminalBuffer(int columns, int rows, int scrollbackLimit) : this(columns, rows, scrollbackLimit, TerminalScrollbackMode.RingBuffer) { }

    public TerminalBuffer(int columns = 80, int rows = 24, int scrollbackLimit = 10_000, TerminalScrollbackMode scrollbackMode = TerminalScrollbackMode.RingBuffer)
    {
        this.Columns = Math.Clamp(columns, 2, 1000);
        this.Rows = Math.Clamp(rows, 1, 1000);
        this.scrollback = CreateScrollback(scrollbackMode, scrollbackLimit, this.Columns);
        this.SyncGraphicsHistory();
        this.lines = new TerminalCell[]?[this.Rows];
        this.lineWraps = new TerminalLineWrap[this.Rows];
        this.bottom = this.Rows - 1;
        this.Protocols.Response += value => this.Response?.Invoke(value);
        this.Graphics.Response += value => this.Response?.Invoke(value);
        this.Graphics.Changed += () => this.Changed?.Invoke();
        this.Graphics.CursorMoveBy += (columns, rows) =>
        {
            this.x += Math.Min(columns, this.Columns - 1 - this.x);
            this.wrapPending = false;
            for (var index = 0; index < rows; index++) this.LineFeed();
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
            return this.GetCellAt(column, row - this.scrollOffset);
        }
    }

    public TerminalCell GetCellAt(int column, int row)
    {
        lock (this.gate)
        {
            if (column < 0 || column >= this.Columns || row < -this.scrollback.Count || row >= this.Rows)
            {
                return default;
            }

            if (row < 0) return this.scrollback.GetCell(this.scrollback.Count + row, column);
            return this.lines[row] is { } line ? Cell(line, column) : new(string.Empty, default, 1);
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

    internal static TerminalCell Cell(TerminalCell[] line, int column) => Cell(line[column], column > 0 && line[column - 1].Width == 2);

    internal static TerminalCell Cell(TerminalCell cell, bool previousWide)
    {
        return cell.Width == 0 && !previousWide
            ? new(string.Empty, cell.Style, 1) : cell;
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
            this.scrollOffset = (int)Math.Clamp((long)this.scrollOffset + delta, 0, this.scrollback.Count);
        }
    }

    public void ScrollTo(int offset)
    {
        lock (this.gate) this.scrollOffset = Math.Clamp(offset, 0, this.scrollback.Count);
    }

    public void SetScrollbackLimit(int limit)
    {
        lock (this.gate)
        {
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
        this.scrollback.Clear();
        this.scrollOffset = this.savedScrollback = 0;
        this.Graphics.ClearHistory();
    }

    public void Clear()
    {
        lock (this.gate)
        {
            Array.Clear(this.lines);
            Array.Clear(this.lineWraps);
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

            var oldColumns = this.Columns;
            var oldRows = this.Rows;
            var oldBottom = this.bottom;
            this.lines = ResizeLines(this.lines, oldRows, rows, oldColumns, columns);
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

    public void Write(ReadOnlySpan<byte> bytes)
    {
        var chars = new char[Encoding.UTF8.GetMaxCharCount(bytes.Length) + 2];
        int count;
        lock (this.gate)
        {
            count = this.decoder.GetChars(bytes, chars, false);
            for (var index = 0; index < count; index++)
            {
                this.Process(chars[index]);
            }
        }

        if (count > 0)
        {
            this.Changed?.Invoke();
        }
    }

    public void Write(string text) => this.Write(Encoding.UTF8.GetBytes(text));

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
                    var cell = this.GetCell(column, row);
                    if (cell.Text is { Length: > 0 }) builder.Append(cell.Text);
                    else if (cell.Width != 0) builder.Append(' ');
                }
            }

            return builder.ToString();
        }
    }

    private void Process(char value)
    {
        if (this.inApc)
        {
            if (value == '\a' || value == '\\' && this.apcEscape)
            {
                if (this.apc.StartsWith('G')) this.Graphics.Command(this.apc[1..], this.x, this.y);
                this.inApc = this.apcEscape = false; this.apc = string.Empty;
                return;
            }
            if (this.apcEscape) this.apc += '\u001b';
            this.apcEscape = value == '\u001b';
            if (!this.apcEscape && this.apc.Length < 16_384) this.apc += value;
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

            if (this.oscEscape) this.osc += '\u001b';
            this.oscEscape = value == '\u001b';
            if (!this.oscEscape && this.osc.Length < 4096) this.osc += value;
            return;
        }

        if (this.csi)
        {
            if (value is >= '@' and <= '~')
            {
                this.ExecuteCsi(value);
                this.csi = false;
                this.sequence = string.Empty;
            }
            else if (value is >= ' ' and <= '?' && this.sequence.Length < 256)
            {
                this.sequence += value;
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
                case '[': this.csi = true; this.sequence = string.Empty; return;
                case ']': this.inOsc = true; this.osc = string.Empty; return;
                case '_': this.inApc = true; this.apc = string.Empty; return;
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
                var position = this.wrapPending ? this.x : this.x - 1;
                var index = line[position].Width == 0 ? position - 1 : position;
                var text = index >= 0 ? line[index].Text : null;
                if (text is { Length: 1 } && char.IsHighSurrogate(text[0]))
                {
                    var wide = char.ConvertToUtf32(text[0], value) is >= 0x1f300 and <= 0x1faff or >= 0x20000 and <= 0x3fffd;
                    var original = line[index];
                    if (wide && index == this.Columns - 1)
                    {
                        if (!this.autoWrap) { line[index] = default; return; }
                        line[index] = default;
                        this.x = 0;
                        this.LineFeed(TerminalLineWrap.Wrapped | TerminalLineWrap.Padding);
                        line = this.Line(this.y);
                        index = 0;
                    }
                    line[index] = original with { Text = text + value, Width = wide ? 2 : 1 };
                    if (wide && index + 1 < this.Columns && (line[index + 1].Text is not { Length: > 0 } || index == 0 && this.x == 0))
                    {
                        line[index + 1] = new(string.Empty, this.style, 0);
                        if (index == 0 && this.x == 0 || index + 1 == this.x) this.x = Math.Min(this.Columns - 1, index + 2);
                    }
                    if (wide && index + 2 >= this.Columns) this.wrapPending = this.autoWrap;
                }
            }

            return;
        }

        if (char.GetUnicodeCategory(value) is System.Globalization.UnicodeCategory.NonSpacingMark
            or System.Globalization.UnicodeCategory.SpacingCombiningMark
            or System.Globalization.UnicodeCategory.EnclosingMark)
        {
            if (this.x > 0 || this.wrapPending)
            {
                var line = this.Line(this.y);
                var position = this.wrapPending ? this.x : this.x - 1;
                var index = line[position].Width == 0 ? position - 1 : position;
                if (index >= 0 && line[index].Text is { Length: > 0 })
                {
                    line[index] = line[index] with { Text = line[index].Text + value };
                }
            }

            return;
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
        var cells = this.Line(this.y);
        if (this.insert)
        {
            Array.Copy(cells, this.x, cells, Math.Min(this.Columns - 1, this.x + width), this.Columns - this.x - width);
            Array.Clear(cells, this.x, width);
        }

        cells[this.x] = new(value.ToString(), this.style, width, this.Protocols.Hyperlink);
        if (width == 2) cells[this.x + 1] = new(string.Empty, this.style, 0);
        if (this.x + width >= this.Columns)
        {
            this.x = this.Columns - 1;
            this.wrapPending = this.autoWrap;
        }
        else this.x += width;
    }

    private void ExecuteCsi(char command)
    {
        var parameters = this.sequence.AsSpan();
        var privateMode = parameters.Length > 0 && parameters[0] is '?' or '>' or '<' or '=';
        if (privateMode) parameters = parameters[1..];
        var values = new List<int>();
        foreach (var part in parameters.ToString().Split(';'))
        {
            values.Add(int.TryParse(part, out var value) ? value : 0);
        }

        int Value(int index = 0, int fallback = 1) => index < values.Count && values[index] > 0 ? values[index] : fallback;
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
            case 'J': this.EraseDisplay(values.Count == 0 ? 0 : values[0]); break;
            case 'K': this.EraseLine(values.Count == 0 ? 0 : values[0]); break;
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
            case 'c' when values.Count == 0 || values[0] == 0: this.Response?.Invoke("\u001b[?1;2c"); break;
        }
    }

    private void SetStyle(List<int> values)
    {
        if (values.Count == 0) values.Add(0);
        for (var index = 0; index < values.Count; index++)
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
                if (index + 2 < values.Count && values[index + 1] == 5 && values[index + 2] is >= 0 and <= 255)
                {
                    color = TerminalColor.FromIndex(values[index + 2]);
                    index += 2;
                }
                else if (index + 4 < values.Count && values[index + 1] == 2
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
        var separator = this.osc.IndexOf(';');
        if (separator > 0 && int.TryParse(this.osc.AsSpan(0, separator), out var code) && code is 0 or 2)
        {
            this.Title = this.osc[(separator + 1)..];
        }
        else if (separator > 0) this.Protocols.Handle(this.osc);
    }

    private TerminalCell[] Line(int row) => this.lines[row] ??= new TerminalCell[this.Columns];

    private void LineFeed(TerminalLineWrap wrap = TerminalLineWrap.None)
    {
        this.wrapPending = false;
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
            this.scrollback.Add(this.lines[top], this.lineWraps[top]);
            if (this.scrollOffset > 0 && this.scrollOffset < this.scrollback.Count) this.scrollOffset++;
        }

        for (var row = top; row < bottom; row++) { this.lines[row] = this.lines[row + 1]; this.lineWraps[row] = this.lineWraps[row + 1]; }
        this.lines[bottom] = null;
        this.lineWraps[bottom] = TerminalLineWrap.None;
        if (record && top == 0 && bottom == this.Rows - 1 && !this.alternateActive) this.Graphics.Scroll(1);
    }

    private void ScrollDown(int top, int bottom)
    {
        for (var row = bottom; row > top; row--) { this.lines[row] = this.lines[row - 1]; this.lineWraps[row] = this.lineWraps[row - 1]; }
        this.lines[top] = null;
        this.lineWraps[top] = TerminalLineWrap.None;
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
        count = Math.Min(count, this.Columns - this.x);
        Array.Copy(line, this.x, line, this.x + count, this.Columns - this.x - count);
        Array.Clear(line, this.x, count);
    }

    private void DeleteCells(int count)
    {
        var line = this.Line(this.y);
        count = Math.Min(count, this.Columns - this.x);
        Array.Copy(line, this.x + count, line, this.x, this.Columns - this.x - count);
        Array.Clear(line, this.Columns - count, count);
    }

    private void EraseCells(int start, int count)
    {
        var line = this.Line(this.y);
        for (var index = start; index < Math.Min(this.Columns, start + count); index++) line[index] = new(string.Empty, this.style, 1);
    }

    private void EraseLine(int mode)
    {
        if (mode == 0) this.EraseCells(this.x, this.Columns - this.x);
        else if (mode == 1) this.EraseCells(0, this.x + 1);
        else if (mode == 2) this.lines[this.y] = null;
        if (mode == 2 || mode == 0 && this.x == 0 || mode == 1 && this.x == this.Columns - 1) this.lineWraps[this.y] = TerminalLineWrap.None;
    }

    private void EraseDisplay(int mode)
    {
        if (mode == 0)
        {
            this.EraseLine(0);
            for (var row = this.y + 1; row < this.Rows; row++) { this.lines[row] = null; this.lineWraps[row] = TerminalLineWrap.None; }
        }
        else if (mode == 1)
        {
            this.EraseLine(1);
            for (var row = 0; row < this.y; row++) { this.lines[row] = null; this.lineWraps[row] = TerminalLineWrap.None; }
        }
        else if (mode == 2 || mode == 3)
        {
            if (mode == 3) this.ClearScrollback();
            for (var row = 0; row < this.Rows; row++) { this.lines[row] = null; this.lineWraps[row] = TerminalLineWrap.None; }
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
        this.lines = new TerminalCell[]?[this.Rows];
        this.lineWraps = new TerminalLineWrap[this.Rows];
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
        this.alternateActive = false;
        this.scrollOffset = Math.Min(this.savedScrollback, this.scrollback.Count);
        if (restore) this.RestoreCursor();
    }

    private void Reset()
    {
        Array.Clear(this.lines);
        Array.Clear(this.lineWraps);
        this.ClearScrollback();
        this.style = default;
        this.x = this.y = this.top = 0;
        this.bottom = this.Rows - 1;
        this.autoWrap = true;
        this.origin = this.insert = this.wrapPending = this.alternateActive = false;
        this.cursorVisible = true;
        this.ApplicationCursor = this.ApplicationKeypad = this.BracketedPaste = false;
        Volatile.Write(ref this.mouseTracking, 0);
        Volatile.Write(ref this.sgrMouse, 0);
        Volatile.Write(ref this.urxvtMouse, 0);
        this.Protocols.Reset();
        this.Graphics.Clear(true);
    }

    private static TerminalCell[]?[] ResizeLines(TerminalCell[]?[] source, int oldRows, int rows, int oldColumns, int columns)
    {
        var result = new TerminalCell[]?[rows];
        for (var index = 0; index < Math.Min(oldRows, rows); index++)
        {
            if (source[index] is { } line) result[index] = ResizeLine(line, columns);
        }

        return result;
    }

    internal static TerminalCell[] ResizeLine(TerminalCell[] line, int columns)
    {
        if (line.Length == columns) return line;
        var resized = new TerminalCell[columns];
        Array.Copy(line, resized, Math.Min(line.Length, columns));
        if (columns < line.Length && resized[^1].Width == 2) resized[^1] = default;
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
