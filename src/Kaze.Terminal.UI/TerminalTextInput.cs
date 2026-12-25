namespace Kaze.Terminal.UI;

public sealed class TerminalTextInput
{
    public TerminalTextInput(string value, bool selectAll = false)
    {
        this.Value = value;
        this.Caret = this.Anchor = value.Length;
        if (selectAll) this.SelectAll();
    }

    public string Value { get; private set; }
    public int Caret { get; private set; }
    public int Anchor { get; private set; }
    public int SelectionStart => Math.Min(this.Caret, this.Anchor);
    public int SelectionEnd => Math.Max(this.Caret, this.Anchor);
    public bool HasSelection => this.Caret != this.Anchor;

    public void SelectAll() { this.Caret = this.Value.Length; this.Anchor = 0; }

    public void Move(bool end, bool select = false)
    {
        if (!select && this.HasSelection)
        {
            this.Caret = end ? this.SelectionEnd : this.SelectionStart;
        }
        else
        {
            var position = end ? this.Caret + 1 : this.Caret - 1;
            if (position > 0 && position < this.Value.Length && char.IsHighSurrogate(this.Value[position - 1]) && char.IsLowSurrogate(this.Value[position])) position += end ? 1 : -1;
            this.Caret = Math.Clamp(position, 0, this.Value.Length);
        }
        if (!select) this.Anchor = this.Caret;
    }

    public void Home(bool select = false) => this.SetCaret(0, select);

    public void End(bool select = false) => this.SetCaret(this.Value.Length, select);

    public void SetCaret(int position, bool select = false)
    {
        this.Caret = Math.Clamp(position, 0, this.Value.Length);
        if (!select) this.Anchor = this.Caret;
    }

    public void SetCaretAt(float x, Func<string, float> measure, float available, bool select = false)
    {
        var (start, text) = this.Visible(measure, available);
        var index = 0;
        while (index < text.Length && measure(text[..(index + 1)]) <= x) index++;
        if (index > 0 && index < text.Length && char.IsHighSurrogate(text[index - 1]) && char.IsLowSurrogate(text[index])) index--;
        this.SetCaret(start + index, select);
    }

    public void SelectWord()
    {
        var position = Math.Clamp(this.Caret, 0, this.Value.Length);
        if (position < this.Value.Length && !IsWord(this.Value[position]) && position > 0 && IsWord(this.Value[position - 1])) position--;
        if (position >= this.Value.Length || !IsWord(this.Value[position])) return;
        var start = position;
        var end = position;
        while (start > 0 && IsWord(this.Value[start - 1])) start--;
        while (end < this.Value.Length && IsWord(this.Value[end])) end++;
        this.Anchor = start;
        this.Caret = end;
    }

    private static bool IsWord(char value) => char.IsLetterOrDigit(value) || char.IsSurrogate(value) || value is '_' or '-';

    public void Insert(string value)
    {
        if (value.Length == 0 && !this.HasSelection) return;
        var start = this.SelectionStart;
        this.Value = this.Value.Remove(start, this.SelectionEnd - start).Insert(start, value);
        this.Caret = this.Anchor = start + value.Length;
    }

    public void Backspace()
    {
        if (!this.HasSelection) this.Move(false, true);
        this.Insert(string.Empty);
    }

    public void Delete()
    {
        if (!this.HasSelection) this.Move(true, true);
        this.Insert(string.Empty);
    }

    public (int Start, string Text) Visible(Func<string, float> measure, float available)
    {
        if (available <= 0 || this.Value.Length == 0) return (0, string.Empty);
        if (measure(this.Value) <= available) return (0, this.Value);
        var start = this.Caret;
        var end = this.Caret;
        while (start > 0 || end < this.Value.Length)
        {
            var expanded = false;
            var next = end < this.Value.Length ? end + 1 : end;
            if (next < this.Value.Length && char.IsHighSurrogate(this.Value[next - 1]) && char.IsLowSurrogate(this.Value[next])) next++;
            if (next != end && measure(this.Value[start..next]) <= available) { end = next; expanded = true; }
            var previous = start > 0 ? start - 1 : start;
            if (previous > 0 && char.IsHighSurrogate(this.Value[previous - 1]) && char.IsLowSurrogate(this.Value[previous])) previous--;
            if (previous != start && measure(this.Value[previous..end]) <= available) { start = previous; expanded = true; }
            if (!expanded) break;
        }
        return (start, this.Value[start..end]);
    }
}
