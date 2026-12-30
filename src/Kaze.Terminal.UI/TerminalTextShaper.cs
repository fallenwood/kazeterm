namespace Kaze.Terminal.UI;

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using HarfBuzzSharp;
using Kaze.Terminal.VT;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

internal sealed class TerminalTextShaper : IDisposable
{
    private readonly Dictionary<SKTypeface, SKShaper> shapers = [];
    private readonly Dictionary<SKTypeface, HbFontEntry> hbFonts = [];
    private readonly Dictionary<(int Codepoint, int Weight, int Width, SKFontStyleSlant Slant), SKTypeface> fallbacks = [];
    private readonly HashSet<(int Codepoint, int Weight, int Width, SKFontStyleSlant Slant)> missing = [];
    private readonly Dictionary<(SKFont Font, int Codepoint), (SKFont Resolved, ushort Glyph)> singleGlyphs = [];
    private readonly Dictionary<(SKTypeface Typeface, float Size, bool Bold, float Skew, string Text), SKTextBlob> blobs = [];
    private readonly List<SKFont> fonts = [];
    private readonly List<SKTypeface> explicitFallbacks = [];
    private readonly List<(int Start, int End, SKTypeface Typeface, float Scale)> codepointMaps = [];
    private readonly List<Feature> parsedFeatures = [];
    private readonly List<string> featureSpecs = [];
    private readonly StringBuilder text = new();
    private readonly List<int> columns = [];
    private readonly List<ushort> glyphs = [];
    private readonly List<SKPoint> points = [];
    private readonly HarfBuzzSharp.Buffer hbBuffer = new();
    private bool ligaturesEnabled = true;

    internal bool LigaturesEnabled => this.ligaturesEnabled;
    internal IReadOnlyList<string> FontFeatures => this.featureSpecs;
    internal int CodepointMapCount => this.codepointMaps.Count;

    internal void SetFallbackFamilies(IReadOnlyList<string> families)
    {
        foreach (var tf in this.explicitFallbacks) tf.Dispose();
        this.explicitFallbacks.Clear();
        this.singleGlyphs.Clear();
        this.missing.Clear();
        for (var i = 0; i < families.Count; i++)
        {
            var name = families[i]?.Trim();
            if (string.IsNullOrEmpty(name)) continue;
            var matched = TerminalFontOptions.Match(name, SKFontStyle.Normal);
            if (matched is not null) this.explicitFallbacks.Add(matched);
        }
    }

    internal void SetCodepointMap(IReadOnlyList<TerminalFontCodepointRange> ranges)
    {
        foreach (var entry in this.codepointMaps) entry.Typeface.Dispose();
        this.codepointMaps.Clear();
        this.singleGlyphs.Clear();
        this.missing.Clear();
        foreach (var blob in this.blobs.Values) blob.Dispose();
        this.blobs.Clear();
        for (var i = 0; i < ranges.Count; i++)
        {
            var range = ranges[i];
            if (string.IsNullOrWhiteSpace(range.Family)) continue;
            var matched = TerminalFontOptions.Match(range.Family.Trim(), SKFontStyle.Normal);
            if (matched is not null)
                this.codepointMaps.Add((range.Start, range.End, matched, Math.Clamp(range.Scale, 0.5f, 2f)));
        }
    }

    internal static bool IsEmojiCodepoint(int codepoint)
        => codepoint is (>= 0x1F300 and <= 0x1FAFF)
            or (>= 0x2600 and <= 0x27BF)
            or (>= 0x1F1E6 and <= 0x1F1FF)
            or 0x231A or 0x231B or (>= 0x23E9 and <= 0x23F3) or (>= 0x23F8 and <= 0x23FA)
            or 0x25FD or 0x25FE or 0x2B50 or 0x2B55;

    internal static bool IsNerdFontSymbol(int codepoint)
        => codepoint is (>= 0xE000 and <= 0xF8FF)
            or (>= 0xF0000 and <= 0xFFFFD)
            or (>= 0x100000 and <= 0x10FFFD)
            or (>= 0x23FB and <= 0x23FE)
            or 0x2B58;

    private SKFont? TryMatchCodepointMap(SKFont primaryFont, int codepoint)
    {
        for (var i = 0; i < this.codepointMaps.Count; i++)
        {
            var entry = this.codepointMaps[i];
            if (codepoint < entry.Start || codepoint > entry.End) continue;
            var candidate = this.GetOrCreateFallbackFont(primaryFont, entry.Typeface, entry.Scale);
            if (candidate.GetGlyph(codepoint) != 0) return candidate;
        }
        return null;
    }

