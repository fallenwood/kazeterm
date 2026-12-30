namespace Kaze.Terminal.VT;

using System.Text;
using System.Text.RegularExpressions;

public enum TerminalHintKind : byte
{
    Url = 0,
    FilePath = 1,
    GitHash = 2,
    Custom = 3
}

public sealed record TerminalHintRule(string Name, string Pattern, string Action = "open", string? Prefix = null);

public readonly record struct TerminalHint(
    string Label,
    string Text,
    string Target,
    TerminalHintKind Kind,
    string Action,
    IReadOnlyList<TerminalLinkRange> Ranges);

/// <summary>
/// Scans the visible terminal viewport for URLs, file paths (including <c>path:line:col</c>),
/// Git commit hashes, OSC 8 hyperlinks, and custom regex rules, assigning short keyboard hint labels.
/// </summary>
public static partial class TerminalHints
{
    public const string DefaultAlphabet = "asdfjklghqweruiopzxcvbnm";

    // File path with optional :line or :line:col (Unix paths, relative paths, Windows drive paths)
    [GeneratedRegex(@"(?:[A-Za-z]:\\(?:[^\s<>""'`|:*?]+\\)*[^\s<>""'`|:*?]+|(?:\.{0,2}/|~/)(?:[^\s<>""'`|:]+/)*[^\s<>""'`|:]+|[A-Za-z0-9_.-]+(?:/[A-Za-z0-9_.-]+)+)(?::\d+(?::\d+)?)?", RegexOptions.Compiled)]
    private static partial Regex FilePathRegex();

    // Git commit SHA (7..40 lowercase hex chars, bounded by non-hex)
    [GeneratedRegex(@"(?<![0-9a-fA-F])[0-9a-f]{7,40}(?![0-9a-fA-F])", RegexOptions.Compiled)]
    private static partial Regex GitHashRegex();

