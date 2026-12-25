namespace Kaze.Terminal.VT;

using System.Text;
using System.Text.RegularExpressions;

public readonly record struct TerminalMatch(int Row, int Start, int End);

public sealed class TerminalSearch
{
    private string? fingerprint;
    public string Query { get; set; } = string.Empty;
    public bool MatchCase { get; set; }
    public bool WholeWord { get; set; }
    public bool RegexMode { get; set; }
    public int Selected { get; private set; } = -1;
    public IReadOnlyList<TerminalMatch> Matches { get; private set; } = [];
    public string? Error { get; private set; }

    public void Reset() { this.Selected = -1; }

    public void Find(TerminalBuffer buffer)
    {
        this.Error = null;
        var current = this.Query + "\0" + this.MatchCase + "\0" + this.WholeWord + "\0" + this.RegexMode;
        if (current != this.fingerprint) { this.Selected = -1; this.fingerprint = current; }
        if (this.Query.Length == 0) { this.Matches = []; this.Selected = -1; return; }
        var result = new List<TerminalMatch>();
        try
        {
            var options = this.MatchCase ? RegexOptions.CultureInvariant : RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
            var expression = this.WholeWord ? @"\b(?:" + (this.RegexMode ? this.Query : Regex.Escape(this.Query)) + @")\b" : this.RegexMode ? this.Query : Regex.Escape(this.Query);
            var regex = new Regex(expression, options, TimeSpan.FromMilliseconds(150));
            for (var row = -buffer.ScrollbackCount; row < buffer.Rows; row++)
            {
                var line = new StringBuilder();
                var columns = new List<int>();
                for (var column = 0; column < buffer.Columns; column++)
                {
                    var cell = buffer.GetCellAt(column, row);
                    if (cell.Width == 0) continue;
                    var text = cell.Text ?? " ";
                    if (text.Length == 0) text = " ";
                    for (var index = 0; index < text.Length; index++) columns.Add(column);
                    line.Append(text);
                }
                foreach (Match match in regex.Matches(line.ToString().TrimEnd()))
                {
                    if (match.Length == 0 || match.Index + match.Length > columns.Count) continue;
                    result.Add(new(row, columns[match.Index], columns[match.Index + match.Length - 1] + 1));
                }
            }
            this.Matches = result;
            this.Selected = result.Count == 0 || this.Selected < 0 ? -1 : Math.Min(this.Selected, result.Count - 1);
        }
        catch (ArgumentException exception)
        {
            this.Error = exception.Message;
            this.Matches = [];
            this.Selected = -1;
        }
        catch (RegexMatchTimeoutException)
        {
            this.Error = TerminalStrings.SearchTimedOut;
            this.Matches = [];
            this.Selected = -1;
        }
    }

    public TerminalMatch? Next(bool backwards = false)
    {
        if (this.Matches.Count == 0) return null;
        this.Selected = this.Selected < 0 ? (backwards ? this.Matches.Count - 1 : 0) : (this.Selected + (backwards ? this.Matches.Count - 1 : 1)) % this.Matches.Count;
        return this.Matches[this.Selected];
    }
}
