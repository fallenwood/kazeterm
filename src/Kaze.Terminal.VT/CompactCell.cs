namespace Kaze.Terminal.VT;

using System.Runtime.InteropServices;

[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct CompactCell
{
    internal const uint GraphemeBit = 0x8000_0000u;
    internal const uint PayloadMask = 0x7fff_ffffu;
    internal const byte WidthMask = 0x03;
    internal const byte HasForeground = 0x04;
    internal const byte HasBackground = 0x08;
    internal const byte HasHyperlink = 0x10;

    internal uint Code;
    internal byte FgR;
    internal byte FgG;
    internal byte FgB;
    internal byte BgR;
    internal byte BgG;
    internal byte BgB;
    internal byte Attributes;
    internal byte Flags;

    internal readonly int Width => this.Flags & WidthMask;
    internal readonly bool IsGrapheme => (this.Code & GraphemeBit) != 0;
    internal readonly int GraphemeId => (int)(this.Code & PayloadMask);
    internal readonly bool IsEmpty => this.Code == 0;
    internal readonly bool HasLink => (this.Flags & HasHyperlink) != 0;

    internal readonly TerminalStyle Style
    {
        get
        {
            TerminalColor? fg = (this.Flags & HasForeground) != 0 ? new TerminalColor(this.FgR, this.FgG, this.FgB) : null;
            TerminalColor? bg = (this.Flags & HasBackground) != 0 ? new TerminalColor(this.BgR, this.BgG, this.BgB) : null;
            return new(fg, bg, (TerminalAttributes)this.Attributes);
        }
    }

    internal static CompactCell Blank => new() { Flags = 1 };

    internal static CompactCell FromAscii(byte value, in TerminalStyle style, bool hasLink)
    {
        var cell = default(CompactCell);
        cell.Code = value;
        cell.SetStyle(in style, 1, hasLink);
        return cell;
    }

    internal static CompactCell FromCodepoint(uint codepoint, in TerminalStyle style, int width, bool hasLink)
    {
        var cell = default(CompactCell);
        cell.Code = codepoint;
        cell.SetStyle(in style, width, hasLink);
        return cell;
    }

    internal static CompactCell FromGrapheme(int id, in TerminalStyle style, int width, bool hasLink)
    {
        var cell = default(CompactCell);
        cell.Code = GraphemeBit | (uint)id;
        cell.SetStyle(in style, width, hasLink);
        return cell;
    }

    internal static CompactCell Empty(in TerminalStyle style, int width)
    {
        var cell = default(CompactCell);
        cell.SetStyle(in style, width, false);
        return cell;
    }

    internal void SetStyle(in TerminalStyle style, int width, bool hasLink)
    {
        var flags = (byte)(width & WidthMask);
        if (style.Foreground is { } fg)
        {
            this.FgR = fg.R;
            this.FgG = fg.G;
            this.FgB = fg.B;
            flags |= HasForeground;
        }
        if (style.Background is { } bg)
        {
            this.BgR = bg.R;
            this.BgG = bg.G;
            this.BgB = bg.B;
            flags |= HasBackground;
        }
        if (hasLink) flags |= HasHyperlink;
        this.Attributes = (byte)style.Attributes;
        this.Flags = flags;
    }
}

internal sealed class CompactLine
{
    internal CompactCell[] Cells;
    internal int[]? Hyperlinks;
    internal long Id;

    internal CompactLine(int columns, long id)
    {
        this.Cells = new CompactCell[columns];
        this.Id = id;
    }

    internal void SetHyperlink(int column, int linkId)
    {
        if (linkId == 0)
        {
            if (this.Hyperlinks is not null) this.Hyperlinks[column] = 0;
            return;
        }
        this.Hyperlinks ??= new int[this.Cells.Length];
        this.Hyperlinks[column] = linkId;
    }

    internal void FillHyperlink(int start, int count, int linkId)
    {
        if (linkId == 0)
        {
            if (this.Hyperlinks is not null) this.Hyperlinks.AsSpan(start, count).Clear();
            return;
        }
        this.Hyperlinks ??= new int[this.Cells.Length];
        this.Hyperlinks.AsSpan(start, count).Fill(linkId);
    }

    internal int GetHyperlink(int column)
        => this.Hyperlinks is { } links && (uint)column < (uint)links.Length ? links[column] : 0;

    internal void Clear()
    {
        Array.Clear(this.Cells);
        if (this.Hyperlinks is not null) Array.Clear(this.Hyperlinks);
    }
}

internal sealed class CompactStringPool
{
    private readonly Dictionary<string, int> byValue = new(StringComparer.Ordinal);
    private readonly List<string> values = [];

    internal int Intern(string value)
    {
        if (this.byValue.TryGetValue(value, out var id)) return id;
        id = this.values.Count + 1;
        this.values.Add(value);
        this.byValue.Add(value, id);
        return id;
    }

    internal string Get(int id) => id > 0 && id <= this.values.Count ? this.values[id - 1] : string.Empty;

    internal void Clear()
    {
        this.byValue.Clear();
        this.values.Clear();
    }
}