    internal void SetFeatures(bool ligatures, IReadOnlyList<string> features)
    {
        this.ligaturesEnabled = ligatures;
        this.featureSpecs.Clear();
        this.parsedFeatures.Clear();
        if (!ligatures)
        {
            this.parsedFeatures.Add(new Feature(Tag.Parse("calt"), 0));
            this.parsedFeatures.Add(new Feature(Tag.Parse("liga"), 0));
            this.parsedFeatures.Add(new Feature(Tag.Parse("clig"), 0));
        }
        for (var i = 0; i < features.Count; i++)
        {
            var spec = features[i]?.Trim();
            if (string.IsNullOrEmpty(spec)) continue;
            this.featureSpecs.Add(spec);
            if (Feature.TryParse(spec, out var parsed)) this.parsedFeatures.Add(parsed);
        }
        foreach (var blob in this.blobs.Values) blob.Dispose();
        this.blobs.Clear();
    }

    internal static bool IsLigatureTrigger(char c)
        => c is '!' or '#' or '$' or '%' or '&' or '*' or '+' or '-' or '.' or '/' or ':' or ';' or '<' or '=' or '>' or '?' or '@' or '\\' or '^' or '|' or '~';

    internal ushort Glyph(SKFont font, char value)
    {
        var glyph = font.GetGlyph(value);
        if (glyph != 0) return glyph;
        var typeface = font.Typeface ?? SKTypeface.Default;
        var shaper = this.Shaper(typeface);
        var result = shaper.Shape(value.ToString(), font);
        return result.Codepoints.Length > 0 && result.Codepoints[0] <= ushort.MaxValue ? (ushort)result.Codepoints[0] : (ushort)0;
    }

    internal bool TryResolveSingleGlyph(SKFont font, int codepoint, out SKFont resolvedFont, out ushort glyph)
    {
        if (ScriptCodepoint(codepoint) != 0)
        {
            resolvedFont = font;
            glyph = 0;
            return false;
        }
        var key = (font, codepoint);
        if (this.singleGlyphs.TryGetValue(key, out var cached))
        {
            resolvedFont = cached.Resolved;
            glyph = cached.Glyph;
            return glyph != 0;
        }

        // 1. Check explicit per-codepoint-range font overrides first (overrides primary font, Ghostty font-codepoint-map style).
        if (this.TryMatchCodepointMap(font, codepoint) is { } mappedFont)
        {
            resolvedFont = mappedFont;
            glyph = mappedFont.GetGlyph(codepoint);
            this.CacheSingleGlyph(key, resolvedFont, glyph);
            return true;
        }

        glyph = font.GetGlyph(codepoint);
        if (glyph != 0)
        {
            resolvedFont = font;
            this.CacheSingleGlyph(key, resolvedFont, glyph);
            return true;
        }

        // 2. Check explicit user-configured fallback font list (e.g. CJK / Emoji / Nerd Font).
        var isSymbolOrEmoji = IsEmojiCodepoint(codepoint) || IsNerdFontSymbol(codepoint);
        for (var i = 0; i < this.explicitFallbacks.Count; i++)
        {
            var explicitFace = this.explicitFallbacks[i];
            var candidate = this.GetOrCreateFallbackFont(font, explicitFace, isSymbolOrEmoji ? ComputeMetricScale(font, explicitFace) : 1f);
            var candidateGlyph = candidate.GetGlyph(codepoint);
            if (candidateGlyph != 0)
            {
                resolvedFont = candidate;
                glyph = candidateGlyph;
                this.CacheSingleGlyph(key, resolvedFont, glyph);
                return true;
            }
        }

        var primary = font.Typeface ?? SKTypeface.Default;
        var weight = font.Embolden ? (int)SKFontStyleWeight.Bold : primary.FontStyle.Weight;
        var width = primary.FontStyle.Width;
        var slant = font.SkewX != 0 ? SKFontStyleSlant.Italic : primary.FontStyle.Slant;
        var fallbackKey = (codepoint, weight, width, slant);
        if (this.missing.Contains(fallbackKey))
        {
            resolvedFont = font;
            this.CacheSingleGlyph(key, font, 0);
            return false;
        }

        if (!this.fallbacks.TryGetValue(fallbackKey, out var fallback))
        {
            foreach (var existing in this.fonts)
            {
                if (existing.Size == font.Size && existing.Embolden == font.Embolden && existing.SkewX == font.SkewX)
                {
                    var existingGlyph = existing.GetGlyph(codepoint);
                    if (existingGlyph != 0)
                    {
                        resolvedFont = existing;
                        glyph = existingGlyph;
                        this.CacheSingleGlyph(key, resolvedFont, glyph);
                        return true;
                    }
                }
            }
            using var style = new SKFontStyle(weight, width, slant);
            fallback = SKFontManager.Default.MatchCharacter(primary.FamilyName, style, [], codepoint);
            if (fallback is null)
            {
                if (this.missing.Count < 4096) this.missing.Add(fallbackKey);
                resolvedFont = font;
                this.CacheSingleGlyph(key, font, 0);
                return false;
            }
            this.fallbacks.Add(fallbackKey, fallback);
        }

        resolvedFont = this.GetOrCreateFallbackFont(font, fallback, isSymbolOrEmoji ? ComputeMetricScale(font, fallback) : 1f);
        glyph = resolvedFont.GetGlyph(codepoint);
        this.CacheSingleGlyph(key, resolvedFont, glyph);
        return glyph != 0;
    }

