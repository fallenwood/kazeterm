namespace Kaze.Terminal.UI;

using System.Runtime.InteropServices;
using Kaze.Terminal.VT;
using SkiaSharp;

public readonly record struct TerminalPalette(SKColor Background, SKColor Foreground, SKColor Selection, SKColor Cursor, SKColor[]? Ansi = null);

public sealed class TerminalView : IDisposable
{
    private readonly SKPaint paint = new() { IsAntialias = true };
    private readonly SKPaint cellPaint = new() { IsAntialias = false };
    private SKFont font;
    private SKFont bold;
    private SKFont italic;
    private SKFont boldItalic;
    private readonly Dictionary<int, (TerminalImage Image, SKBitmap Bitmap)> images = [];
    private readonly TerminalBufferSnapshot snapshot = new();
    private SKBitmap?[] rowBitmaps = [];
    private long[] rowVersions = [];
    private readonly Dictionary<long, SKBitmap> reusableRowBitmaps = [];
    private readonly List<SKBitmap> freeRowBitmaps = [];
    private SKPicture?[] rowPictures = [];
    private long[] rowPictureVersions = [];
    private readonly Dictionary<long, SKPicture> reusableRowPictures = [];
    private long lastSelectionOrigin = long.MinValue;
    private TerminalPalette cachePalette;
    private int cachePaletteVersion;
    private float cacheWidth;
    private (float X, float Y) cacheScale;
    private (float X, float Y) cacheOffset;
    private (int Column, int Row)? cacheHover;
    private readonly Dictionary<int, List<(TerminalMatch Match, int Index)>> matchesByRow = [];
    private readonly Dictionary<SKFont, int[]> glyphs = [];
    private readonly Dictionary<(SKColor Foreground, SKColor Background), SKColor> contrasts = [];
    private readonly TerminalTextShaper shaper = new();
    private readonly List<ushort> runGlyphs = [];
    private readonly List<SKPoint> runPositions = [];
    private readonly List<(string Text, int Column)> complexCells = [];
    private readonly List<TerminalImagePlacement> sortedPlacements = [];
    private readonly TerminalPostProcessShader postShader = new();
    private SKSurface? shaderSurface;
    private SKImage? backgroundImage;
    private string? backgroundImagePath;
    private float backgroundImageOpacity = 1f;
    private string backgroundImageFit = "cover";
    private bool useRowBitmapCache = true;
    private int lastRowsRedrawn;
    internal int LastRowsRedrawn => this.lastRowsRedrawn;
    internal int LastBackgroundRects { get; private set; }
    internal int LastDrawRunFlushes { get; private set; }
    private TerminalBuffer? selectionBuffer;
    private (int Column, long Row)? anchor;
    private (int Column, long Row)? end;
    private bool blockSelection;
    private IReadOnlyList<TerminalMatch> matches = [];
    private int matchIndex = -1;
    private IReadOnlyList<TerminalHint> activeHints = [];
    private string hintPrefix = string.Empty;
    private IReadOnlyList<TerminalHintRule> hintRules = [];
    private string semanticEscapeChars = TerminalConfiguration.DefaultSemanticEscapeChars;
    private string? fontFamily;
    private string? boldFontFamily;
    private string? italicFontFamily;
    private string? boldItalicFontFamily;
    private float lineHeight = 1.45f;
    private float cellWidthScale = 1f;
    private float baselineOffset;
    private float minimumContrast = TerminalConfiguration.DefaultMinimumContrast;
    private bool boldAsBright = true;
    private bool ligaturesEnabled = true;
    private bool customBoxDrawing;
    private string[] fallbackFamilies = [];
    private TerminalFontCodepointRange[] codepointMap = [];
    private string[] fontFeatures = [];
    private long visualBellUntil;
    private int visualBellDurationMs = 150;
    private readonly long startTick = Environment.TickCount64;
    public string CursorShape { get; set; } = "block";
    public bool CustomBoxDrawing { get => this.customBoxDrawing; set { if (this.customBoxDrawing != value) { this.customBoxDrawing = value; this.InvalidateRows(); } } }
    public bool FontLigatures { get => this.ligaturesEnabled; set { if (this.ligaturesEnabled != value) { this.ligaturesEnabled = value; this.shaper.SetFeatures(value, this.fontFeatures); this.InvalidateRows(); } } }
    public float MinimumContrast
    {
        get => this.minimumContrast;
        set
        {
            var clamped = TerminalConfiguration.NormalizeMinimumContrast(value);
            if (this.minimumContrast != clamped)
            {
                this.minimumContrast = clamped;
                this.contrasts.Clear();
                this.InvalidateRows();
            }
        }
    }
    public bool BoldAsBright { get => this.boldAsBright; set { if (this.boldAsBright != value) { this.boldAsBright = value; this.InvalidateRows(); } } }
    public float LineHeight { get => this.lineHeight; set { var clamped = float.IsFinite(value) ? Math.Clamp(value, 0.8f, 3f) : 1.45f; if (this.lineHeight != clamped) { this.lineHeight = clamped; this.InvalidateRows(); } } }
    public float CellWidthScale { get => this.cellWidthScale; set { var clamped = float.IsFinite(value) ? Math.Clamp(value, 0.5f, 2f) : 1f; if (this.cellWidthScale != clamped) { this.cellWidthScale = clamped; this.InvalidateRows(); } } }
    public float BaselineOffset { get => this.baselineOffset; set { var clamped = float.IsFinite(value) ? Math.Clamp(value, -20f, 20f) : 0f; if (this.baselineOffset != clamped) { this.baselineOffset = clamped; this.InvalidateRows(); } } }
    public bool HasActiveCustomShader => this.postShader.IsActive;
    public string? CustomShaderError => this.postShader.LastError;
    public bool IsBlockSelection => this.blockSelection;
    public string SemanticEscapeChars { get => this.semanticEscapeChars; set => this.semanticEscapeChars = value ?? TerminalConfiguration.DefaultSemanticEscapeChars; }
    public IReadOnlyList<TerminalHintRule> HintRules { get => this.hintRules; set => this.hintRules = value ?? []; }

    public void SetHints(IReadOnlyList<TerminalHint> hints, string typedPrefix = "")
    {
        var next = hints ?? [];
        var prefix = typedPrefix ?? string.Empty;
        if (this.hintPrefix == prefix && (ReferenceEquals(this.activeHints, next) || this.activeHints.Count == 0 && next.Count == 0)) return;
        this.activeHints = next;
        this.hintPrefix = prefix;
        this.InvalidateRows();
    }

    public TerminalView(float size = 15, string? fontFamily = null)
    {
        this.fontFamily = fontFamily;
        this.font = Font(fontFamily, size, SKFontStyle.Normal);
        this.bold = Font(fontFamily, size, SKFontStyle.Bold);
        this.italic = Font(fontFamily, size, SKFontStyle.Italic);
        this.boldItalic = Font(fontFamily, size, SKFontStyle.BoldItalic);
    }

    public float CellWidth => MathF.Max(1f, this.font.MeasureText("W") * this.cellWidthScale);
    public float CellHeight => MathF.Ceiling(this.font.Size * this.lineHeight);

    public void SetFontFamily(string? family)
        => this.SetFontFamilies(family, this.boldFontFamily, this.italicFontFamily, this.boldItalicFontFamily);

    public void SetFontFamilies(string? regular, string? bold = null, string? italic = null, string? boldItalic = null)
    {
        if (this.fontFamily == regular && this.boldFontFamily == bold && this.italicFontFamily == italic && this.boldItalicFontFamily == boldItalic) return;
        var size = this.font.Size;
        this.shaper.Clear();
        this.font.Dispose(); this.bold.Dispose(); this.italic.Dispose(); this.boldItalic.Dispose();
        this.glyphs.Clear();
        this.fontFamily = regular;
        this.boldFontFamily = bold;
        this.italicFontFamily = italic;
        this.boldItalicFontFamily = boldItalic;
        this.font = Font(regular, size, SKFontStyle.Normal);
        this.bold = Font(bold ?? regular, size, SKFontStyle.Bold);
        this.italic = Font(italic ?? regular, size, SKFontStyle.Italic);
        this.boldItalic = Font(boldItalic ?? bold ?? italic ?? regular, size, SKFontStyle.BoldItalic);
        this.InvalidateRows();
    }

    public void SetFallbackFontFamilies(IReadOnlyList<string>? families)
    {
        var next = families is { Count: > 0 } ? families.ToArray() : [];
        if (this.fallbackFamilies.AsSpan().SequenceEqual(next)) return;
        this.fallbackFamilies = next;
        this.shaper.SetFallbackFamilies(next);
        this.InvalidateRows();
    }

    public void SetFontCodepointMap(IReadOnlyList<TerminalFontCodepointRange>? ranges)
    {
        var next = ranges is { Count: > 0 } ? ranges.ToArray() : [];
        if (this.codepointMap.AsSpan().SequenceEqual(next)) return;
        this.codepointMap = next;
        this.shaper.SetCodepointMap(next);
        this.InvalidateRows();
    }

    public void TriggerVisualBell(int durationMs = 150)
    {
        this.visualBellDurationMs = Math.Clamp(durationMs, 30, 1000);
        this.visualBellUntil = Environment.TickCount64 + this.visualBellDurationMs;
    }