    // URL regex for full-viewport scanning
    [GeneratedRegex(@"(?:https?://|www\.)[^\s<>""'`|\\]+", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();

    public static IReadOnlyList<TerminalHint> Scan(
        TerminalBuffer buffer,
        IReadOnlyList<TerminalHintRule>? customRules = null,
        string? alphabet = null)
    {
        var matches = new List<(string Text, string Target, TerminalHintKind Kind, string Action, List<TerminalLinkRange> Ranges, int SortRow, int SortCol)>();
        var occupied = new HashSet<(int Row, int Start, int End)>();

        // 1. Collect explicit OSC 8 hyperlinks on visible rows
        for (var row = 0; row < buffer.Rows; row++)
        {
            var col = 0;
            while (col < buffer.Columns)
            {
                var cell = buffer.GetCell(col, row);
                if (cell.Hyperlink is { Length: > 0 } target)
                {
                    var start = col;
                    var textBuilder = new StringBuilder();
                    while (col < buffer.Columns && buffer.GetCell(col, row).Hyperlink == target)
                    {
                        var c = buffer.GetCell(col, row);
                        if (c.Text is { Length: > 0 }) textBuilder.Append(c.Text);
                        col += Math.Max(1, c.Width);
                    }
                    var range = new TerminalLinkRange(row, start, col);
                    if (occupied.Add((row, start, col)))
                        matches.Add((textBuilder.ToString(), target, TerminalHintKind.Url, "open", [range], row, start));
                    continue;
                }
                col += Math.Max(1, cell.Width);
            }
        }

        // 2. Build logical lines across the visible viewport (handling soft-wrapped lines)
        var logicalRow = 0;
        while (logicalRow < buffer.Rows)
        {
            var startRow = logicalRow;
            var endRow = logicalRow;
            while (endRow + 1 < buffer.Rows && buffer.GetLineWrap(endRow - buffer.ScrollOffset).Wrapped)
                endRow++;
            logicalRow = endRow + 1;

            var sb = new StringBuilder();
            var map = new List<(int Row, int Col, int Width)>();
            for (var r = startRow; r <= endRow; r++)
            {
                var limit = buffer.Columns;
                if (r < endRow && buffer.GetLineWrap(r - buffer.ScrollOffset).Padding) limit--;
                for (var c = 0; c < limit; c++)
                {
                    var cell = buffer.GetCell(c, r);
                    if (cell.Width == 0) continue;
                    if (cell.Text is not { Length: > 0 })
                    {
                        sb.Append(' ');
                        map.Add((r, c, Math.Max(1, cell.Width)));
                    }
                    else
                    {
                        foreach (var ch in cell.Text)
                        {
                            sb.Append(ch);
                            map.Add((r, c, Math.Max(1, cell.Width)));
                        }
                    }
                }
            }
            var lineText = sb.ToString();
            if (string.IsNullOrWhiteSpace(lineText)) continue;

            // 2a. Custom user regex rules first (highest priority)
            if (customRules is { Count: > 0 })
            {
                foreach (var rule in customRules)
                {
                    if (string.IsNullOrWhiteSpace(rule.Pattern)) continue;
                    Regex regex;
                    try { regex = new Regex(rule.Pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50)); }
                    catch (ArgumentException) { continue; }
                    try
                    {
                        foreach (Match m in regex.Matches(lineText))
                        {
                            if (!m.Success || m.Length == 0) continue;
                            var target = string.IsNullOrEmpty(rule.Prefix) ? m.Value : rule.Prefix + m.Value;
                            TryAddMatch(matches, occupied, map, m.Index, m.Length, m.Value, target, TerminalHintKind.Custom, rule.Action);
                        }
                    }
                    catch (RegexMatchTimeoutException) { }
                }
            }

            // 2b. URLs
            foreach (Match m in UrlRegex().Matches(lineText))
            {
                if (!m.Success || m.Length == 0) continue;
                var end = m.Index + m.Length;
                while (end > m.Index && ShouldTrimTrailing(lineText, m.Index, end)) end--;
                var len = end - m.Index;
                if (len <= 4) continue;
                var raw = lineText.Substring(m.Index, len);
                var target = raw.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + raw : raw;
                if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) || uri.Host.Length == 0) continue;
                TryAddMatch(matches, occupied, map, m.Index, len, raw, target, TerminalHintKind.Url, "open");
            }

            // 2c. File paths (including path:line:col)
            foreach (Match m in FilePathRegex().Matches(lineText))
            {
                if (!m.Success || m.Length < 3) continue;
                var end = m.Index + m.Length;
                while (end > m.Index && lineText[end - 1] is '.' or ',' or ';' or ')' or ']' or '}' or '!' or '?') end--;
                var len = end - m.Index;
                if (len < 3) continue;
                var raw = lineText.Substring(m.Index, len);
                // Exclude URL fragments already captured
                if (raw.Contains("://", StringComparison.Ordinal)) continue;
                // Require either a path separator + extension/line, or an explicit root prefix
                if (!LooksLikeFilePath(raw)) continue;
                TryAddMatch(matches, occupied, map, m.Index, len, raw, raw, TerminalHintKind.FilePath, "open");
            }

            // 2d. Git commit hashes
            foreach (Match m in GitHashRegex().Matches(lineText))
            {
                if (!m.Success) continue;
                var raw = m.Value;
                if (!LooksLikeGitHash(raw)) continue;
                TryAddMatch(matches, occupied, map, m.Index, m.Length, raw, raw, TerminalHintKind.GitHash, "copy");
            }
        }

