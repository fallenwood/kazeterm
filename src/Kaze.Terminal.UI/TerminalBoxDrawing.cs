namespace Kaze.Terminal.UI;

using SkiaSharp;

/// <summary>
/// Procedural vector rendering for Box Drawing (U+2500..U+257F), Block Elements (U+2580..U+259F),
/// Braille Patterns (U+2800..U+28FF), and Powerline symbols (U+E0B0..U+E0BF) so grid borders and
/// status bars align pixel-perfectly across fonts and DPI scales without gaps.
/// </summary>
internal static class TerminalBoxDrawing
{
    internal static bool IsCustomGlyph(int codepoint)
        => codepoint is (>= 0x2500 and <= 0x259F)
            or (>= 0x2800 and <= 0x28FF)
            or 0xE0B0 or 0xE0B1 or 0xE0B2 or 0xE0B3
            or 0xE0B4 or 0xE0B6 or 0xE0B8 or 0xE0BA or 0xE0BC or 0xE0BE;

    internal static bool TryDraw(SKCanvas canvas, int codepoint, float x, float y, float width, float height, SKColor color, SKPaint paint)
    {
        if (!IsCustomGlyph(codepoint)) return false;
        var rect = new SKRect(MathF.Round(x), MathF.Round(y), MathF.Round(x + width), MathF.Round(y + height));
        if (rect.Width <= 0 || rect.Height <= 0) return true;

        var prevColor = paint.Color;
        var prevStyle = paint.Style;
        var prevStroke = paint.StrokeWidth;
        var prevCap = paint.StrokeCap;
        var prevAa = paint.IsAntialias;
        try
        {
            paint.Color = color;
            paint.Style = SKPaintStyle.Fill;
            if (codepoint is >= 0x2580 and <= 0x259F)
                return DrawBlockElement(canvas, codepoint, rect, color, paint);
            if (codepoint is >= 0x2800 and <= 0x28FF)
                return DrawBraille(canvas, codepoint, rect, paint);
            if (codepoint is >= 0xE0B0 and <= 0xE0BF)
                return DrawPowerline(canvas, codepoint, rect, paint);
            return DrawBoxDrawing(canvas, codepoint, rect, paint);
        }
        finally
        {
            paint.Color = prevColor;
            paint.Style = prevStyle;
            paint.StrokeWidth = prevStroke;
            paint.StrokeCap = prevCap;
            paint.IsAntialias = prevAa;
        }
    }

    private static bool DrawBlockElement(SKCanvas canvas, int cp, SKRect r, SKColor color, SKPaint paint)
    {
        paint.IsAntialias = false;
        var w = r.Width;
        var h = r.Height;
        switch (cp)
        {
            case 0x2580: canvas.DrawRect(r.Left, r.Top, w, h * 0.5f, paint); return true; // Upper half
            case >= 0x2581 and <= 0x2588:
            {
                var frac = (cp - 0x2580) / 8f;
                var bh = MathF.Round(h * frac);
                canvas.DrawRect(r.Left, r.Bottom - bh, w, bh, paint);
                return true;
            }
            case >= 0x2589 and <= 0x258F:
            {
                var frac = (0x2590 - cp) / 8f;
                var bw = MathF.Round(w * frac);
                canvas.DrawRect(r.Left, r.Top, bw, h, paint);
                return true;
            }
            case 0x2590: // Right half
                canvas.DrawRect(r.Left + MathF.Round(w * 0.5f), r.Top, w - MathF.Round(w * 0.5f), h, paint);
                return true;
            case 0x2591: // Light shade
                paint.Color = color.WithAlpha((byte)(color.Alpha * 64 / 255));
                canvas.DrawRect(r, paint);
                return true;
            case 0x2592: // Medium shade
                paint.Color = color.WithAlpha((byte)(color.Alpha * 128 / 255));
                canvas.DrawRect(r, paint);
                return true;
            case 0x2593: // Dark shade
                paint.Color = color.WithAlpha((byte)(color.Alpha * 192 / 255));
                canvas.DrawRect(r, paint);
                return true;
            case 0x2594: // Upper one eighth
                canvas.DrawRect(r.Left, r.Top, w, MathF.Max(1f, MathF.Round(h / 8f)), paint);
                return true;
            case 0x2595: // Right one eighth
            {
                var bw = MathF.Max(1f, MathF.Round(w / 8f));
                canvas.DrawRect(r.Right - bw, r.Top, bw, h, paint);
                return true;
            }
            case >= 0x2596 and <= 0x259F: // Quadrants
            {
                var mask = QuadrantMask(cp);
                var mx = r.Left + MathF.Round(w * 0.5f);
                var my = r.Top + MathF.Round(h * 0.5f);
                if ((mask & 1) != 0) canvas.DrawRect(r.Left, r.Top, mx - r.Left, my - r.Top, paint);
                if ((mask & 2) != 0) canvas.DrawRect(mx, r.Top, r.Right - mx, my - r.Top, paint);
                if ((mask & 4) != 0) canvas.DrawRect(r.Left, my, mx - r.Left, r.Bottom - my, paint);
                if ((mask & 8) != 0) canvas.DrawRect(mx, my, r.Right - mx, r.Bottom - my, paint);
                return true;
            }
            default:
                return false;
        }
    }

