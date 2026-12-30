namespace Kaze.Terminal.VT;

using System.Text;

/// <summary>Decodes DEC Sixel (DCS q) image streams into RGBA32 pixel buffers.</summary>
internal static class TerminalSixelDecoder
{
    public const int MaxDimension = 4096;

    public static bool TryDecode(string data, out int width, out int height, out byte[] pixels)
    {
        width = 0;
        height = 0;
        pixels = [];
        var qIndex = data.IndexOf('q');
        if (qIndex < 0) return false;

        var palette = CreateDefaultPalette();
        var activeColor = 0;
        var cursorX = 0;
        var cursorY = 0;
        var maxX = 0;
        var maxY = 0;
        var rasterWidth = 0;
        var rasterHeight = 0;
        var rows = new List<byte[]>();

        Span<int> args = stackalloc int[5];
        var index = qIndex + 1;
        while (index < data.Length)
        {
            var value = data[index++];
            if (value == '"')
            {
                // Raster attributes: "Pan;Pad;Ph;Pv
                var count = ParseParams(data, ref index, args[..4]);
                if (count >= 4)
                {
                    rasterWidth = Math.Clamp(args[2], 0, MaxDimension);
                    rasterHeight = Math.Clamp(args[3], 0, MaxDimension);
                }
            }
            else if (value == '#')
            {
                var count = ParseParams(data, ref index, args);
                if (count >= 1)
                {
                    var register = Math.Clamp(args[0], 0, 1023);
                    activeColor = register;
                    if (count >= 5)
                    {
                        if (args[1] == 2)
                        {
                            var r = (byte)Math.Clamp(args[2] * 255 / 100, 0, 255);
                            var g = (byte)Math.Clamp(args[3] * 255 / 100, 0, 255);
                            var b = (byte)Math.Clamp(args[4] * 255 / 100, 0, 255);
                            palette[register] = new(r, g, b);
                        }
                        else if (args[1] == 1)
                        {
                            palette[register] = HlsToRgb(args[2], args[3], args[4]);
                        }
                    }
                }
            }
            else if (value == '!')
            {
                var count = ParseParams(data, ref index, args[..1]);
                var repeat = count >= 1 && args[0] > 0 ? Math.Min(args[0], MaxDimension) : 1;
                if (index < data.Length)
                {
                    var sixel = data[index++];
                    if (sixel is >= '?' and <= '~')
                    {
                        Plot(sixel - '?', repeat, palette.GetValueOrDefault(activeColor, TerminalColor.Ansi[7]), rows, ref cursorX, cursorY, ref maxX, ref maxY);
                    }
                }
            }
            else if (value == '$')
            {
                cursorX = 0;
            }
            else if (value == '-')
            {
                cursorX = 0;
                cursorY += 6;
                if (cursorY >= MaxDimension) break;
            }
            else if (value is >= '?' and <= '~')
            {
                Plot(value - '?', 1, palette.GetValueOrDefault(activeColor, TerminalColor.Ansi[7]), rows, ref cursorX, cursorY, ref maxX, ref maxY);
            }
        }

        width = Math.Min(MaxDimension, Math.Max(rasterWidth, maxX));
        height = Math.Min(MaxDimension, Math.Max(rasterHeight, maxY));
        if (width <= 0 || height <= 0) return false;
        pixels = new byte[width * height * 4];
        for (var y = 0; y < Math.Min(height, rows.Count); y++)
        {
            var source = rows[y];
            var copyBytes = Math.Min(width * 4, source.Length);
            Buffer.BlockCopy(source, 0, pixels, y * width * 4, copyBytes);
        }
        return true;
    }

    private static void Plot(int bits, int repeat, TerminalColor color, List<byte[]> rows, ref int cursorX, int cursorY, ref int maxX, ref int maxY)
    {
        if (cursorX >= MaxDimension) return;
        var drawCount = Math.Min(repeat, MaxDimension - cursorX);
        if (bits != 0)
        {
            for (var bit = 0; bit < 6; bit++)
            {
                if ((bits & (1 << bit)) == 0) continue;
                var y = cursorY + bit;
                if (y >= MaxDimension) continue;
                while (rows.Count <= y) rows.Add([]);
                var requiredBytes = (cursorX + drawCount) * 4;
                if (rows[y].Length < requiredBytes)
                {
                    var grown = new byte[Math.Min(MaxDimension * 4, Math.Max(requiredBytes, Math.Max(64, rows[y].Length * 2)))];
                    Buffer.BlockCopy(rows[y], 0, grown, 0, rows[y].Length);
                    rows[y] = grown;
                }
                var row = rows[y];
                for (var step = 0; step < drawCount; step++)
                {
                    var offset = (cursorX + step) * 4;
                    row[offset] = color.R;
                    row[offset + 1] = color.G;
                    row[offset + 2] = color.B;
                    row[offset + 3] = 255;
                }
                if (y + 1 > maxY) maxY = y + 1;
            }
        }
        cursorX += drawCount;
        if (cursorX > maxX) maxX = cursorX;
    }

    private static int ParseParams(string data, ref int index, Span<int> output)
    {
        var count = 0;
        var value = 0;
        var hasDigits = false;
        while (index < data.Length)
        {
            var current = data[index];
            if (current is >= '0' and <= '9')
            {
                value = value * 10 + (current - '0');
                hasDigits = true;
                index++;
            }
            else if (current == ';')
            {
                if (count < output.Length) output[count++] = value;
                value = 0;
                hasDigits = false;
                index++;
            }
            else break;
        }
        if (hasDigits || count > 0)
        {
            if (count < output.Length) output[count++] = value;
        }
        return count;
    }

    private static Dictionary<int, TerminalColor> CreateDefaultPalette()
    {
        var palette = new Dictionary<int, TerminalColor>(16);
        for (var i = 0; i < TerminalColor.Ansi.Length; i++) palette[i] = TerminalColor.Ansi[i];
        return palette;
    }

    private static TerminalColor HlsToRgb(int hueDeg, int lightnessPct, int saturationPct)
    {
        // DEC Sixel HLS has hue offset by -120 degrees relative to standard HSL (0=blue, 120=red, 240=green)
        var h = ((hueDeg + 240) % 360 + 360) % 360 / 360.0;
        var l = Math.Clamp(lightnessPct, 0, 100) / 100.0;
        var s = Math.Clamp(saturationPct, 0, 100) / 100.0;
        if (s == 0)
        {
            var gray = (byte)Math.Round(l * 255);
            return new(gray, gray, gray);
        }
        var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
        var p = 2 * l - q;
        static byte Channel(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            double v;
            if (t < 1.0 / 6.0) v = p + (q - p) * 6 * t;
            else if (t < 0.5) v = q;
            else if (t < 2.0 / 3.0) v = p + (q - p) * (2.0 / 3.0 - t) * 6;
            else v = p;
            return (byte)Math.Clamp(Math.Round(v * 255), 0, 255);
        }
        return new(Channel(p, q, h + 1.0 / 3.0), Channel(p, q, h), Channel(p, q, h - 1.0 / 3.0));
    }
}