    /// <summary>
    /// Shapes an ASCII run with HarfBuzz + configured OpenType features (ligatures, calt, ss01, etc.)
    /// into positioned glyph IDs anchored to exact terminal cell columns.
    /// </summary>
    internal bool TryShapeAsciiRun(SKFont font, ReadOnlySpan<char> chars, float startX, float baselineY, float cellWidth, List<ushort> outGlyphs, List<SKPoint> outPositions)
    {
        if (chars.IsEmpty) return false;
        var typeface = font.Typeface ?? SKTypeface.Default;
        var entry = this.GetHbFont(typeface);
        if (entry is null) return false;

        this.hbBuffer.ClearContents();
        this.hbBuffer.AddUtf16(chars);
        this.hbBuffer.GuessSegmentProperties();
        entry.Font.Shape(this.hbBuffer, this.parsedFeatures, null);
        var infos = this.hbBuffer.GetGlyphInfoSpan();
        var positions = this.hbBuffer.GetGlyphPositionSpan();
        if (infos.Length == 0) return false;

        var scale = font.Size / MathF.Max(1f, entry.UnitsPerEm);
        var prevCluster = -1;
        var clusterAdvanceX = 0f;
        for (var i = 0; i < infos.Length; i++)
        {
            var gid = infos[i].Codepoint;
            var cluster = (int)infos[i].Cluster;
            if ((uint)cluster >= (uint)chars.Length) continue;
            if (chars[cluster] == ' ' && gid == font.GetGlyph(' ')) continue;
            if (cluster != prevCluster)
            {
                prevCluster = cluster;
                clusterAdvanceX = 0f;
            }
            var pos = positions[i];
            var gx = startX + cluster * cellWidth + clusterAdvanceX + pos.XOffset * scale;
            var gy = baselineY - pos.YOffset * scale;
            if (gid <= ushort.MaxValue)
            {
                outGlyphs.Add((ushort)gid);
                outPositions.Add(new SKPoint(gx, gy));
            }
            clusterAdvanceX += pos.XAdvance * scale;
        }
        return true;
    }

    private HbFontEntry? GetHbFont(SKTypeface typeface)
    {
        if (this.hbFonts.TryGetValue(typeface, out var cached)) return cached;
        var stream = typeface.OpenStream(out var ttcIndex);
        if (stream is null) return null;
        try
        {
            var length = stream.Length;
            if (length <= 0) return null;
            var data = new byte[length];
            var read = stream.Read(data, length);
            if (read <= 0) return null;
            var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
            var blob = new Blob(handle.AddrOfPinnedObject(), read, MemoryMode.ReadOnly, () => handle.Free());
            var face = new Face(blob, (uint)Math.Max(0, ttcIndex));
            var hbFont = new Font(face);
            hbFont.SetFunctionsOpenType();
            var upem = face.UnitsPerEm > 0 ? face.UnitsPerEm : 1000;
            hbFont.SetScale(upem, upem);
            var entry = new HbFontEntry(blob, face, hbFont, upem);
            this.hbFonts[typeface] = entry;
            return entry;
        }
        finally
        {
            stream.Dispose();
        }
    }

    private void CacheSingleGlyph((SKFont Font, int Codepoint) key, SKFont resolved, ushort glyph)
    {
        if (this.singleGlyphs.Count >= 16384) this.singleGlyphs.Clear();
        this.singleGlyphs[key] = (resolved, glyph);
    }