    private static int QuadrantMask(int cp) => cp switch
    {
        0x2596 => 4,       // LL
        0x2597 => 8,       // LR
        0x2598 => 1,       // UL
        0x2599 => 1 | 4 | 8,
        0x259A => 1 | 8,
        0x259B => 1 | 2 | 4,
        0x259C => 1 | 2 | 8,
        0x259D => 2,       // UR
        0x259E => 2 | 4,
        0x259F => 2 | 4 | 8,
        _ => 0
    };

    private static bool DrawBraille(SKCanvas canvas, int cp, SKRect r, SKPaint paint)
    {
        var bits = cp - 0x2800;
        if (bits == 0) return true;
        paint.IsAntialias = true;
        var colStep = r.Width / 2f;
        var rowStep = r.Height / 4f;
        var radius = MathF.Max(0.8f, MathF.Min(colStep, rowStep) * 0.28f);
        // Unicode Braille dot positions: 1(0,0) 2(0,1) 3(0,2) 4(1,0) 5(1,1) 6(1,2) 7(0,3) 8(1,3)
        ReadOnlySpan<(int Col, int Row)> positions = [(0, 0), (0, 1), (0, 2), (1, 0), (1, 1), (1, 2), (0, 3), (1, 3)];
        for (var i = 0; i < 8; i++)
        {
            if ((bits & (1 << i)) == 0) continue;
            var cx = r.Left + (positions[i].Col + 0.5f) * colStep;
            var cy = r.Top + (positions[i].Row + 0.5f) * rowStep;
            canvas.DrawCircle(cx, cy, radius, paint);
        }
        return true;
    }

    private static bool DrawPowerline(SKCanvas canvas, int cp, SKRect r, SKPaint paint)
    {
        paint.IsAntialias = true;
        using var builder = new SKPathBuilder();
        switch (cp)
        {
            case 0xE0B0: // Right hard divider (filled triangle)
                builder.MoveTo(r.Left, r.Top);
                builder.LineTo(r.Right, r.MidY);
                builder.LineTo(r.Left, r.Bottom);
                builder.Close();
                using (var path = builder.Detach()) canvas.DrawPath(path, paint);
                return true;
            case 0xE0B1: // Right soft divider (chevron)
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = MathF.Max(1f, r.Width * 0.12f);
                builder.MoveTo(r.Left, r.Top);
                builder.LineTo(r.Right, r.MidY);
                builder.LineTo(r.Left, r.Bottom);
                using (var path = builder.Detach()) canvas.DrawPath(path, paint);
                return true;
            case 0xE0B2: // Left hard divider
                builder.MoveTo(r.Right, r.Top);
                builder.LineTo(r.Left, r.MidY);
                builder.LineTo(r.Right, r.Bottom);
                builder.Close();
                using (var path = builder.Detach()) canvas.DrawPath(path, paint);
                return true;
            case 0xE0B3: // Left soft divider
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = MathF.Max(1f, r.Width * 0.12f);
                builder.MoveTo(r.Right, r.Top);
                builder.LineTo(r.Left, r.MidY);
                builder.LineTo(r.Right, r.Bottom);
                using (var path = builder.Detach()) canvas.DrawPath(path, paint);
                return true;
            case 0xE0B4: // Right half circle
                builder.MoveTo(r.Left, r.Top);
                builder.ArcTo(new SKRect(r.Left - r.Width, r.Top, r.Right, r.Bottom), -90, 180, false);
                builder.Close();
                using (var path = builder.Detach()) canvas.DrawPath(path, paint);
                return true;
            case 0xE0B6: // Left half circle
                builder.MoveTo(r.Right, r.Bottom);
                builder.ArcTo(new SKRect(r.Left, r.Top, r.Right + r.Width, r.Bottom), 90, 180, false);
                builder.Close();
                using (var path = builder.Detach()) canvas.DrawPath(path, paint);
                return true;
            case 0xE0B8: // Lower-left triangle
                builder.MoveTo(r.Left, r.Top);
                builder.LineTo(r.Right, r.Bottom);
                builder.LineTo(r.Left, r.Bottom);
                builder.Close();
                using (var path = builder.Detach()) canvas.DrawPath(path, paint);
                return true;
            case 0xE0BA: // Lower-right triangle
                builder.MoveTo(r.Right, r.Top);
                builder.LineTo(r.Right, r.Bottom);
                builder.LineTo(r.Left, r.Bottom);
                builder.Close();
                using (var path = builder.Detach()) canvas.DrawPath(path, paint);
                return true;
            case 0xE0BC: // Upper-left triangle
                builder.MoveTo(r.Left, r.Top);
                builder.LineTo(r.Right, r.Top);
                builder.LineTo(r.Left, r.Bottom);
                builder.Close();
                using (var path = builder.Detach()) canvas.DrawPath(path, paint);
                return true;
            case 0xE0BE: // Upper-right triangle
                builder.MoveTo(r.Left, r.Top);
                builder.LineTo(r.Right, r.Top);
                builder.LineTo(r.Right, r.Bottom);
                builder.Close();
                using (var path = builder.Detach()) canvas.DrawPath(path, paint);
                return true;
            default:
                return false;
        }
    }

