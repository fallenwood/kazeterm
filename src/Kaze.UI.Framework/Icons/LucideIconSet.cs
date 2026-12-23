namespace Kaze.UI.Framework.Icons;

using System.Collections.Concurrent;
using System.Globalization;
using System.Xml.Linq;
using SkiaSharp;

public static class LucideIconSet
{
    private static readonly ConcurrentDictionary<string, Icon> Icons = new(StringComparer.Ordinal);

    public static string Name(string value)
    {
        var name = new System.Text.StringBuilder();
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (char.IsUpper(character))
            {
                if (index > 0 && (char.IsLower(value[index - 1]) || char.IsDigit(value[index - 1]))) name.Append('-');
                name.Append(char.ToLowerInvariant(character));
            }
            else if (char.IsDigit(character) && index > 0 && char.IsLetter(value[index - 1])) name.Append('-').Append(character);
            else name.Append(character);
        }
        return name.ToString();
    }

    public static void Draw(SKCanvas canvas, string name, float x, float y, float size, SKColor color, float? minimumStroke = null)
    {
        if (size <= 0) return;
        var icon = Icons.GetOrAdd(name, Load);
        var scale = size / icon.Size;
        using var paint = new SKPaint
        {
            Color = color,
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = minimumStroke is { } minimum ? Math.Max(icon.StrokeWidth, minimum / scale) : icon.StrokeWidth,
            StrokeCap = SKStrokeCap.Round,
            StrokeJoin = SKStrokeJoin.Round
        };
        canvas.Save();
        canvas.Translate(x, y);
        canvas.Scale(scale);
        foreach (var path in icon.Paths) canvas.DrawPath(path, paint);
        canvas.Restore();
    }

    private static Icon Load(string name)
    {
        var resource = "Kaze.UI.Framework.Icons." + name + ".svg";
        using var stream = typeof(LucideIconSet).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException("Missing Lucide icon asset: " + name);
        var document = XDocument.Load(stream);
        var svg = document.Root ?? throw new InvalidDataException("Invalid Lucide icon asset: " + name);
        var size = Number(svg.Attribute("viewBox")?.Value.Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(2), 24);
        var stroke = Number(svg.Attribute("stroke-width")?.Value, 2);
        var paths = new List<SKPath>();
        foreach (var element in svg.Descendants())
        {
            var path = Path(element);
            if (path is not null) paths.Add(path);
        }
        if (paths.Count == 0) throw new InvalidDataException("Lucide icon asset contains no supported shapes: " + name);
        return new Icon(size, stroke, paths);
    }

    private static SKPath? Path(XElement element)
    {
        if (element.Name.LocalName == "path")
        {
            var data = (string?)element.Attribute("d");
            return data is null ? null : SKPath.ParseSvgPathData(data) ?? throw new InvalidDataException("Invalid Lucide path: " + data);
        }
        float Value(string name, float fallback = 0) => Number(element.Attribute(name)?.Value, fallback);
        using var path = new SKPathBuilder();
        switch (element.Name.LocalName)
        {
            case "circle": path.AddCircle(Value("cx"), Value("cy"), Value("r")); break;
            case "ellipse": path.AddOval(new SKRect(Value("cx") - Value("rx"), Value("cy") - Value("ry"), Value("cx") + Value("rx"), Value("cy") + Value("ry"))); break;
            case "rect":
                var x = Value("x"); var y = Value("y"); var width = Value("width"); var height = Value("height");
                var rx = Value("rx", Value("ry")); var ry = Value("ry", rx);
                if (rx > 0 || ry > 0) path.AddRoundRect(new SKRect(x, y, x + width, y + height), rx, ry);
                else path.AddRect(new SKRect(x, y, x + width, y + height));
                break;
            case "line": path.MoveTo(Value("x1"), Value("y1")); path.LineTo(Value("x2"), Value("y2")); break;
            case "polyline":
            case "polygon":
                var points = (element.Attribute("points")?.Value ?? "").Split([' ', ',', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries);
                for (var index = 0; index + 1 < points.Length; index += 2)
                {
                    if (index == 0) path.MoveTo(Number(points[index], 0), Number(points[index + 1], 0));
                    else path.LineTo(Number(points[index], 0), Number(points[index + 1], 0));
                }
                if (element.Name.LocalName == "polygon") path.Close();
                break;
            default: return null;
        }
        return path.Snapshot();
    }

    private static float Number(string? value, float fallback)
    {
        if (value is null) return fallback;
        return float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result)
            ? result : throw new InvalidDataException("Invalid Lucide SVG number: " + value);
    }

    private sealed record Icon(float Size, float StrokeWidth, IReadOnlyList<SKPath> Paths);
}