    public bool IsVisualBellActive => this.visualBellUntil > Environment.TickCount64;

    public void SetFontFeatures(bool ligatures, IReadOnlyList<string>? features)
    {
        var next = features is { Count: > 0 } ? features.ToArray() : [];
        if (this.ligaturesEnabled == ligatures && this.fontFeatures.AsSpan().SequenceEqual(next)) return;
        this.ligaturesEnabled = ligatures;
        this.fontFeatures = next;
        this.shaper.SetFeatures(ligatures, next);
        this.InvalidateRows();
    }

    public void SetBackgroundImage(string? path, float opacity = 1f, string fit = "cover")
    {
        opacity = float.IsFinite(opacity) ? Math.Clamp(opacity, 0f, 1f) : 1f;
        fit = fit is "contain" or "stretch" or "center" ? fit : "cover";
        var normalized = string.IsNullOrWhiteSpace(path) ? null : path.Trim();
        if (string.Equals(this.backgroundImagePath, normalized, StringComparison.Ordinal)
            && this.backgroundImageOpacity == opacity
            && this.backgroundImageFit == fit)
            return;
        this.backgroundImageOpacity = opacity;
        this.backgroundImageFit = fit;
        if (!string.Equals(this.backgroundImagePath, normalized, StringComparison.Ordinal))
        {
            this.backgroundImage?.Dispose();
            this.backgroundImage = null;
            this.backgroundImagePath = normalized;
            if (normalized is not null && File.Exists(normalized))
            {
                try { this.backgroundImage = SKImage.FromEncodedData(normalized); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
            }
        }
        this.InvalidateRows();
    }

    public bool SetCustomShader(string? pathOrSource)
    {
        var revision = this.postShader.Revision;
        var ok = this.postShader.Configure(pathOrSource);
        if (revision != this.postShader.Revision) this.InvalidateRows();
        return ok;
    }

    public void ApplyConfiguration(TerminalConfiguration config)
    {
        this.SetFontFamilies(config.FontFamily, config.BoldFontFamily, config.ItalicFontFamily, config.BoldItalicFontFamily);
        this.SetFontSize(config.FontSize);
        this.SetFallbackFontFamilies(config.FallbackFontFamilies);
        this.SetFontCodepointMap(config.FontCodepointMap);
        this.SetFontFeatures(config.FontLigatures, config.FontFeatures);
        this.CustomBoxDrawing = config.CustomBoxDrawing;
        this.LineHeight = config.LineHeight;
        this.CellWidthScale = config.CellWidthScale;
        this.BaselineOffset = config.BaselineOffset;
        this.MinimumContrast = config.MinimumContrast;
        this.BoldAsBright = config.BoldAsBright;
        this.CursorShape = config.Cursor;
        this.SemanticEscapeChars = config.SemanticEscapeChars;
        this.HintRules = config.HintRules;
        this.SetBackgroundImage(config.BackgroundImage, config.BackgroundImageOpacity, config.BackgroundImageFit);
        this.SetCustomShader(config.CustomShader);
    }

    public void SelectAbsoluteRange(TerminalBuffer buffer, (int Column, long Row) start, (int Column, long Row) end)
    {
        this.UseBuffer(buffer);
        this.anchor = start;
        this.end = end;
    }

    public void SetFontSize(float size)
    {
        if (this.font.Size == size) return;
        this.shaper.Clear();
        this.font.Size = this.bold.Size = this.italic.Size = this.boldItalic.Size = size;
        this.glyphs.Clear();
        this.InvalidateRows();
    }

    public (int Columns, int Rows) Size(float width, float height)
        => (Math.Clamp((int)((width - 20) / this.CellWidth), 2, 1000), Math.Clamp((int)((height - 12) / this.CellHeight), 1, 1000));

    public (int Column, int Row) CellAt(float x, float y, float originX, float originY, TerminalBuffer buffer)
    {
        this.UseBuffer(buffer);
        return (Math.Clamp((int)((x - originX - 10) / this.CellWidth), 0, buffer.Columns - 1), Math.Clamp((int)((y - originY - 6) / this.CellHeight), 0, buffer.Rows - 1));
    }

    public void Select((int Column, int Row) position, bool extend = false, bool block = false)
    {
        if (this.selectionBuffer is { } buffer) { this.Select(buffer, position, extend, block); return; }
        if (!extend || this.anchor is null)
        {
            this.anchor = position;
            this.blockSelection = block;
        }
        else if (block)
        {
            this.blockSelection = true;
        }
        this.end = position;
    }

    public void Select(TerminalBuffer buffer, (int Column, int Row) position, bool extend = false, bool block = false)
    {
        this.UseBuffer(buffer);
        var origin = SelectionOrigin(buffer);
        if (!extend || this.anchor is null)
        {
            this.anchor = (position.Column, position.Row + origin);
            this.blockSelection = block;
        }
        else if (block)
        {
            this.blockSelection = true;
        }
        this.end = (position.Column, position.Row + origin);
    }

    public void ClearSelection() { this.anchor = this.end = null; this.blockSelection = false; }

    public void SetMatches(IReadOnlyList<TerminalMatch> values, int selected)
    {
        if (this.matchIndex == selected && (ReferenceEquals(this.matches, values) || this.matches.Count == 0 && values.Count == 0)) return;
        this.matches = values;
        this.matchIndex = selected;
        this.matchesByRow.Clear();
        for (var index = 0; index < values.Count; index++)
        {
            var match = values[index];
            if (!this.matchesByRow.TryGetValue(match.Row, out var row)) this.matchesByRow[match.Row] = row = [];
            row.Add((match, index));
        }
        this.InvalidateRows();
    }

    public void SelectAll(TerminalBuffer buffer)
    {
        this.Select(buffer, (0, 0));
        this.Select(buffer, (buffer.Columns, buffer.Rows - 1), true);
    }

    public string? HyperlinkAt(TerminalBuffer buffer, (int Column, int Row) point)
        => TerminalLinks.Find(buffer, point.Column, point.Row, this.hintRules)?.Target;

    public string WordAt(TerminalBuffer buffer, (int Column, int Row) point)
    {
        this.UseBuffer(buffer);
        var line = new System.Text.StringBuilder();
        for (var column = 0; column < buffer.Columns; column++) line.Append(buffer.GetCell(column, point.Row).Text ?? " ");
        var text = line.ToString();
        if (point.Column >= text.Length || this.IsSemanticSeparator(text[point.Column])) return string.Empty;
        var start = point.Column;
        var end = point.Column + 1;
        while (start > 0 && !this.IsSemanticSeparator(text[start - 1])) start--;
        while (end < text.Length && !this.IsSemanticSeparator(text[end])) end++;
        var origin = SelectionOrigin(buffer);
        this.blockSelection = false;
        this.anchor = (start, point.Row + origin);
        this.end = (end, point.Row + origin);
        return text[start..end];
    }

    public bool SelectionContains(TerminalBuffer buffer, (int Column, int Row) point)
    {
        var (start, end) = this.SelectionRange(point.Row, SelectionOrigin(buffer), buffer.Columns);
        return point.Column >= start && point.Column < end;
    }

    public string LineAt(TerminalBuffer buffer, int row)
    {
        this.UseBuffer(buffer);
        row = Math.Clamp(row, 0, buffer.Rows - 1);
        var origin = SelectionOrigin(buffer);
        var first = row;
        var last = row;
        while (first > 0 && buffer.GetLineWrap(first - 1 - buffer.ScrollOffset).Wrapped) first--;
        while (last + 1 < buffer.Rows && buffer.GetLineWrap(last - buffer.ScrollOffset).Wrapped) last++;
        var endCol = buffer.Columns;
        while (endCol > 0 && buffer.GetCell(endCol - 1, last).Text is not { Length: > 0 } t || (endCol > 0 && string.IsNullOrWhiteSpace(buffer.GetCell(endCol - 1, last).Text)))
            endCol--;
        this.blockSelection = false;
        this.anchor = (0, first + origin);
        this.end = (endCol, last + origin);
        return this.SelectedText(buffer);
    }

    private bool IsSemanticSeparator(char ch)
        => char.IsWhiteSpace(ch) || this.semanticEscapeChars.Contains(ch);

    public string SelectedText(TerminalBuffer buffer)
    {
        this.UseBuffer(buffer);
        if (this.anchor is not { } start || this.end is not { } end) return string.Empty;
        if (this.blockSelection)
        {
            var topRow = Math.Min(start.Row, end.Row);
            var bottomRow = Math.Max(start.Row, end.Row);
            var leftCol = Math.Min(start.Column, end.Column);
            var rightCol = Math.Max(start.Column, end.Column);
            if (leftCol == rightCol) rightCol = Math.Min(buffer.Columns, leftCol + 1);
            var (seq, _, cnt) = buffer.ScrollbackPosition;
            var firstBlock = Math.Max(topRow, seq - cnt);
            var lastBlock = Math.Min(bottomRow, seq + buffer.Rows - 1);
            var blockSb = new System.Text.StringBuilder();
            for (var row = firstBlock; row <= lastBlock; row++)
            {
                if (row != firstBlock) blockSb.Append('\n');
                var rowSb = new System.Text.StringBuilder();
                for (var column = leftCol; column < Math.Min(rightCol, buffer.Columns); column++)
                {
                    var cell = buffer.GetCellAt(column, (int)(row - seq));
                    if (cell.Text is { Length: > 0 }) rowSb.Append(cell.Text);
                    else if (cell.Width != 0) rowSb.Append(' ');
                }
                blockSb.Append(rowSb.ToString().TrimEnd());
            }
            return blockSb.ToString();
        }
        if (end.Row < start.Row || end.Row == start.Row && end.Column < start.Column) (start, end) = (end, start);
        if (start == end) return string.Empty;
        var (sequence, _, count) = buffer.ScrollbackPosition;
        var first = Math.Max(start.Row, sequence - count);
        var last = Math.Min(end.Row, sequence + buffer.Rows - 1);
        var text = new System.Text.StringBuilder();
        for (var row = first; row <= last; row++)
        {
            if (row != first && !buffer.GetLineWrap((int)(row - sequence - 1)).Wrapped) text.Append('\n');
            var left = row == start.Row ? start.Column : 0;
            var right = row == end.Row ? end.Column : buffer.Columns;
            var wrap = buffer.GetLineWrap((int)(row - sequence));
            var wrapped = row != end.Row && wrap.Wrapped;
            if (wrapped || wrap.Wrapped && right == buffer.Columns)
            {
                if (wrap.Padding) right = Math.Min(right, buffer.Columns - 1);
                while (right > left && buffer.GetCellAt(right - 1, (int)(row - sequence)).Text is { Length: 0 }) right--;
            }
            var line = new System.Text.StringBuilder();
            for (var column = left; column < Math.Min(right, buffer.Columns); column++)
            {
                var cell = buffer.GetCellAt(column, (int)(row - sequence));
                if (cell.Text is { Length: > 0 }) line.Append(cell.Text);
                else if (cell.Width != 0) line.Append(' ');
            }

            text.Append(row == end.Row || wrapped ? line.ToString() : line.ToString().TrimEnd());
        }

        return text.ToString();
    }

    public void Draw(SKCanvas canvas, TerminalBuffer buffer, SKRect rect, TerminalPalette palette, bool focused, bool caret)
        => this.Draw(canvas, buffer, rect, palette, focused, caret, null);

    public void Draw(SKCanvas canvas, TerminalBuffer buffer, SKRect rect, TerminalPalette palette, bool focused, bool caret, (int Column, int Row)? hyperlinkHover)
    {
        if (rect.Width <= 0 || rect.Height <= 0) return;
        if (this.postShader.IsActive)
        {
            var pixelW = Math.Max(1, (int)MathF.Ceiling(rect.Width));
            var pixelH = Math.Max(1, (int)MathF.Ceiling(rect.Height));
            if (this.shaderSurface is null || this.shaderSurface.Canvas.DeviceClipBounds.Width != pixelW || this.shaderSurface.Canvas.DeviceClipBounds.Height != pixelH)
            {
                this.shaderSurface?.Dispose();
                this.shaderSurface = SKSurface.Create(new SKImageInfo(pixelW, pixelH, SKColorType.Rgba8888, SKAlphaType.Premul));
            }
            if (this.shaderSurface is not null)
            {
                var offCanvas = this.shaderSurface.Canvas;
                offCanvas.Clear(SKColors.Transparent);
                this.DrawCore(offCanvas, buffer, new SKRect(0, 0, rect.Width, rect.Height), palette, focused, caret, hyperlinkHover);
                using var frameImage = this.shaderSurface.Snapshot();
                if (frameImage is not null && this.postShader.Draw(canvas, frameImage, rect, (Environment.TickCount64 - this.startTick) / 1000f))
                    return;
            }
        }
        this.DrawCore(canvas, buffer, rect, palette, focused, caret, hyperlinkHover);
    }

    private void DrawCore(SKCanvas canvas, TerminalBuffer buffer, SKRect rect, TerminalPalette palette, bool focused, bool caret, (int Column, int Row)? hyperlinkHover)
    {
        this.contrasts.Clear();
        this.UseBuffer(buffer);
        var link = hyperlinkHover is { } hover ? TerminalLinks.Find(buffer, hover.Column, hover.Row, this.hintRules) : null;
        buffer.SetCellMetrics(this.CellWidth, this.CellHeight);
        if (buffer.Protocols.ForegroundColorOverride is { } fgOverride) palette = palette with { Foreground = new SKColor(fgOverride.R, fgOverride.G, fgOverride.B) };
        if (buffer.Protocols.BackgroundColorOverride is { } bgOverride) palette = palette with { Background = new SKColor(bgOverride.R, bgOverride.G, bgOverride.B, palette.Background.Alpha) };
        if (buffer.Protocols.CursorColorOverride is { } curOverride) palette = palette with { Cursor = new SKColor(curOverride.R, curOverride.G, curOverride.B) };
        this.sortedPlacements.Clear();
        var rawPlacements = buffer.Graphics.Placements;
        if (rawPlacements.Count > 0)
        {
            for (var index = 0; index < rawPlacements.Count; index++) this.sortedPlacements.Add(rawPlacements[index]);
            if (this.sortedPlacements.Count > 1) this.sortedPlacements.Sort(static (left, right) => left.Z.CompareTo(right.Z));
        }
        this.PruneImages(buffer.Graphics, this.sortedPlacements);
        canvas.Save();
        canvas.ClipRect(rect);
        this.cellPaint.Color = palette.Background;
        canvas.DrawRect(rect, this.cellPaint);
        if (this.backgroundImage is { } bgImg && this.backgroundImageOpacity > 0f)
        {
            this.DrawBackgroundImage(canvas, bgImg, rect, this.backgroundImageOpacity, this.backgroundImageFit);
        }
        var originX = rect.Left + 10;
        var originY = rect.Top + 6;
        var columns = Math.Clamp((int)((rect.Width - 10) / this.CellWidth), 0, buffer.Columns);
        var rows = Math.Clamp((int)MathF.Ceiling((rect.Height - 6) / this.CellHeight), 0, buffer.Rows);
        buffer.Capture(this.snapshot, rows);
        var scrollOffset = this.snapshot.ScrollOffset;
        var selectionOrigin = this.snapshot.Sequence - scrollOffset;
        var gpuCanvas = canvas.Context is not null;
        var matrix = canvas.TotalMatrix;
        var scale = (MathF.Max(0.01f, MathF.Abs(matrix.ScaleX)), MathF.Max(0.01f, MathF.Abs(matrix.ScaleY)));
        var offset = (Fraction(rect.Left * scale.Item1), Fraction(rect.Top * scale.Item2));
        var useBitmapCache = this.useRowBitmapCache && !gpuCanvas;
        var usePictureCache = this.useRowBitmapCache && gpuCanvas;
        this.lastRowsRedrawn = 0;
        this.LastBackgroundRects = 0;
        this.LastDrawRunFlushes = 0;
        if (useBitmapCache || usePictureCache)
        {
            if (this.cacheWidth != rect.Width || this.cacheScale != scale || this.cacheOffset != offset || !SamePalette(this.cachePalette, palette) || this.cacheHover != hyperlinkHover
                || this.cachePaletteVersion != buffer.Protocols.PaletteVersion || (this.matchesByRow.Count > 0 && this.lastSelectionOrigin != selectionOrigin))
            {
                this.cacheWidth = rect.Width;
                this.cacheScale = scale;
                this.cacheOffset = offset;
                this.cachePalette = palette with { Ansi = palette.Ansi?.ToArray() };
                this.cachePaletteVersion = buffer.Protocols.PaletteVersion;
                this.cacheHover = hyperlinkHover;
                this.lastSelectionOrigin = selectionOrigin;
                this.InvalidateRows();
            }
            if (useBitmapCache)
            {
                if (this.rowBitmaps.Length != rows)
                {
                    foreach (var bitmap in this.rowBitmaps) bitmap?.Dispose();
                    this.rowBitmaps = new SKBitmap?[rows];
                    this.rowVersions = new long[rows];
                    Array.Fill(this.rowVersions, long.MinValue);
                }
                this.RemapCachedRows(rows, selectionOrigin);
            }
            else
            {
                if (this.rowPictures.Length != rows)
                {
                    foreach (var picture in this.rowPictures) picture?.Dispose();
                    this.rowPictures = new SKPicture?[rows];
                    this.rowPictureVersions = new long[rows];
                    Array.Fill(this.rowPictureVersions, long.MinValue);
                }
                this.RemapCachedPictures(rows, selectionOrigin);
            }
        }
        this.DrawGraphics(canvas, buffer, this.sortedPlacements, originX, originY, false);
        for (var row = 0; row < rows; row++)
        {
            var y = originY + row * this.CellHeight;
            var range = link?.Ranges.FirstOrDefault(value => value.Row == row);
            var rowMiddleGraphics = this.RowHasMiddleGraphics(buffer, this.sortedPlacements, originY, y);
            if ((!useBitmapCache && !usePictureCache) || rowMiddleGraphics)
            {
                this.DrawRow(canvas, buffer, this.sortedPlacements, originX, originY, row, columns, originX, y, selectionOrigin, palette, range, rowMiddleGraphics);
                this.lastRowsRedrawn++;
                continue;
            }
            var revision = this.RowCacheKey(row, selectionOrigin, range);
            if (usePictureCache)
            {
                var picture = this.rowPictures[row];
                if (picture is null || this.rowPictureVersions[row] != revision)
                {
                    picture?.Dispose();
                    using var recorder = new SKPictureRecorder();
                    var recordBounds = new SKRect(0, 0, rect.Width, this.CellHeight + 2);
                    var recordCanvas = recorder.BeginRecording(recordBounds);
                    this.DrawRow(recordCanvas, buffer, this.sortedPlacements, 0, 0, row, columns, 10, 0, selectionOrigin, palette, range, false);
                    picture = recorder.EndRecording();
                    this.rowPictures[row] = picture;
                    this.rowPictureVersions[row] = revision;
                    this.lastRowsRedrawn++;
                }
                canvas.Save();
                canvas.Translate(rect.Left, y);
                canvas.DrawPicture(picture);
                canvas.Restore();
                continue;
            }
            var bitmap = this.rowBitmaps[row];
            if (bitmap is null || this.rowVersions[row] != revision)
            {
                var pixelWidth = (int)MathF.Ceiling(rect.Width * scale.Item1);
                var pixelHeight = (int)MathF.Ceiling((this.CellHeight + 2) * scale.Item2);
                if (bitmap is null || bitmap.Width != pixelWidth || bitmap.Height != pixelHeight)
                {
                    bitmap?.Dispose();
                    bitmap = new SKBitmap(new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Rgba8888, SKAlphaType.Premul));
                    this.rowBitmaps[row] = bitmap;
                }
                bitmap.Erase(SKColors.Transparent);
                using var rowCanvas = new SKCanvas(bitmap);
                rowCanvas.Scale(scale.Item1, scale.Item2);
                this.DrawRow(rowCanvas, buffer, this.sortedPlacements, 0, 0, row, columns, 10 + Fraction(rect.Left * scale.Item1) / scale.Item1, Fraction(y * scale.Item2) / scale.Item2, selectionOrigin, palette, range, false);
                this.rowVersions[row] = revision;
                this.lastRowsRedrawn++;
            }
            var alignedX = MathF.Floor(rect.Left * scale.Item1) / scale.Item1;
            var alignedY = MathF.Floor(y * scale.Item2) / scale.Item2;
            var source = new SKRect(0, 0, bitmap.Width, bitmap.Height);
            var destination = new SKRect(alignedX, alignedY, alignedX + bitmap.Width / scale.Item1, alignedY + bitmap.Height / scale.Item2);
            canvas.DrawBitmap(bitmap, source, destination, new SKSamplingOptions(SKFilterMode.Nearest), null);
        }

        this.DrawGraphics(canvas, buffer, this.sortedPlacements, originX, originY, true);
        if (this.snapshot.CursorVisible && scrollOffset == 0 && this.snapshot.CursorX < columns && this.snapshot.CursorY < rows)
        {
            var cursorColor = this.snapshot.CursorColor is { } ov ? new SKColor(ov.R, ov.G, ov.B) : palette.Cursor;
            var cx = originX + this.snapshot.CursorX * this.CellWidth;
            var cy = originY + this.snapshot.CursorY * this.CellHeight;
            var cursorCell = this.snapshot.GetCompactCell(this.snapshot.CursorX, this.snapshot.CursorY);
            var cellSpan = Math.Max(1, cursorCell.Width);
            var cursorWidth = this.CellWidth * cellSpan;
            var effectiveShape = this.snapshot.CursorStyle switch
            {
                TerminalCursorStyle.BlinkingBlock or TerminalCursorStyle.SteadyBlock => "block",
                TerminalCursorStyle.BlinkingUnderline or TerminalCursorStyle.SteadyUnderline => "underline",
                TerminalCursorStyle.BlinkingBar or TerminalCursorStyle.SteadyBar => "beam",
                _ => this.CursorShape
            };

            if (!focused)
            {
                if (caret)
                {
                    // Hollow block cursor when unfocused (Alacritty / Ghostty standard).
                    var prevStyle = this.paint.Style;
                    var prevStroke = this.paint.StrokeWidth;
                    this.paint.Color = cursorColor;
                    this.paint.Style = SKPaintStyle.Stroke;
                    this.paint.StrokeWidth = 1.5f;
                    canvas.DrawRect(cx + 0.75f, cy + 0.75f, MathF.Max(1f, cursorWidth - 1.5f), MathF.Max(1f, this.CellHeight - 1.5f), this.paint);
                    this.paint.Style = prevStyle;
                    this.paint.StrokeWidth = prevStroke;
                }
            }
            else if (caret)
            {
                this.paint.Color = cursorColor;
                if (effectiveShape == "underline") canvas.DrawRect(cx, cy + this.CellHeight - 2, cursorWidth, 2, this.paint);
                else if (effectiveShape == "beam") canvas.DrawRect(cx, cy, 2, this.CellHeight, this.paint);
                else
                {
                    // Solid block cursor with inverted-color text rendered cleanly on top.
                    this.cellPaint.Color = cursorColor;
                    canvas.DrawRect(cx, cy, cursorWidth, this.CellHeight, this.cellPaint);
                    if (!cursorCell.IsEmpty)
                    {
                        var textColor = TerminalColorContrast.RelativeLuminance(cursorColor) > 0.45f
                            ? SKColors.Black
                            : palette.Background.WithAlpha(255);
                        if (TerminalColorContrast.ContrastRatio(textColor, cursorColor) < 3.5f)
                            textColor = TerminalColorContrast.RelativeLuminance(cursorColor) > 0.5f ? SKColors.Black : SKColors.White;
                        var cellStyle = this.snapshot.GetStyle(this.snapshot.CursorX, this.snapshot.CursorY);
                        var attrs = cellStyle.Attributes;
                        if ((attrs & TerminalAttributes.Hidden) == 0)
                        {
                            var cursorFont = (attrs & TerminalAttributes.Bold) != 0
                                ? (attrs & TerminalAttributes.Italic) != 0 ? this.boldItalic : this.bold
                                : (attrs & TerminalAttributes.Italic) != 0 ? this.italic : this.font;
                            var baseline = this.BaselineFor(cy, cursorFont);
                            if (this.customBoxDrawing && !cursorCell.IsGrapheme && TerminalBoxDrawing.IsCustomGlyph((int)cursorCell.Code))
                            {
                                TerminalBoxDrawing.TryDraw(canvas, (int)cursorCell.Code, cx, cy, cursorWidth, this.CellHeight, textColor, this.paint);
                            }
                            else
                            {
                                var text = this.snapshot.ResolveText(cursorCell);
                                if (text.Length > 0 && text != " ")
                                {
                                    this.paint.Color = textColor;
                                    this.shaper.Draw(canvas, cursorFont, text, cx, baseline, this.paint);
                                }
                            }
                        }
                    }
                }
            }
        }

        this.DrawUnicodePlaceholders(canvas, buffer, originX, originY, columns, rows);
        this.DrawHintsOverlay(canvas, originX, originY, columns, rows);
        var bellRemaining = this.visualBellUntil - Environment.TickCount64;
        if (bellRemaining > 0 && this.visualBellDurationMs > 0)
        {
            var ratio = Math.Clamp(bellRemaining / (float)this.visualBellDurationMs, 0f, 1f);
            this.paint.Color = palette.Foreground.WithAlpha((byte)Math.Round(70 * ratio));
            canvas.DrawRect(rect, this.paint);
        }
        canvas.Restore();
    }