    // Weight encoding per arm: 0=None, 1=Light, 2=Heavy, 3=Double
    private static bool DrawBoxDrawing(SKCanvas canvas, int cp, SKRect r, SKPaint paint)
    {
        var light = MathF.Max(1f, MathF.Round(MathF.Min(r.Width, r.Height) * 0.1f));
        var heavy = MathF.Max(light + 1f, MathF.Round(light * 2f));
        var gap = MathF.Max(1f, light);
        var cx = MathF.Floor(r.Left + r.Width * 0.5f);
        var cy = MathF.Floor(r.Top + r.Height * 0.5f);

        // Rounded corners (U+256D..U+2570)
        if (cp is >= 0x256D and <= 0x2570)
        {
            paint.IsAntialias = true;
            paint.Style = SKPaintStyle.Stroke;
            paint.StrokeWidth = light;
            var rad = MathF.Min(r.Width, r.Height) * 0.45f;
            using var builder = new SKPathBuilder();
            switch (cp)
            {
                case 0x256D: // Down & Right
                    builder.MoveTo(r.Right, cy);
                    builder.LineTo(cx + rad, cy);
                    builder.QuadTo(cx, cy, cx, cy + rad);
                    builder.LineTo(cx, r.Bottom);
                    break;
                case 0x256E: // Down & Left
                    builder.MoveTo(r.Left, cy);
                    builder.LineTo(cx - rad, cy);
                    builder.QuadTo(cx, cy, cx, cy + rad);
                    builder.LineTo(cx, r.Bottom);
                    break;
                case 0x256F: // Up & Left
                    builder.MoveTo(r.Left, cy);
                    builder.LineTo(cx - rad, cy);
                    builder.QuadTo(cx, cy, cx, cy - rad);
                    builder.LineTo(cx, r.Top);
                    break;
                case 0x2570: // Up & Right
                    builder.MoveTo(r.Right, cy);
                    builder.LineTo(cx + rad, cy);
                    builder.QuadTo(cx, cy, cx, cy - rad);
                    builder.LineTo(cx, r.Top);
                    break;
            }
            using var path = builder.Detach();
            canvas.DrawPath(path, paint);
            return true;
        }

        // Diagonals (U+2571..U+2573)
        if (cp is >= 0x2571 and <= 0x2573)
        {
            paint.IsAntialias = true;
            paint.Style = SKPaintStyle.Stroke;
            paint.StrokeWidth = light;
            if (cp is 0x2571 or 0x2573) canvas.DrawLine(r.Right, r.Top, r.Left, r.Bottom, paint);
            if (cp is 0x2572 or 0x2573) canvas.DrawLine(r.Left, r.Top, r.Right, r.Bottom, paint);
            return true;
        }

        // Dashed horizontal / vertical lines
        if (cp is 0x2504 or 0x2505 or 0x2508 or 0x2509 or 0x254C or 0x254D)
        {
            paint.IsAntialias = false;
            var dashes = cp is 0x254C or 0x254D ? 2 : cp is 0x2504 or 0x2505 ? 3 : 4;
            var thick = (cp & 1) != 0 ? heavy : light;
            var seg = r.Width / (dashes * 2f);
            for (var i = 0; i < dashes; i++)
                canvas.DrawRect(r.Left + i * 2f * seg, cy - thick * 0.5f, MathF.Max(1f, seg * 1.2f), thick, paint);
            return true;
        }
        if (cp is 0x2506 or 0x2507 or 0x250A or 0x250B or 0x254E or 0x254F)
        {
            paint.IsAntialias = false;
            var dashes = cp is 0x254E or 0x254F ? 2 : cp is 0x2506 or 0x2507 ? 3 : 4;
            var thick = (cp & 1) != 0 ? heavy : light;
            var seg = r.Height / (dashes * 2f);
            for (var i = 0; i < dashes; i++)
                canvas.DrawRect(cx - thick * 0.5f, r.Top + i * 2f * seg, thick, MathF.Max(1f, seg * 1.2f), paint);
            return true;
        }

        var (left, right, up, down) = BoxArms(cp);
        if (left == 0 && right == 0 && up == 0 && down == 0) return false;

        paint.IsAntialias = false;
        var hasDoubleH = left == 3 || right == 3;
        var hasDoubleV = up == 3 || down == 3;
        var halfV = hasDoubleV ? gap + light * 0.5f : MathF.Max(up == 2 || down == 2 ? heavy : light, light) * 0.5f;
        var halfH = hasDoubleH ? gap + light * 0.5f : MathF.Max(left == 2 || right == 2 ? heavy : light, light) * 0.5f;

        if (left > 0) DrawHorizontalArm(canvas, r.Left, cx + (hasDoubleV && left != 3 ? 0 : halfV), cy, left, light, heavy, gap, paint);
        if (right > 0) DrawHorizontalArm(canvas, cx - (hasDoubleV && right != 3 ? 0 : halfV), r.Right, cy, right, light, heavy, gap, paint);
        if (up > 0) DrawVerticalArm(canvas, cx, r.Top, cy + (hasDoubleH && up != 3 ? 0 : halfH), up, light, heavy, gap, paint);
        if (down > 0) DrawVerticalArm(canvas, cx, cy - (hasDoubleH && down != 3 ? 0 : halfH), r.Bottom, down, light, heavy, gap, paint);
        return true;
    }

