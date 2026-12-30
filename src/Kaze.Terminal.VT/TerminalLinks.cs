namespace Kaze.Terminal.VT;

using System.Text;

public readonly record struct TerminalLinkRange(int Row, int Start, int End);
public readonly record struct TerminalLink(string Target, IReadOnlyList<TerminalLinkRange> Ranges);

public static class TerminalLinks
{
    public static TerminalLink? Find(TerminalBuffer buffer, int column, int row)
        => Find(buffer, column, row, null);

    public static TerminalLink? Find(TerminalBuffer buffer, int column, int row, IReadOnlyList<TerminalHintRule>? customRules)
    {
        if (column < 0 || column >= buffer.Columns || row < 0 || row >= buffer.Rows) return null;
        var cell = buffer.GetCell(column, row);
        if (cell.Width == 0 && column > 0) { column--; cell = buffer.GetCell(column, row); }
        if (cell.Hyperlink is { } explicitLink) return Valid(explicitLink) ? Explicit(buffer, column, row, explicitLink) : null;
        if (cell.Text is not { Length: > 0 } || char.IsWhiteSpace(cell.Text[0])) return null;
        if (Plain(buffer, column, row) is { } plain) return plain;
        if (customRules is { Count: > 0 })
        {
            foreach (var hint in TerminalHints.Scan(buffer, customRules))
            {
                if (hint.Kind != TerminalHintKind.Custom) continue;
                foreach (var range in hint.Ranges)
                    if (range.Row == row && column >= range.Start && column < range.End)
                        return new TerminalLink(hint.Target, hint.Ranges);
            }
        }
        // Also recognize file paths with :line[:col] (e.g. src/Foo.cs:42:10) on Ctrl+Click
        foreach (var hint in TerminalHints.Scan(buffer))
        {
            if (hint.Kind != TerminalHintKind.FilePath) continue;
            foreach (var range in hint.Ranges)
                if (range.Row == row && column >= range.Start && column < range.End)
                    return new TerminalLink(hint.Target, hint.Ranges);
        }
        return null;
    }

    private static TerminalLink? Explicit(TerminalBuffer buffer, int column, int row, string target)
    {
        var ranges = new List<TerminalLinkRange>();
        var (start, end) = (column, column + Math.Max(1, buffer.GetCell(column, row).Width));
        while (start > 0 && Matches(buffer, start - 1, row, target)) start--;
        while (end < buffer.Columns && Matches(buffer, end, row, target)) end += Math.Max(1, buffer.GetCell(end, row).Width);
        ranges.Add(new(row, start, end));

        for (var current = row - 1; current >= 0 && ranges[^1].Start == 0; current--)
        {
            var right = buffer.Columns;
            if (buffer.GetLineWrap(current - buffer.ScrollOffset).Padding) right--;
            while (right > 0 && buffer.GetCell(right - 1, current).Text is not { Length: > 0 } && buffer.GetCell(right - 1, current).Width != 0) right--;
            if (right == 0 || !Matches(buffer, right - 1, current, target)) break;
            var left = right - 1;
            while (left > 0 && Matches(buffer, left - 1, current, target)) left--;
            if (left > 0 && buffer.GetCell(left, current).Width == 0) left--;
            ranges.Add(new(current, left, right));
        }
        for (var current = row + 1; current < buffer.Rows; current++)
        {
            var previous = current - 1;
            var boundary = ranges[0].End;
            if (buffer.GetLineWrap(previous - buffer.ScrollOffset).Padding && boundary == buffer.Columns - 1) boundary++;
            if (boundary < buffer.Columns)
            {
                while (boundary < buffer.Columns && buffer.GetCell(boundary, previous).Text is not { Length: > 0 } && buffer.GetCell(boundary, previous).Width != 0) boundary++;
                if (boundary != buffer.Columns) break;
            }
            if (!Matches(buffer, 0, current, target)) break;
            var right = Math.Max(1, buffer.GetCell(0, current).Width);
            while (right < buffer.Columns && Matches(buffer, right, current, target)) right += Math.Max(1, buffer.GetCell(right, current).Width);
            ranges.Insert(0, new(current, 0, right));
        }
        return new(target, ranges.OrderBy(range => range.Row).ToArray());
    }