    private void DrawUnicodePlaceholders(SKCanvas canvas, TerminalBuffer buffer, float originX, float originY, int columns, int rows)
    {
        for (var row = 0; row < rows; row++)
        {
            var activeImageId = 0;
            var activePlacementId = 0;
            var expectedRow = 0;
            var expectedCol = 0;
            for (var col = 0; col < columns; col++)
            {
                var cell = this.snapshot.GetCompactCell(col, row);
                if (cell.IsEmpty || cell.Width == 0) { activeImageId = 0; continue; }
                var text = this.snapshot.ResolveText(cell);
                if (text.Length == 0) { activeImageId = 0; continue; }
                var style = this.snapshot.GetStyle(col, row);
                if (!TerminalGraphicsPlaceholders.TryParseCell(text, in style, out var imageId, out var placementId, out var cellRow, out var cellCol))
                {
                    activeImageId = 0;
                    continue;
                }
                int rIdx, cIdx;
                if (cellRow is { } explicitRow)
                {
                    rIdx = explicitRow;
                    cIdx = cellCol ?? 0;
                    activeImageId = imageId;
                    activePlacementId = placementId;
                    expectedRow = rIdx;
                    expectedCol = cIdx + 1;
                }
                else if (activeImageId == imageId && activePlacementId == placementId)
                {
                    rIdx = expectedRow;
                    cIdx = expectedCol++;
                }
                else
                {
                    rIdx = 0;
                    cIdx = 0;
                    activeImageId = imageId;
                    activePlacementId = placementId;
                    expectedRow = 0;
                    expectedCol = 1;
                }

                var image = buffer.Graphics.Image(imageId);
                if (image is null) continue;
                var vPlacement = buffer.Graphics.FindVirtualPlacement(imageId, placementId);
                var totalCols = Math.Max(1, vPlacement?.Columns > 0 ? vPlacement.Columns : (int)MathF.Ceiling(image.Width / MathF.Max(1f, this.CellWidth)));
                var totalRows = Math.Max(1, vPlacement?.Rows > 0 ? vPlacement.Rows : (int)MathF.Ceiling(image.Height / MathF.Max(1f, this.CellHeight)));
                if (cIdx >= totalCols || rIdx >= totalRows) continue;

                var bitmapValue = this.EnsureImageBitmap(image);
                var srcX0 = vPlacement is { X: > 0 } ? vPlacement.X : 0;
                var srcY0 = vPlacement is { Y: > 0 } ? vPlacement.Y : 0;
                var srcW = vPlacement is { Width: > 0 } ? Math.Min(vPlacement.Width, image.Width - srcX0) : image.Width - srcX0;
                var srcH = vPlacement is { Height: > 0 } ? Math.Min(vPlacement.Height, image.Height - srcY0) : image.Height - srcY0;
                if (srcW <= 0 || srcH <= 0) continue;

                var sliceW = srcW / (float)totalCols;
                var sliceH = srcH / (float)totalRows;
                var source = new SKRect(srcX0 + cIdx * sliceW, srcY0 + rIdx * sliceH, srcX0 + (cIdx + 1) * sliceW, srcY0 + (rIdx + 1) * sliceH);
                var target = this.CellRect(originX, originY, col, row, Math.Max(1, cell.Width));
                canvas.DrawBitmap(bitmapValue, source, target, new SKSamplingOptions(SKFilterMode.Linear), this.paint);
            }
        }
    }