    private static void DrawHorizontalArm(SKCanvas canvas, float x0, float x1, float cy, int kind, float light, float heavy, float gap, SKPaint paint)
    {
        if (kind == 3)
        {
            canvas.DrawRect(x0, cy - gap - light * 0.5f, x1 - x0, light, paint);
            canvas.DrawRect(x0, cy + gap - light * 0.5f, x1 - x0, light, paint);
        }
        else
        {
            var t = kind == 2 ? heavy : light;
            canvas.DrawRect(x0, cy - t * 0.5f, x1 - x0, t, paint);
        }
    }

    private static void DrawVerticalArm(SKCanvas canvas, float cx, float y0, float y1, int kind, float light, float heavy, float gap, SKPaint paint)
    {
        if (kind == 3)
        {
            canvas.DrawRect(cx - gap - light * 0.5f, y0, light, y1 - y0, paint);
            canvas.DrawRect(cx + gap - light * 0.5f, y0, light, y1 - y0, paint);
        }
        else
        {
            var t = kind == 2 ? heavy : light;
            canvas.DrawRect(cx - t * 0.5f, y0, t, y1 - y0, paint);
        }
    }

    // Returns (Left, Right, Up, Down) arm weights: 0=none, 1=light, 2=heavy, 3=double.
    private static (int L, int R, int U, int D) BoxArms(int cp) => cp switch
    {
        0x2500 => (1, 1, 0, 0),
        0x2501 => (2, 2, 0, 0),
        0x2502 => (0, 0, 1, 1),
        0x2503 => (0, 0, 2, 2),
        0x250C => (0, 1, 0, 1),
        0x250D => (0, 2, 0, 1),
        0x250E => (0, 1, 0, 2),
        0x250F => (0, 2, 0, 2),
        0x2510 => (1, 0, 0, 1),
        0x2511 => (2, 0, 0, 1),
        0x2512 => (1, 0, 0, 2),
        0x2513 => (2, 0, 0, 2),
        0x2514 => (0, 1, 1, 0),
        0x2515 => (0, 2, 1, 0),
        0x2516 => (0, 1, 2, 0),
        0x2517 => (0, 2, 2, 0),
        0x2518 => (1, 0, 1, 0),
        0x2519 => (2, 0, 1, 0),
        0x251A => (1, 0, 2, 0),
        0x251B => (2, 0, 2, 0),
        0x251C => (0, 1, 1, 1),
        0x251D => (0, 2, 1, 1),
        0x251E => (0, 1, 2, 1),
        0x251F => (0, 1, 1, 2),
        0x2520 => (0, 1, 2, 2),
        0x2521 => (0, 2, 2, 1),
        0x2522 => (0, 2, 1, 2),
        0x2523 => (0, 2, 2, 2),
        0x2524 => (1, 0, 1, 1),
        0x2525 => (2, 0, 1, 1),
        0x2526 => (1, 0, 2, 1),
        0x2527 => (1, 0, 1, 2),
        0x2528 => (1, 0, 2, 2),
        0x2529 => (2, 0, 2, 1),
        0x252A => (2, 0, 1, 2),
        0x252B => (2, 0, 2, 2),
        0x252C => (1, 1, 0, 1),
        0x252D => (2, 1, 0, 1),
        0x252E => (1, 2, 0, 1),
        0x252F => (2, 2, 0, 1),
        0x2530 => (1, 1, 0, 2),
        0x2531 => (2, 1, 0, 2),
        0x2532 => (1, 2, 0, 2),
        0x2533 => (2, 2, 0, 2),
        0x2534 => (1, 1, 1, 0),
        0x2535 => (2, 1, 1, 0),
        0x2536 => (1, 2, 1, 0),
        0x2537 => (2, 2, 1, 0),
        0x2538 => (1, 1, 2, 0),
        0x2539 => (2, 1, 2, 0),
        0x253A => (1, 2, 2, 0),
        0x253B => (2, 2, 2, 0),
        0x253C => (1, 1, 1, 1),
        0x253D => (2, 1, 1, 1),
        0x253E => (1, 2, 1, 1),
        0x253F => (2, 2, 1, 1),
        0x2540 => (1, 1, 2, 1),
        0x2541 => (1, 1, 1, 2),
        0x2542 => (1, 1, 2, 2),
        0x2543 => (2, 1, 2, 1),
        0x2544 => (1, 2, 2, 1),
        0x2545 => (2, 1, 1, 2),
        0x2546 => (1, 2, 1, 2),
        0x2547 => (2, 2, 2, 1),
        0x2548 => (2, 2, 1, 2),
        0x2549 => (2, 1, 2, 2),
        0x254A => (1, 2, 2, 2),
        0x254B => (2, 2, 2, 2),
        0x2550 => (3, 3, 0, 0),
        0x2551 => (0, 0, 3, 3),
        0x2552 => (0, 3, 0, 1),
        0x2553 => (0, 1, 0, 3),
        0x2554 => (0, 3, 0, 3),
        0x2555 => (3, 0, 0, 1),
        0x2556 => (1, 0, 0, 3),
        0x2557 => (3, 0, 0, 3),
        0x2558 => (0, 3, 1, 0),
        0x2559 => (0, 1, 3, 0),
        0x255A => (0, 3, 3, 0),
        0x255B => (3, 0, 1, 0),
        0x255C => (1, 0, 3, 0),
        0x255D => (3, 0, 3, 0),
        0x255E => (0, 3, 1, 1),
        0x255F => (0, 1, 3, 3),
        0x2560 => (0, 3, 3, 3),
        0x2561 => (3, 0, 1, 1),
        0x2562 => (1, 0, 3, 3),
        0x2563 => (3, 0, 3, 3),
        0x2564 => (3, 3, 0, 1),
        0x2565 => (1, 1, 0, 3),
        0x2566 => (3, 3, 0, 3),
        0x2567 => (3, 3, 1, 0),
        0x2568 => (1, 1, 3, 0),
        0x2569 => (3, 3, 3, 0),
        0x256A => (3, 3, 1, 1),
        0x256B => (1, 1, 3, 3),
        0x256C => (3, 3, 3, 3),
        0x2574 => (1, 0, 0, 0),
        0x2575 => (0, 0, 1, 0),
        0x2576 => (0, 1, 0, 0),
        0x2577 => (0, 0, 0, 1),
        0x2578 => (2, 0, 0, 0),
        0x2579 => (0, 0, 2, 0),
        0x257A => (0, 2, 0, 0),
        0x257B => (0, 0, 0, 2),
        0x257C => (1, 2, 0, 0),
        0x257D => (0, 0, 1, 2),
        0x257E => (2, 1, 0, 0),
        0x257F => (0, 0, 2, 1),
        _ => (0, 0, 0, 0)
    };
}