        if (matches.Count == 0) return [];
        matches.Sort(static (a, b) => a.SortRow != b.SortRow ? a.SortRow.CompareTo(b.SortRow) : a.SortCol.CompareTo(b.SortCol));
        var labels = GenerateLabels(matches.Count, string.IsNullOrWhiteSpace(alphabet) ? DefaultAlphabet : alphabet);
        var result = new List<TerminalHint>(matches.Count);
        for (var i = 0; i < matches.Count; i++)
        {
            var m = matches[i];
            result.Add(new TerminalHint(labels[i], m.Text, m.Target, m.Kind, m.Action, m.Ranges));
        }
        return result;
    }

    /// <summary>Parses a file target with optional <c>:line</c> or <c>:line:col</c> suffix.</summary>
    public static bool TryParseFileLocation(string target, out string filePath, out int? line, out int? column)
    {
        filePath = target;
        line = null;
        column = null;
        if (string.IsNullOrWhiteSpace(target) || target.Contains("://", StringComparison.Ordinal)) return false;

        var span = target.AsSpan();
        var minColon = span.Length >= 2 && char.IsLetter(span[0]) && span[1] == ':' ? 2 : 0;
        var lastColon = span.LastIndexOf(':');
        if (lastColon > minColon && int.TryParse(span[(lastColon + 1)..], out var num1) && num1 > 0)
        {
            var before = span[..lastColon];
            var prevColon = before.LastIndexOf(':');
            if (prevColon > minColon && int.TryParse(before[(prevColon + 1)..], out var num2) && num2 > 0)
            {
                filePath = before[..prevColon].ToString();
                line = num2;
                column = num1;
                return filePath.Length > 0;
            }
            filePath = before.ToString();
            line = num1;
            return filePath.Length > 0;
        }
        return LooksLikeFilePath(target);
    }

    /// <summary>Generates prefix-free keyboard hint labels for <paramref name="count"/> items.</summary>
    public static string[] GenerateLabels(int count, string alphabet = DefaultAlphabet)
    {
        if (count <= 0) return [];
        var chars = string.IsNullOrEmpty(alphabet) ? DefaultAlphabet : alphabet;
        var n = chars.Length;
        var labels = new string[count];
        if (count <= n)
        {
            for (var i = 0; i < count; i++) labels[i] = chars[i].ToString();
            return labels;
        }
        // Prefix-free 2-letter (and 3-letter if ever needed) labels so typing never ambiguously matches both "a" and "aa".
        var index = 0;
        for (var i = 0; i < n && index < count; i++)
        for (var j = 0; j < n && index < count; j++)
            labels[index++] = string.Create(2, (chars[i], chars[j]), static (span, state) => { span[0] = state.Item1; span[1] = state.Item2; });
        for (var i = 0; i < n && index < count; i++)
        for (var j = 0; j < n && index < count; j++)
        for (var k = 0; k < n && index < count; k++)
            labels[index++] = string.Create(3, (chars[i], chars[j], chars[k]), static (span, state) => { span[0] = state.Item1; span[1] = state.Item2; span[2] = state.Item3; });
        return labels;
    }

    private static void TryAddMatch(
        List<(string Text, string Target, TerminalHintKind Kind, string Action, List<TerminalLinkRange> Ranges, int SortRow, int SortCol)> matches,
        HashSet<(int Row, int Start, int End)> occupied,
        List<(int Row, int Col, int Width)> map,
        int startIndex,
        int length,
        string text,
        string target,
        TerminalHintKind kind,
        string action)
    {
        var ranges = new List<TerminalLinkRange>();
        for (var i = startIndex; i < startIndex + length && i < map.Count; i++)
        {
            var (r, c, w) = map[i];
            if (ranges.Count > 0 && ranges[^1].Row == r)
                ranges[^1] = ranges[^1] with { End = Math.Max(ranges[^1].End, c + w) };
            else
                ranges.Add(new TerminalLinkRange(r, c, c + w));
        }
        if (ranges.Count == 0) return;
        foreach (var existing in occupied)
        {
            foreach (var r in ranges)
            {
                if (existing.Row == r.Row && r.Start < existing.End && r.End > existing.Start)
                    return;
            }
        }
        foreach (var r in ranges) occupied.Add((r.Row, r.Start, r.End));
        matches.Add((text, target, kind, action, ranges, ranges[0].Row, ranges[0].Start));
    }

    private static bool LooksLikeFilePath(string value)
    {
        if (value.Length >= 3 && char.IsLetter(value[0]) && value[1] == ':' && value[2] == '\\') return true;
        if (value.StartsWith("./", StringComparison.Ordinal) || value.StartsWith("../", StringComparison.Ordinal) || value.StartsWith("~/", StringComparison.Ordinal))
            return value.Any(char.IsLetterOrDigit);
        if (value.StartsWith('/') && value.Length > 2 && value.IndexOf('/', 1) > 0 && !value.StartsWith("//", StringComparison.Ordinal))
            return value.Any(char.IsLetterOrDigit);
        var colon = value.IndexOf(':');
        var pathPart = colon > 0 ? value[..colon] : value;
        if (colon > 0 && pathPart.Contains('/') && pathPart.Any(char.IsLetterOrDigit)) return true;
        var slash = pathPart.LastIndexOf('/');
        if (slash > 0 && slash < pathPart.Length - 1)
        {
            var fileName = pathPart[(slash + 1)..];
            return fileName.Contains('.') && !fileName.StartsWith('.') && fileName.Any(char.IsLetterOrDigit);
        }
        return false;
    }

    private static bool LooksLikeGitHash(string value)
    {
        var hasDigit = false;
        var hasLetter = false;
        foreach (var ch in value)
        {
            if (ch is >= '0' and <= '9') hasDigit = true;
            else if (ch is >= 'a' and <= 'f') hasLetter = true;
        }
        return hasDigit && hasLetter;
    }

    private static bool ShouldTrimTrailing(string text, int start, int end)
    {
        var ch = text[end - 1];
        if (ch is '.' or ',' or ';' or ':' or '!' or '?') return true;
        if (ch is not (')' or ']' or '}')) return false;
        var open = ch switch { ')' => '(', ']' => '[', _ => '{' };
        var balance = 0;
        for (var i = start; i < end; i++)
        {
            if (text[i] == open) balance++;
            else if (text[i] == ch) balance--;
        }
        return balance < 0;
    }
}