    private void DrawHintsOverlay(SKCanvas canvas, float originX, float originY, int columns, int rows)
    {
        if (this.activeHints.Count == 0) return;
        for (var i = 0; i < this.activeHints.Count; i++)
        {
            var hint = this.activeHints[i];
            if (this.hintPrefix.Length > 0 && !hint.Label.StartsWith(this.hintPrefix, StringComparison.OrdinalIgnoreCase))
                continue;
            // Highlight matched ranges
            foreach (var range in hint.Ranges)
            {
                if (range.Row < 0 || range.Row >= rows) continue;
                var startCol = Math.Clamp(range.Start, 0, columns);
                var endCol = Math.Clamp(range.End, startCol, columns);
                if (endCol <= startCol) continue;
                var hlRect = new SKRect(
                    originX + startCol * this.CellWidth,
                    originY + range.Row * this.CellHeight,
                    originX + endCol * this.CellWidth,
                    originY + (range.Row + 1) * this.CellHeight);
                this.paint.Color = new SKColor(255, 200, 40, 55);
                canvas.DrawRect(hlRect, this.paint);
            }
            // Draw badge at the start of the first visible range
            if (hint.Ranges.Count == 0) continue;
            var first = hint.Ranges[0];
            if (first.Row < 0 || first.Row >= rows || first.Start >= columns) continue;
            var labelText = hint.Label.ToUpperInvariant();
            var bx = originX + first.Start * this.CellWidth;
            var by = originY + first.Row * this.CellHeight;
            var bw = MathF.Max(this.CellWidth * labelText.Length + 6f, this.CellWidth * 1.4f);
            var badgeRect = new SKRect(bx, by, bx + bw, by + this.CellHeight);
            this.paint.Color = new SKColor(250, 200, 40, 245);
            canvas.DrawRoundRect(badgeRect, 3f, 3f, this.paint);
            this.paint.Color = new SKColor(20, 20, 24, 255);
            var baseline = this.BaselineFor(by, this.bold);
            canvas.DrawText(labelText, bx + 3f, baseline, SKTextAlign.Left, this.bold, this.paint);
        }
    }