    private static bool Matches(TerminalBuffer buffer, int column, int row, string target)
    {
        var cell = buffer.GetCell(column, row);
        if (cell.Width == 0 && column > 0) cell = buffer.GetCell(column - 1, row);
        return cell.Hyperlink == target && cell.Text is { Length: > 0 };
    }

    private static TerminalLink? Plain(TerminalBuffer buffer, int column, int row)
    {
        var offset = buffer.ScrollOffset;
        var absolute = row - offset;
        var first = absolute;
        var last = absolute;
        while (first > -buffer.ScrollbackCount && buffer.GetLineWrap(first - 1).Wrapped) first--;
        while (last + 1 < buffer.Rows && buffer.GetLineWrap(last).Wrapped) last++;
        var text = new StringBuilder();
        var positions = new List<(int Row, int Column, int Width)>();
        var hovered = -1;
        for (var current = first; current <= last; current++)
        {
            var end = buffer.Columns;
            if (current < last && buffer.GetLineWrap(current).Padding) end--;
            for (var index = 0; index < end; index++)
            {
                var cell = buffer.GetCellAt(index, current);
                if (cell.Width == 0) continue;
                if (index == column && current == absolute) hovered = text.Length;
                if (cell.Text is not { Length: > 0 } || cell.Hyperlink is not null)
                {
                    text.Append('\0');
                    positions.Add((current + offset, index, Math.Max(1, cell.Width)));
                    continue;
                }
                foreach (var value in cell.Text)
                {
                    text.Append(value);
                    positions.Add((current + offset, index, Math.Max(1, cell.Width)));
                }
            }
        }
        var valueText = text.ToString();
        for (var index = 0; index < valueText.Length; index++)
        {
            var prefix = valueText.AsSpan(index).StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? 8 :
                valueText.AsSpan(index).StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? 7 :
                valueText.AsSpan(index).StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? 4 : 0;
            if (prefix == 0 || index > 0 && (char.IsLetterOrDigit(valueText[index - 1]) || valueText[index - 1] is '_' or '.' or '-' or '@')) continue;
            var end = index + prefix;
            while (end < valueText.Length && !Delimiter(valueText[end])) end++;
            while (end > index + prefix && Trim(valueText, index, end)) end--;
            if (end <= index + prefix || hovered < index || hovered >= end) continue;
            var target = valueText[index..end];
            if (prefix == 4) target = "https://" + target;
            if (!Valid(target)) continue;
            var ranges = new List<TerminalLinkRange>();
            for (var position = index; position < end; position++)
            {
                var (current, start, width) = positions[position];
                if (current < 0 || current >= buffer.Rows) continue;
                if (ranges.Count > 0 && ranges[^1].Row == current) ranges[^1] = ranges[^1] with { End = start + width };
                else ranges.Add(new(current, start, start + width));
            }
            return new(target, ranges);
        }
        return null;
    }

    private static bool Delimiter(char value) => char.IsWhiteSpace(value) || value is '\0' or '<' or '>' or '"' or '\'' or '`' or '|' or '\\';

    private static bool Trim(string text, int start, int end)
    {
        var value = text[end - 1];
        if (value is '.' or ',' or ';' or ':' or '!' or '?') return true;
        if (value is not (')' or ']' or '}')) return false;
        var opening = value switch { ')' => '(', ']' => '[', _ => '{' };
        var balance = 0;
        for (var index = start; index < end; index++)
        {
            if (text[index] == opening) balance++;
            else if (text[index] == value) balance--;
        }
        return balance < 0;
    }

    private static bool Valid(string target) => Uri.TryCreate(target, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Host.Length > 0;
}