    private SKFont GetOrCreateFallbackFont(SKFont font, SKTypeface fallback, float metricScale = 1f)
    {
        var targetSize = MathF.Max(4f, MathF.Round(font.Size * metricScale * 4f) / 4f);
        foreach (var existing in this.fonts)
        {
            if ((ReferenceEquals(existing.Typeface, fallback) || existing.Typeface?.FamilyName == fallback.FamilyName && existing.Typeface?.FontStyle == fallback.FontStyle)
                && MathF.Abs(existing.Size - targetSize) < 0.05f && existing.Embolden == font.Embolden && existing.SkewX == font.SkewX)
            {
                return existing;
            }
        }
        var selected = new SKFont(fallback, targetSize) { Subpixel = font.Subpixel, Edging = font.Edging, Embolden = font.Embolden, SkewX = font.SkewX };
        this.fonts.Add(selected);
        return selected;
    }

    /// <summary>
    /// Computes an alignment scale factor so fallback fonts (Color Emoji, Nerd Font icons, CJK)
    /// match the primary monospace font's vertical metrics without overflowing cell boundaries.
    /// </summary>
    internal static float ComputeMetricScale(SKFont primary, SKTypeface fallback)
    {
        var primaryMetrics = primary.Metrics;
        var primaryHeight = primaryMetrics.Descent - primaryMetrics.Ascent;
        if (primaryHeight <= 0.1f) return 1f;
        using var probe = new SKFont(fallback, primary.Size);
        var fbMetrics = probe.Metrics;
        var fbHeight = fbMetrics.Descent - fbMetrics.Ascent;
        if (fbHeight <= 0.1f) return 1f;
        var ratio = primaryHeight / fbHeight;
        // Only gently clamp oversized/undersized fallback metrics (e.g. Color Emoji / Symbols Nerd Font)
        return Math.Clamp(ratio, 0.72f, 1.15f);
    }

    internal static int ScriptCodepoint(int value)
    {
        if (value < 0x0590) return 0;
        if (value is >= 0x0590 and <= 0x05ff) return 1;
        if (value is >= 0x0600 and <= 0x06ff or >= 0x0750 and <= 0x077f or >= 0x08a0 and <= 0x08ff or >= 0xfb50 and <= 0xfdff or >= 0xfe70 and <= 0xfeff) return 2;
        if (value is >= 0x0900 and <= 0x097f) return 3;
        if (value is >= 0x0980 and <= 0x09ff) return 4;
        if (value is >= 0x0a00 and <= 0x0a7f) return 5;
        if (value is >= 0x0a80 and <= 0x0aff) return 6;
        if (value is >= 0x0b00 and <= 0x0b7f) return 7;
        if (value is >= 0x0b80 and <= 0x0bff) return 8;
        if (value is >= 0x0c00 and <= 0x0c7f) return 9;
        if (value is >= 0x0c80 and <= 0x0cff) return 10;
        if (value is >= 0x0d00 and <= 0x0d7f) return 11;
        if (value is >= 0x0e00 and <= 0x0e7f) return 12;
        if (value is >= 0x0e80 and <= 0x0eff) return 13;
        if (value is >= 0x1000 and <= 0x109f) return 14;
        if (value is >= 0x1780 and <= 0x17ff) return 15;
        return 0;
    }