    private void DrawBackgroundImage(SKCanvas canvas, SKImage image, SKRect rect, float opacity, string fit)
    {
        var iw = (float)image.Width;
        var ih = (float)image.Height;
        if (iw <= 0 || ih <= 0) return;
        SKRect dest;
        if (fit == "stretch")
        {
            dest = rect;
        }
        else if (fit == "center")
        {
            var left = rect.Left + (rect.Width - iw) * 0.5f;
            var top = rect.Top + (rect.Height - ih) * 0.5f;
            dest = new SKRect(left, top, left + iw, top + ih);
        }
        else
        {
            var scale = fit == "contain"
                ? MathF.Min(rect.Width / iw, rect.Height / ih)
                : MathF.Max(rect.Width / iw, rect.Height / ih);
            var w = iw * scale;
            var h = ih * scale;
            var left = rect.Left + (rect.Width - w) * 0.5f;
            var top = rect.Top + (rect.Height - h) * 0.5f;
            dest = new SKRect(left, top, left + w, top + h);
        }
        using var imgPaint = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Clamp(MathF.Round(opacity * 255f), 0, 255)) };
        canvas.DrawImage(image, dest, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), imgPaint);
    }

    private float BaselineFor(float rowTop, SKFont activeFont)
        => rowTop + this.CellHeight - (this.CellHeight - activeFont.Size) / 2 - 1 + this.baselineOffset;

    private bool RowHasMiddleGraphics(TerminalBuffer buffer, List<TerminalImagePlacement> placements, float originY, float rowTop)
    {
        if (placements.Count == 0) return false;
        var rowBottom = rowTop + this.CellHeight;
        for (var index = 0; index < placements.Count; index++)
        {
            var placement = placements[index];
            if (placement.Z < -1073741824 || placement.Z >= 0) continue;
            var image = buffer.Graphics.Image(placement.Id);
            if (image is null) continue;
            var sourceWidth = Math.Clamp(placement.Width > 0 ? placement.X + placement.Width : image.Width, 0, image.Width) - Math.Clamp(placement.X, 0, image.Width);
            var sourceHeight = Math.Clamp(placement.Height > 0 ? placement.Y + placement.Height : image.Height, 0, image.Height) - Math.Clamp(placement.Y, 0, image.Height);
            if (sourceWidth <= 0 || sourceHeight <= 0) continue;
            var height = placement.Rows > 0 ? placement.Rows * this.CellHeight
                : placement.Columns > 0 ? sourceHeight * placement.Columns * this.CellWidth / Math.Max(1, sourceWidth)
                : sourceHeight;
            var offsetY = Math.Min(placement.OffsetY, this.CellHeight - 1);
            var top = originY + (placement.Row + buffer.ScrollOffset) * this.CellHeight + offsetY;
            var bottom = top + height + (placement.Rows > 0 ? 0 : offsetY);
            if (bottom > rowTop && top < rowBottom) return true;
        }
        return false;
    }

    private void RemapCachedPictures(int rows, long selectionOrigin)
    {
        if (this.matchesByRow.Count > 0 || this.cacheHover is not null) return;
        this.reusableRowPictures.Clear();
        for (var row = 0; row < rows; row++)
        {
            var picture = this.rowPictures[row];
            var version = this.rowPictureVersions[row];
            if (picture is null) continue;
            if (version != long.MinValue && this.reusableRowPictures.TryAdd(version, picture)) continue;
            picture.Dispose();
        }
        for (var row = 0; row < rows; row++)
        {
            var targetVersion = this.RowCacheKey(row, selectionOrigin, null);
            if (this.reusableRowPictures.Remove(targetVersion, out var reused))
            {
                this.rowPictures[row] = reused;
                this.rowPictureVersions[row] = targetVersion;
            }
            else
            {
                this.rowPictures[row] = null;
                this.rowPictureVersions[row] = long.MinValue;
            }
        }
        foreach (var unused in this.reusableRowPictures.Values) unused.Dispose();
        this.reusableRowPictures.Clear();
    }

    private long RowCacheKey(int row, long selectionOrigin, TerminalLinkRange? range)
    {
        var key = this.snapshot.RowVersion(row);
        if (range is { } span) key = HashCode.Combine(key, span.Start, span.End);
        var selection = this.SelectionRange(row, selectionOrigin);
        if (selection.Start < selection.End) key = HashCode.Combine(key, selection.Start, selection.End);
        if (this.matchesByRow.Count > 0) key = HashCode.Combine(key, selectionOrigin, row);
        return key;
    }

    private void RemapCachedRows(int rows, long selectionOrigin)
    {
        if (this.matchesByRow.Count > 0 || this.cacheHover is not null) return;
        this.reusableRowBitmaps.Clear();
        this.freeRowBitmaps.Clear();
        for (var row = 0; row < rows; row++)
        {
            var bitmap = this.rowBitmaps[row];
            var version = this.rowVersions[row];
            if (bitmap is null) continue;
            if (version != long.MinValue && this.reusableRowBitmaps.TryAdd(version, bitmap)) continue;
            this.freeRowBitmaps.Add(bitmap);
        }
        var freeIndex = 0;
        for (var row = 0; row < rows; row++)
        {
            var targetVersion = this.RowCacheKey(row, selectionOrigin, null);
            if (this.reusableRowBitmaps.Remove(targetVersion, out var reused))
            {
                this.rowBitmaps[row] = reused;
                this.rowVersions[row] = targetVersion;
            }
            else
            {
                this.rowBitmaps[row] = null;
                this.rowVersions[row] = long.MinValue;
            }
        }
        foreach (var unused in this.reusableRowBitmaps.Values) this.freeRowBitmaps.Add(unused);
        this.reusableRowBitmaps.Clear();
        for (var row = 0; row < rows && freeIndex < this.freeRowBitmaps.Count; row++)
        {
            if (this.rowBitmaps[row] is null) this.rowBitmaps[row] = this.freeRowBitmaps[freeIndex++];
        }
        this.freeRowBitmaps.Clear();
    }

    private void DrawRow(SKCanvas canvas, TerminalBuffer buffer, IReadOnlyList<TerminalImagePlacement> placements, float graphicsX, float graphicsY, int row, int columns, float x, float y, long selectionOrigin, TerminalPalette palette, TerminalLinkRange? range, bool middleGraphics)
    {
        var matches = this.matchesByRow.GetValueOrDefault(row - this.snapshot.ScrollOffset);
        var selection = this.SelectionRange(row, selectionOrigin);
        // Pass 1: coalesce contiguous cells sharing the same non-default background into a single rect.
        var bgStart = -1;
        var bgEnd = 0;
        var bgColor = palette.Background;
        for (var column = 0; column < columns; column++)
        {
            var cell = this.snapshot.GetCompactCell(column, row);
            if (cell.Width == 0) continue;
            var style = cell.HasExtendedStyle ? this.snapshot.GetStyle(column, row) : cell.Style;
            var foreground = this.Foreground(style, palette, buffer.Protocols);
            var background = style.Background is { } bg ? Color(bg, palette.Ansi, buffer.Protocols) : palette.Background;
            if ((style.Attributes & TerminalAttributes.Inverse) != 0) background = foreground;
            if (column >= selection.Start && column < selection.End) background = palette.Selection;
            if (matches is not null)
            {
                foreach (var (match, index) in matches)
                {
                    if (column < match.Start || column >= match.End) continue;
                    background = index == this.matchIndex ? new SKColor(180, 120, 30) : new SKColor(100, 80, 35);
                    break;
                }
            }
            var cellWidth = Math.Max(1, cell.Width);
            if (background != palette.Background)
            {
                if (bgStart >= 0 && bgColor == background && bgEnd == column)
                {
                    bgEnd = column + cellWidth;
                }
                else
                {
                    if (bgStart >= 0) this.DrawBackgroundRun(canvas, buffer, placements, graphicsX, graphicsY, x, y, bgStart, bgEnd - bgStart, bgColor, middleGraphics);
                    bgStart = column;
                    bgEnd = column + cellWidth;
                    bgColor = background;
                }
            }
            else if (bgStart >= 0)
            {
                this.DrawBackgroundRun(canvas, buffer, placements, graphicsX, graphicsY, x, y, bgStart, bgEnd - bgStart, bgColor, middleGraphics);
                bgStart = -1;
            }
        }
        if (bgStart >= 0) this.DrawBackgroundRun(canvas, buffer, placements, graphicsX, graphicsY, x, y, bgStart, bgEnd - bgStart, bgColor, middleGraphics);

        // Pass 2: draw batched foreground glyphs, complex runs, and decorations.
        SKFont? runFont = null;
        SKColor runColor = default;
        this.runGlyphs.Clear();
        this.runPositions.Clear();
        Span<char> asciiBuffer = stackalloc char[256];
        for (var column = 0; column < columns; column++)
        {
            var cell = this.snapshot.GetCompactCell(column, row);
            if (cell.Width == 0) continue;
            var style = this.snapshot.GetStyle(column, row);
            var hoveredLink = range is { } span && column >= span.Start && column < span.End;
            var underlineStyle = hoveredLink && style.UnderlineStyle == TerminalUnderlineStyle.None
                ? TerminalUnderlineStyle.Single
                : style.UnderlineStyle;
            var underline = underlineStyle != TerminalUnderlineStyle.None || (style.Attributes & TerminalAttributes.Underline) != 0;
            var strike = (style.Attributes & TerminalAttributes.Strike) != 0;
            var overline = (style.Attributes & TerminalAttributes.Overline) != 0;
            if (cell.IsEmpty && !underline && !strike && !overline) continue;
            if ((style.Attributes & TerminalAttributes.Hidden) != 0) continue;
            var left = x + column * this.CellWidth;
            var foreground = this.Foreground(style, palette, buffer.Protocols);
            var background = style.Background is { } bg ? Color(bg, palette.Ansi, buffer.Protocols) : palette.Background;
            var inverse = (style.Attributes & TerminalAttributes.Inverse) != 0;
            if (inverse)
            {
                (foreground, background) = (background, foreground);
            }
            var attributes = style.Attributes;
            var effectiveColor = inverse ? style.Background : style.Foreground;
            if (this.minimumContrast > 0f && (effectiveColor is null || effectiveColor.Value.PaletteIndex is >= 0 and < 16) && !this.IsDecorative(cell))
            {
                var key = (foreground, background);
                if (!this.contrasts.TryGetValue(key, out var adjusted))
                {
                    adjusted = TerminalColorContrast.Enforce(foreground, background, this.minimumContrast);
                    this.contrasts.Add(key, adjusted);
                }
                foreground = adjusted;
            }
            if ((attributes & TerminalAttributes.Dim) != 0) foreground = foreground.WithAlpha((byte)(foreground.Alpha * 165 / 255));
            var font = (attributes & TerminalAttributes.Bold) != 0
                ? (attributes & TerminalAttributes.Italic) != 0 ? this.boldItalic : this.bold
                : (attributes & TerminalAttributes.Italic) != 0 ? this.italic : this.font;
            var baseline = this.BaselineFor(y, font);
            var hasDecorations = underline || strike || overline;

            // Procedural vector box drawing, block elements, braille, and Powerline glyphs.
            if (this.customBoxDrawing && !cell.IsGrapheme && !cell.IsEmpty && TerminalBoxDrawing.IsCustomGlyph((int)cell.Code))
            {
                this.FlushRun(canvas, ref runFont, ref runColor);
                TerminalBoxDrawing.TryDraw(canvas, (int)cell.Code, left, y, this.CellWidth * Math.Max(1, cell.Width), this.CellHeight, foreground, this.paint);
                if (hasDecorations)
                {
                    this.DrawDecorations(canvas, left, y, this.CellWidth * Math.Max(1, cell.Width), foreground, style.UnderlineColor, underline ? (underlineStyle == TerminalUnderlineStyle.None ? TerminalUnderlineStyle.Single : underlineStyle) : TerminalUnderlineStyle.None, strike, overline, palette.Ansi, buffer.Protocols);
                }
                continue;
            }

            // ASCII run with optional HarfBuzz ligatures / OpenType features.
            if (!cell.IsGrapheme && cell.Code is >= ' ' and <= '~' && !hasDecorations)
            {
                if (cell.Code == ' ') continue;
                var needHarfBuzz = this.fontFeatures.Length > 0;
                if (!needHarfBuzz && this.ligaturesEnabled && TerminalTextShaper.IsLigatureTrigger((char)cell.Code))
                {
                    // Look ahead one cell for another ligature operator so plain ASCII keeps the zero-overhead fast path.
                    if (column + 1 < columns)
                    {
                        var nextCell = this.snapshot.GetCompactCell(column + 1, row);
                        if (!nextCell.IsGrapheme && nextCell.Width == 1 && nextCell.Code is >= '!' and <= '~'
                            && TerminalTextShaper.IsLigatureTrigger((char)nextCell.Code))
                            needHarfBuzz = true;
                    }
                }
                if (needHarfBuzz)
                {
                    var runStart = column;
                    var runEnd = column + 1;
                    while (runEnd < columns)
                    {
                        var next = this.snapshot.GetCompactCell(runEnd, row);
                        if (next.IsGrapheme || next.Width != 1 || next.Code is < ' ' or > '~') break;
                        var nextStyle = this.snapshot.GetStyle(runEnd, row);
                        if (!TerminalStyle.Same(nextStyle, style)) break;
                        var nextHover = range is { } lnk && runEnd >= lnk.Start && runEnd < lnk.End;
                        if (nextHover != hoveredLink) break;
                        if (this.fontFeatures.Length == 0 && !TerminalTextShaper.IsLigatureTrigger((char)next.Code)) break;
                        runEnd++;
                    }
                    var len = runEnd - runStart;
                    if (len > 1 || this.fontFeatures.Length > 0)
                    {
                        var asciiSpan = len <= asciiBuffer.Length ? asciiBuffer[..len] : new char[len];
                        for (var k = 0; k < len; k++) asciiSpan[k] = (char)this.snapshot.GetCompactCell(runStart + k, row).Code;
                        if (runFont is not null && (!ReferenceEquals(runFont, font) || runColor != foreground))
                            this.FlushRun(canvas, ref runFont, ref runColor);
                        runFont = font;
                        runColor = foreground;
                        if (this.shaper.TryShapeAsciiRun(font, asciiSpan, left, baseline, this.CellWidth, this.runGlyphs, this.runPositions))
                        {
                            column = runEnd - 1;
                            continue;
                        }
                    }
                }
                if (runFont is not null && (!ReferenceEquals(runFont, font) || runColor != foreground)) this.FlushRun(canvas, ref runFont, ref runColor);
                runFont = font;
                runColor = foreground;
                this.runGlyphs.Add(this.AsciiGlyph(font, (char)cell.Code));
                this.runPositions.Add(new(left, baseline));
                continue;
            }

            if (!cell.IsGrapheme && !cell.IsEmpty && cell.Code > '~' && this.shaper.TryResolveSingleGlyph(font, (int)cell.Code, out var glyphFont, out var glyphId))
            {
                if (runFont is not null && (!ReferenceEquals(runFont, glyphFont) || runColor != foreground)) this.FlushRun(canvas, ref runFont, ref runColor);
                runFont = glyphFont;
                runColor = foreground;
                this.runGlyphs.Add(glyphId);
                this.runPositions.Add(new(left, baseline));
                if (hasDecorations)
                {
                    this.FlushRun(canvas, ref runFont, ref runColor);
                    this.DrawDecorations(canvas, left, y, this.CellWidth * Math.Max(1, cell.Width), foreground, style.UnderlineColor, underline ? (underlineStyle == TerminalUnderlineStyle.None ? TerminalUnderlineStyle.Single : underlineStyle) : TerminalUnderlineStyle.None, strike, overline, palette.Ansi, buffer.Protocols);
                }
                continue;
            }

            if (!cell.IsEmpty)
            {
                var text = this.snapshot.ResolveText(cell);
                // Kitty Unicode placeholder cells (U+10EEEE) are rendered as image slices by DrawUnicodePlaceholders.
                if (text.Length >= 2 && char.IsHighSurrogate(text[0]) && char.IsLowSurrogate(text[1])
                    && char.ConvertToUtf32(text[0], text[1]) == TerminalGraphicsPlaceholders.PlaceholderCodepoint)
                    continue;
                if (text.Length > 0)
                {
                    var script = TerminalTextShaper.Script(text);
                    if (script != 0 && !hasDecorations && this.anchor is null && matches is null)
                    {
                        this.complexCells.Clear();
                        this.complexCells.Add((text, column));
                        var end = column + 1;
                        while (end < columns)
                        {
                            var next = this.snapshot.GetCompactCell(end, row);
                            if (next.Width == 0) { end++; continue; }
                            if (next.IsEmpty || !TerminalStyle.Same(this.snapshot.GetStyle(end, row), style) || range is { } link && end >= link.Start && end < link.End) break;
                            var nextText = this.snapshot.ResolveText(next);
                            if (nextText.Length == 0 || TerminalTextShaper.Script(nextText) != script) break;
                            this.complexCells.Add((nextText, end));
                            end++;
                        }
                        if (this.complexCells.Count > 1)
                        {
                            this.FlushRun(canvas, ref runFont, ref runColor);
                            this.paint.Color = foreground;
                            this.shaper.DrawRun(canvas, font, this.complexCells, x, baseline, this.CellWidth, this.paint);
                            column = end - 1;
                            continue;
                        }
                    }
                    if (text.Length == 1 && text[0] is >= ' ' and <= '~')
                    {
                        if (text[0] != ' ')
                        {
                            if (runFont is not null && (!ReferenceEquals(runFont, font) || runColor != foreground)) this.FlushRun(canvas, ref runFont, ref runColor);
                            runFont = font;
                            runColor = foreground;
                            this.runGlyphs.Add(this.AsciiGlyph(font, text[0]));
                            this.runPositions.Add(new(left, baseline));
                        }
                    }
                    else
                    {
                        this.FlushRun(canvas, ref runFont, ref runColor);
                        this.paint.Color = foreground;
                        this.shaper.Draw(canvas, font, text, left, baseline, this.paint);
                    }
                }
            }
            if (hasDecorations)
            {
                this.FlushRun(canvas, ref runFont, ref runColor);
                this.DrawDecorations(canvas, left, y, this.CellWidth * Math.Max(1, cell.Width), foreground, style.UnderlineColor, underline ? (underlineStyle == TerminalUnderlineStyle.None ? TerminalUnderlineStyle.Single : underlineStyle) : TerminalUnderlineStyle.None, strike, overline, palette.Ansi, buffer.Protocols);
            }
        }
        this.FlushRun(canvas, ref runFont, ref runColor);
    }

    private void DrawDecorations(SKCanvas canvas, float left, float y, float width, SKColor foreground, TerminalColor? underlineColor, TerminalUnderlineStyle underlineStyle, bool strike, bool overline, SKColor[]? ansi, TerminalProtocols protocols)
    {
        if (underlineStyle != TerminalUnderlineStyle.None)
        {
            var ulColor = underlineColor is { } c ? Color(c, ansi, protocols) : foreground;
            var ulY = y + this.CellHeight - 2;
            this.paint.Color = ulColor;
            switch (underlineStyle)
            {
                case TerminalUnderlineStyle.Single:
                    canvas.DrawLine(left, ulY, left + width, ulY, this.paint);
                    break;
                case TerminalUnderlineStyle.Double:
                    canvas.DrawLine(left, ulY - 1.5f, left + width, ulY - 1.5f, this.paint);
                    canvas.DrawLine(left, ulY + 0.5f, left + width, ulY + 0.5f, this.paint);
                    break;
                case TerminalUnderlineStyle.Curly:
                    using (var builder = new SKPathBuilder())
                    {
                        var step = MathF.Max(2f, this.CellWidth / 3f);
                        var amp = 1.4f;
                        builder.MoveTo(left, ulY);
                        var cur = left;
                        var up = true;
                        while (cur < left + width)
                        {
                            var next = MathF.Min(left + width, cur + step);
                            var mid = (cur + next) * 0.5f;
                            builder.QuadTo(mid, up ? ulY - amp : ulY + amp, next, ulY);
                            cur = next;
                            up = !up;
                        }
                        using var path = builder.Detach();
                        var prevStyle = this.paint.Style;
                        var prevWidth = this.paint.StrokeWidth;
                        this.paint.Style = SKPaintStyle.Stroke;
                        this.paint.StrokeWidth = 1.1f;
                        canvas.DrawPath(path, this.paint);
                        this.paint.Style = prevStyle;
                        this.paint.StrokeWidth = prevWidth;
                    }
                    break;
                case TerminalUnderlineStyle.Dotted:
                    for (var dot = left; dot < left + width; dot += 3f)
                        canvas.DrawRect(dot, ulY - 0.5f, 1.2f, 1.2f, this.paint);
                    break;
                case TerminalUnderlineStyle.Dashed:
                    for (var dash = left; dash < left + width; dash += 5f)
                        canvas.DrawLine(dash, ulY, MathF.Min(left + width, dash + 3f), ulY, this.paint);
                    break;
            }
        }
        if (strike)
        {
            this.paint.Color = foreground;
            canvas.DrawLine(left, y + this.CellHeight / 2, left + width, y + this.CellHeight / 2, this.paint);
        }
        if (overline)
        {
            this.paint.Color = foreground;
            canvas.DrawLine(left, y + 1, left + width, y + 1, this.paint);
        }
    }

    private void DrawBackgroundRun(SKCanvas canvas, TerminalBuffer buffer, IReadOnlyList<TerminalImagePlacement> placements, float graphicsX, float graphicsY, float x, float y, int column, int width, SKColor background, bool middleGraphics)
    {
        var runRect = this.CellRect(x, y, column, 0, width);
        this.cellPaint.Color = background;
        canvas.DrawRect(runRect, this.cellPaint);
        this.LastBackgroundRects++;
        if (middleGraphics)
        {
            canvas.Save();
            canvas.ClipRect(runRect);
            this.DrawGraphics(canvas, buffer, placements, graphicsX, graphicsY, false, -1073741824);
            canvas.Restore();
        }
    }

    private ushort AsciiGlyph(SKFont font, char value)
    {
        if (!this.glyphs.TryGetValue(font, out var cache))
        {
            this.glyphs[font] = cache = new int[128];
            Array.Fill(cache, -1);
        }
        if (cache[value] >= 0) return (ushort)cache[value];
        return (ushort)(cache[value] = this.shaper.Glyph(font, value));
    }

    private void FlushRun(SKCanvas canvas, ref SKFont? font, ref SKColor color)
    {
        if (font is null || this.runGlyphs.Count == 0) { font = null; this.runGlyphs.Clear(); this.runPositions.Clear(); return; }
        this.paint.Color = color;
        using var builder = new SKTextBlobBuilder();
        builder.AddPositionedRun(CollectionsMarshal.AsSpan(this.runGlyphs), font, CollectionsMarshal.AsSpan(this.runPositions));
        using var blob = builder.Build();
        canvas.DrawText(blob, 0, 0, this.paint);
        this.LastDrawRunFlushes++;
        this.runGlyphs.Clear();
        this.runPositions.Clear();
        font = null;
    }

    private void InvalidateRows()
    {
        Array.Fill(this.rowVersions, long.MinValue);
        Array.Fill(this.rowPictureVersions, long.MinValue);
    }

    private static float Fraction(float value) => value - MathF.Floor(value);

    private static bool SamePalette(TerminalPalette left, TerminalPalette right)
        => left.Background == right.Background && left.Foreground == right.Foreground && left.Selection == right.Selection && left.Cursor == right.Cursor
            && (ReferenceEquals(left.Ansi, right.Ansi) || left.Ansi is not null && right.Ansi is not null && left.Ansi.AsSpan().SequenceEqual(right.Ansi));

    // Adjacent backgrounds must share pixel edges instead of blending into each other.
    private SKRect CellRect(float originX, float originY, int column, int row, int width)
        => new(MathF.Round(originX + column * this.CellWidth), MathF.Round(originY + row * this.CellHeight),
            MathF.Round(originX + (column + width) * this.CellWidth), MathF.Round(originY + (row + 1) * this.CellHeight));

    private void PruneImages(TerminalGraphics graphics, IReadOnlyList<TerminalImagePlacement> placements)
    {
        if (this.images.Count == 0) return;
        var ids = placements.Select(value => value.Id).ToHashSet();
        List<int>? removed = null;
        foreach (var (id, cache) in this.images)
        {
            if (ids.Contains(id) && ReferenceEquals(graphics.Image(id), cache.Image)) continue;
            cache.Bitmap.Dispose();
            (removed ??= []).Add(id);
        }
        if (removed is not null) foreach (var id in removed) this.images.Remove(id);
    }

    private SKBitmap EnsureImageBitmap(TerminalImage image)
    {
        if (!this.images.TryGetValue(image.Id, out var cache) || !ReferenceEquals(cache.Image, image))
        {
            if (cache.Bitmap is not null) cache.Bitmap.Dispose();
            var bitmap = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
            var pixels = image.Pixels;
            for (var row = 0; row < image.Height; row++)
            for (var column = 0; column < image.Width; column++)
            {
                var index = (row * image.Width + column) * 4;
                bitmap.SetPixel(column, row, new SKColor(pixels[index], pixels[index + 1], pixels[index + 2], pixels[index + 3]));
            }
            this.images[image.Id] = cache = (image, bitmap);
        }
        return cache.Bitmap;
    }

    private void DrawGraphics(SKCanvas canvas, TerminalBuffer buffer, IReadOnlyList<TerminalImagePlacement> placements, float x, float y, bool above, int? minimumZ = null)
    {
        foreach (var placement in placements)
        {
            if (placement.Virtual) continue;
            if ((placement.Z >= 0) != above) continue;
            if (minimumZ is { } minimum && placement.Z < minimum) continue;
            var image = buffer.Graphics.Image(placement.Id);
            if (image is null) continue;
            var bitmapValue = this.EnsureImageBitmap(image);
            var (resolvedCol, resolvedRow) = buffer.Graphics.ResolvePosition(placement);
            var source = new SKRect(Math.Clamp(placement.X, 0, image.Width), Math.Clamp(placement.Y, 0, image.Height), Math.Clamp(placement.Width > 0 ? placement.X + placement.Width : image.Width, 0, image.Width), Math.Clamp(placement.Height > 0 ? placement.Y + placement.Height : image.Height, 0, image.Height));
            var width = placement.Columns > 0 ? placement.Columns * this.CellWidth : placement.Rows > 0 ? source.Width * placement.Rows * this.CellHeight / Math.Max(1, source.Height) : source.Width;
            var height = placement.Rows > 0 ? placement.Rows * this.CellHeight : placement.Columns > 0 ? source.Height * placement.Columns * this.CellWidth / Math.Max(1, source.Width) : source.Height;
            var offsetX = Math.Min(placement.OffsetX, this.CellWidth - 1); var offsetY = Math.Min(placement.OffsetY, this.CellHeight - 1);
            var target = new SKRect(x + resolvedCol * this.CellWidth + offsetX, y + (resolvedRow + buffer.ScrollOffset) * this.CellHeight + offsetY, x + resolvedCol * this.CellWidth + width + (placement.Columns > 0 ? 0 : offsetX), y + (resolvedRow + buffer.ScrollOffset) * this.CellHeight + height + (placement.Rows > 0 ? 0 : offsetY));
            if (source.Width > 0 && source.Height > 0) canvas.DrawBitmap(bitmapValue, source, target, new SKSamplingOptions(SKFilterMode.Linear), this.paint);
        }
    }

    private void UseBuffer(TerminalBuffer buffer)
    {
        if (ReferenceEquals(this.selectionBuffer, buffer)) return;
        this.snapshot.Reset();
        this.InvalidateRows();
        if (this.selectionBuffer is not null)
        {
            this.ClearSelection();
            foreach (var cache in this.images.Values) cache.Bitmap.Dispose();
            this.images.Clear();
        }
        else if (this.anchor is { } start && this.end is { } finish)
        {
            var origin = SelectionOrigin(buffer);
            this.anchor = (start.Column, start.Row + origin);
            this.end = (finish.Column, finish.Row + origin);
        }
        this.selectionBuffer = buffer;
    }

    // The sequence keeps selections on their lines when new output pushes them into history.
    private static long SelectionOrigin(TerminalBuffer buffer)
    {
        var (sequence, offset, _) = buffer.ScrollbackPosition;
        return sequence - offset;
    }

    private (int Start, int End) SelectionRange(int row, long origin, int? columns = null)
    {
        if (this.anchor is not { } start || this.end is not { } end) return default;
        var stableRow = row + origin;
        columns ??= this.snapshot.Columns;
        var width = columns.Value;
        if (this.blockSelection)
        {
            if (stableRow < Math.Min(start.Row, end.Row) || stableRow > Math.Max(start.Row, end.Row)) return default;
            var left = Math.Clamp(Math.Min(start.Column, end.Column), 0, width);
            var right = Math.Clamp(Math.Max(start.Column, end.Column), 0, width);
            if (left == right) right = Math.Min(width, left + 1);
            return (left, right);
        }
        if (end.Row < start.Row || end.Row == start.Row && end.Column < start.Column) (start, end) = (end, start);
        if (stableRow < start.Row || stableRow > end.Row) return default;
        var first = stableRow == start.Row ? Math.Clamp(start.Column, 0, width) : 0;
        var last = stableRow == end.Row ? Math.Clamp(end.Column, 0, width) : width;
        return (first, last);
    }

    private bool IsDecorative(CompactCell cell)
    {
        if (!cell.IsGrapheme)
        {
            return TerminalColorContrast.IsDecorative((int)cell.Code);
        }
        var text = this.snapshot.ResolveText(cell);
        return text.Length > 0 && TerminalColorContrast.IsDecorative(char.IsHighSurrogate(text[0]) && text.Length > 1 && char.IsLowSurrogate(text[1]) ? char.ConvertToUtf32(text[0], text[1]) : text[0]);
    }

    private SKColor Foreground(TerminalStyle style, TerminalPalette palette, TerminalProtocols protocols)
    {
        var bold = (style.Attributes & TerminalAttributes.Bold) != 0;
        if (style.Foreground is { } color)
        {
            var index = color.PaletteIndex;
            if (bold && this.boldAsBright && index is >= 0 and < 8) return Color(TerminalColor.FromIndex(index + 8), palette.Ansi, protocols);
            return Color(color, palette.Ansi, protocols);
        }
        var foreground = palette.Foreground;
        return bold && this.boldAsBright ? new SKColor((byte)Math.Min(255, foreground.Red + 35), (byte)Math.Min(255, foreground.Green + 35), (byte)Math.Min(255, foreground.Blue + 35)) : foreground;
    }

    private static SKColor Color(TerminalColor color, SKColor[]? ansi, TerminalProtocols protocols)
    {
        var index = color.PaletteIndex;
        if (index >= 0)
        {
            if (protocols.TryGetPaletteOverride(index, out var overridden)) return new(overridden.R, overridden.G, overridden.B);
            if (index < 16 && ansi is not null && index < ansi.Length) return ansi[index];
            color = TerminalColor.FromIndex(index);
        }
        return new(color.R, color.G, color.B);
    }

    private static SKFont Font(string? family, float size, SKFontStyle style)
    {
        var typeface = TerminalFontOptions.Match(family, style) ?? SKTypeface.Default;
        var font = new SKFont(typeface, size) { Subpixel = true, Edging = SKFontEdging.Antialias };
        if (TerminalFontOptions.IsBundled(family))
        {
            font.Embolden = style.Weight >= (int)SKFontStyleWeight.Bold;
            font.SkewX = style.Slant == SKFontStyleSlant.Upright ? 0 : -0.2f;
        }
        return font;
    }

    public void Dispose()
    {
        this.postShader.Dispose();
        this.shaderSurface?.Dispose();
        this.shaderSurface = null;
        this.backgroundImage?.Dispose();
        this.backgroundImage = null;
        this.shaper.Dispose();
        this.paint.Dispose();
        this.cellPaint.Dispose();
        this.font.Dispose();
        this.bold.Dispose();
        this.italic.Dispose();
        this.boldItalic.Dispose();
        foreach (var value in this.images.Values) value.Bitmap.Dispose();
        this.images.Clear();
        this.glyphs.Clear();
        foreach (var bitmap in this.rowBitmaps) bitmap?.Dispose();
        this.rowBitmaps = [];
        foreach (var picture in this.rowPictures) picture?.Dispose();
        this.rowPictures = [];
    }
}
