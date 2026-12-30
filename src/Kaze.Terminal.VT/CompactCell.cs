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
    internal const byte HasUnderlineColor = 0x20;
    internal const byte HasExtendedAttr = 0x40;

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
    internal readonly bool HasUnderlineColorFlag => (this.Flags & HasUnderlineColor) != 0;
    internal readonly bool HasExtendedStyle => (this.Flags & (HasUnderlineColor | HasExtendedAttr)) != 0;

    internal readonly TerminalStyle Style => this.GetStyle(null, TerminalUnderlineStyle.None, TerminalAttributes.None);

    internal readonly TerminalStyle GetStyle(TerminalColor? underlineColor, TerminalUnderlineStyle underlineStyle, TerminalAttributes extendedAttributes)
    {
        TerminalColor? fg = (this.Flags & HasForeground) != 0 ? new TerminalColor(this.FgR, this.FgG, this.FgB) : null;
        TerminalColor? bg = (this.Flags & HasBackground) != 0 ? new TerminalColor(this.BgR, this.BgG, this.BgB) : null;
        var attrs = (TerminalAttributes)this.Attributes | extendedAttributes;
        if (underlineStyle == TerminalUnderlineStyle.None && (attrs & TerminalAttributes.Underline) != 0)
            underlineStyle = TerminalUnderlineStyle.Single;
        return new(fg, bg, attrs, underlineStyle, underlineColor);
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
        if (style.UnderlineColor is not null) flags |= HasUnderlineColor;
        var extraAttrs = (int)style.Attributes & ~0x7f;
        var nonSingleUnderline = style.UnderlineStyle is not (TerminalUnderlineStyle.None or TerminalUnderlineStyle.Single);
        if (extraAttrs != 0 || nonSingleUnderline) flags |= HasExtendedAttr;
        var attrs = (byte)((int)style.Attributes & 0x7f);
        if (style.UnderlineStyle != TerminalUnderlineStyle.None) attrs |= (byte)TerminalAttributes.Underline;
        this.Attributes = attrs;
        this.Flags = flags;
    }
}

/// <summary>Packed extended cell style stored lazily per line when underline color, fancy underline, blink, or overline is used.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal readonly struct CompactExtendedStyle(TerminalColor? underlineColor, TerminalUnderlineStyle underlineStyle, TerminalAttributes extendedAttributes)
{
    internal readonly byte UnderlineR = underlineColor?.R ?? 0;
    internal readonly byte UnderlineG = underlineColor?.G ?? 0;
    internal readonly byte UnderlineB = underlineColor?.B ?? 0;
    internal readonly byte Meta = (byte)(((int)underlineStyle & 0x07) | ((((int)extendedAttributes >> 7) & 0x0f) << 3) | (underlineColor is not null ? 0x80 : 0));

    internal TerminalUnderlineStyle UnderlineStyle => (TerminalUnderlineStyle)(this.Meta & 0x07);
    internal TerminalAttributes ExtendedAttributes => (TerminalAttributes)(((this.Meta >> 3) & 0x0f) << 7);
    internal bool HasUnderlineColor => (this.Meta & 0x80) != 0;
    internal TerminalColor? UnderlineColor => this.HasUnderlineColor
        ? new TerminalColor(this.UnderlineR, this.UnderlineG, this.UnderlineB)
        : null;
    internal bool IsDefault => this.Meta == 0;

    internal static CompactExtendedStyle FromStyle(in TerminalStyle style)
    {
        var underline = style.UnderlineStyle == TerminalUnderlineStyle.Single ? TerminalUnderlineStyle.None : style.UnderlineStyle;
        var extra = (TerminalAttributes)((int)style.Attributes & ~0x7f);
        if (style.UnderlineColor is null && underline == TerminalUnderlineStyle.None && extra == TerminalAttributes.None)
            return default;
        return new(style.UnderlineColor, underline, extra);
    }
}

internal sealed class CompactLine
{
    internal CompactCell[] Cells;
    internal int[]? Hyperlinks;
    internal CompactExtendedStyle[]? ExtendedStyles;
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

    internal void SetExtendedStyle(int column, CompactExtendedStyle value)
    {
        if (value.IsDefault)
        {
            if (this.ExtendedStyles is not null) this.ExtendedStyles[column] = default;
            return;
        }
        this.ExtendedStyles ??= new CompactExtendedStyle[this.Cells.Length];
        this.ExtendedStyles[column] = value;
    }

    internal void FillExtendedStyle(int start, int count, CompactExtendedStyle value)
    {
        if (value.IsDefault)
        {
            if (this.ExtendedStyles is not null) this.ExtendedStyles.AsSpan(start, count).Clear();
            return;
        }
        this.ExtendedStyles ??= new CompactExtendedStyle[this.Cells.Length];
        this.ExtendedStyles.AsSpan(start, count).Fill(value);
    }

    internal CompactExtendedStyle GetExtendedStyle(int column)
        => this.ExtendedStyles is { } styles && (uint)column < (uint)styles.Length ? styles[column] : default;

    internal TerminalStyle GetStyle(int column)
    {
        var cell = this.Cells[column];
        if (!cell.HasExtendedStyle) return cell.Style;
        var ext = this.GetExtendedStyle(column);
        return cell.GetStyle(ext.UnderlineColor, ext.UnderlineStyle, ext.ExtendedAttributes);
    }

    internal void Clear()
    {
        Array.Clear(this.Cells);
        if (this.Hyperlinks is not null) Array.Clear(this.Hyperlinks);
        if (this.ExtendedStyles is not null) Array.Clear(this.ExtendedStyles);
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