    internal static int Script(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            var script = ScriptCodepoint(rune.Value);
            if (script != 0) return script;
        }
        return 0;
    }

    internal void DrawRun(SKCanvas canvas, SKFont font, IReadOnlyList<(string Text, int Column)> cells, float x, float y, float cellWidth, SKPaint paint)
    {
        this.text.Clear();
        this.columns.Clear();
        foreach (var (text, column) in cells)
        {
            this.text.Append(text);
            for (var index = 0; index < text.Length; index++) this.columns.Add(column);
        }
        var value = this.text.ToString();
        var selected = this.Font(font, value);
        var typeface = selected.Typeface ?? SKTypeface.Default;
        var result = this.Shaper(typeface).Shape(value, selected);
        this.glyphs.Clear();
        this.points.Clear();
        var previous = -1;
        var origin = 0f;
        for (var index = 0; index < result.Codepoints.Length; index++)
        {
            var cluster = (int)result.Clusters[index];
            if ((uint)cluster >= (uint)this.columns.Count) continue;
            var point = result.Points[index];
            if (cluster != previous) { previous = cluster; origin = point.X; }
            this.glyphs.Add(result.Codepoints[index] <= ushort.MaxValue ? (ushort)result.Codepoints[index] : (ushort)0);
            this.points.Add(new(x + this.columns[cluster] * cellWidth + point.X - origin, y + point.Y));
        }
        if (this.glyphs.Count == 0) return;
        using var builder = new SKTextBlobBuilder();
        builder.AddPositionedRun(CollectionsMarshal.AsSpan(this.glyphs), selected, CollectionsMarshal.AsSpan(this.points));
        using var blob = builder.Build();
        if (blob is not null) canvas.DrawText(blob, 0, 0, paint);
    }

    internal void Draw(SKCanvas canvas, SKFont font, string text, float x, float y, SKPaint paint)
    {
        var selected = this.Font(font, text);
        var typeface = selected.Typeface ?? SKTypeface.Default;
        var key = (typeface, selected.Size, selected.Embolden, selected.SkewX, text);
        if (!this.blobs.TryGetValue(key, out var blob))
        {
            var result = this.Shaper(typeface).Shape(text, selected);
            var glyphs = new ushort[result.Codepoints.Length];
            for (var index = 0; index < glyphs.Length; index++) glyphs[index] = result.Codepoints[index] <= ushort.MaxValue ? (ushort)result.Codepoints[index] : (ushort)0;
            using var builder = new SKTextBlobBuilder();
            builder.AddPositionedRun(glyphs, selected, result.Points);
            blob = builder.Build();
            if (blob is null) return;
            if (this.blobs.Count >= 4096)
            {
                foreach (var old in this.blobs.Values) old.Dispose();
                this.blobs.Clear();
            }
            this.blobs.Add(key, blob);
        }
        canvas.DrawText(blob, x, y, paint);
    }

    private SKFont Font(SKFont font, string text)
    {
        var primary = font.Typeface ?? SKTypeface.Default;
        foreach (var rune in text.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format or UnicodeCategory.Control) continue;
            if (this.TryMatchCodepointMap(font, rune.Value) is { } mapped) return mapped;
            var isSymbolOrEmoji = IsEmojiCodepoint(rune.Value) || IsNerdFontSymbol(rune.Value);
            if (!isSymbolOrEmoji && font.GetGlyph(rune.Value) != 0) continue;
            if (isSymbolOrEmoji && font.GetGlyph(rune.Value) != 0 && !text.Contains('\uFE0F') && !text.Contains('\u200D')) continue;
            for (var i = 0; i < this.explicitFallbacks.Count; i++)
            {
                var candidate = this.GetOrCreateFallbackFont(font, this.explicitFallbacks[i], isSymbolOrEmoji ? ComputeMetricScale(font, this.explicitFallbacks[i]) : 1f);
                if (candidate.GetGlyph(rune.Value) != 0) return candidate;
            }
            var weight = font.Embolden ? (int)SKFontStyleWeight.Bold : primary.FontStyle.Weight;
            var width = primary.FontStyle.Width;
            var slant = font.SkewX != 0 ? SKFontStyleSlant.Italic : primary.FontStyle.Slant;
            var key = (rune.Value, weight, width, slant);
            if (this.missing.Contains(key)) continue;
            if (!this.fallbacks.TryGetValue(key, out var fallback))
            {
                using var style = new SKFontStyle(weight, width, slant);
                fallback = SKFontManager.Default.MatchCharacter(primary.FamilyName, style, [], rune.Value);
                if (fallback is null) { if (this.missing.Count < 4096) this.missing.Add(key); continue; }
                this.fallbacks.Add(key, fallback);
            }
            return this.GetOrCreateFallbackFont(font, fallback, isSymbolOrEmoji ? ComputeMetricScale(font, fallback) : 1f);
        }
        return font;
    }

    private SKShaper Shaper(SKTypeface typeface)
    {
        if (!this.shapers.TryGetValue(typeface, out var shaper)) this.shapers[typeface] = shaper = new SKShaper(typeface);
        return shaper;
    }

    internal void Clear()
    {
        this.singleGlyphs.Clear();
        foreach (var blob in this.blobs.Values) blob.Dispose();
        this.blobs.Clear();
        foreach (var shaper in this.shapers.Values) shaper.Dispose();
        this.shapers.Clear();
        foreach (var hb in this.hbFonts.Values) hb.Dispose();
        this.hbFonts.Clear();
        foreach (var font in this.fonts) font.Dispose();
        this.fonts.Clear();
        foreach (var fallback in this.fallbacks.Values) fallback.Dispose();
        this.fallbacks.Clear();
        this.missing.Clear();
    }

    public void Dispose()
    {
        this.Clear();
        foreach (var tf in this.explicitFallbacks) tf.Dispose();
        this.explicitFallbacks.Clear();
        foreach (var entry in this.codepointMaps) entry.Typeface.Dispose();
        this.codepointMaps.Clear();
        this.hbBuffer.Dispose();
    }

    private sealed class HbFontEntry(Blob blob, Face face, Font font, int unitsPerEm) : IDisposable
    {
        public Font Font { get; } = font;
        public int UnitsPerEm { get; } = unitsPerEm;

        public void Dispose()
        {
            this.Font.Dispose();
            face.Dispose();
            blob.Dispose();
        }
    }
}
