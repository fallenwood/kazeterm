namespace Kaze.Terminal.VT;

using System.Text;

[Flags]
public enum TerminalKittyKeyboardFlags
{
    None = 0,
    DisambiguateEscapeCodes = 1,
    ReportEventTypes = 2,
    ReportAlternateKeys = 4,
    ReportAllKeysAsEscapeCodes = 8,
    ReportAssociatedText = 16
}

public enum TerminalKeyEventType
{
    Press = 1,
    Repeat = 2,
    Release = 3
}

internal static class TerminalKeyEncoder
{
    public static string? EncodeKey(
        TerminalKey key,
        bool control,
        bool shift,
        bool alt,
        bool applicationCursor,
        TerminalKittyKeyboardFlags kittyFlags,
        int modifyOtherKeys,
        TerminalKeyEventType eventType = TerminalKeyEventType.Press,
        bool super = false)
    {
        var reportEvents = (kittyFlags & TerminalKittyKeyboardFlags.ReportEventTypes) != 0;
        if (eventType == TerminalKeyEventType.Release && !reportEvents) return null;
        var reportAll = (kittyFlags & TerminalKittyKeyboardFlags.ReportAllKeysAsEscapeCodes) != 0;
        var disambiguate = (kittyFlags & TerminalKittyKeyboardFlags.DisambiguateEscapeCodes) != 0;
        var mods = (shift ? 1 : 0) | (alt ? 2 : 0) | (control ? 4 : 0) | (super ? 8 : 0);
        var hasMods = mods != 0;

        if (kittyFlags != TerminalKittyKeyboardFlags.None)
        {
            if (TryEncodeKitty(key, mods, eventType, applicationCursor, disambiguate, reportEvents, reportAll, out var kitty))
                return kitty;
        }

        if (eventType == TerminalKeyEventType.Release) return null;

        // modifyOtherKeys (xterm CSI 27 ; mods ; codepoint ~)
        if (modifyOtherKeys >= 1 && hasMods && TryGetAsciiKeyCode(key, shift, out var codepoint))
        {
            if (modifyOtherKeys >= 2 || NeedsModifyOtherKeysLevel1(key, control, shift, alt))
                return $"\u001b[27;{mods + 1};{codepoint}~";
        }

        // Standard xterm / VT encoding
        if (control && !shift && !alt && !super && key is >= TerminalKey.A and <= TerminalKey.Z)
            return ((char)(key - TerminalKey.A + 1)).ToString();

        if (control && alt && !shift && !super && key is >= TerminalKey.A and <= TerminalKey.Z)
            return "\u001b" + (char)(key - TerminalKey.A + 1);

        var xtermMod = (shift ? 1 : 0) | (alt ? 2 : 0) | (control ? 4 : 0) | (super ? 8 : 0);

        if (key is TerminalKey.Up or TerminalKey.Down or TerminalKey.Right or TerminalKey.Left or TerminalKey.Home or TerminalKey.End)
        {
            var finalChar = key switch
            {
                TerminalKey.Up => 'A',
                TerminalKey.Down => 'B',
                TerminalKey.Right => 'C',
                TerminalKey.Left => 'D',
                TerminalKey.Home => 'H',
                TerminalKey.End => 'F',
                _ => 'A'
            };
            if (xtermMod != 0)
            {
                // Preserve legacy Alt+Arrow as ESC ESC[A only when only Alt is pressed? No: modern xterm/Alacritty/Ghostty send CSI 1;3A.
                // However keep legacy behavior if no shift/ctrl/super? Wait: check existing tests first!
                return $"\u001b[1;{xtermMod + 1}{finalChar}";
            }
            return (applicationCursor ? "\u001bO" : "\u001b[") + finalChar;
        }

        if (key is TerminalKey.F1 or TerminalKey.F2 or TerminalKey.F3 or TerminalKey.F4)
        {
            var finalChar = (char)('P' + (key - TerminalKey.F1));
            return xtermMod != 0 ? $"\u001b[1;{xtermMod + 1}{finalChar}" : "\u001bO" + finalChar;
        }

        if (key is TerminalKey.Insert or TerminalKey.Delete or TerminalKey.PageUp or TerminalKey.PageDown
            or >= TerminalKey.F5 and <= TerminalKey.F12)
        {
            var number = key switch
            {
                TerminalKey.Insert => 2,
                TerminalKey.Delete => 3,
                TerminalKey.PageUp => 5,
                TerminalKey.PageDown => 6,
                TerminalKey.F5 => 15,
                TerminalKey.F6 => 17,
                TerminalKey.F7 => 18,
                TerminalKey.F8 => 19,
                TerminalKey.F9 => 20,
                TerminalKey.F10 => 21,
                TerminalKey.F11 => 23,
                TerminalKey.F12 => 24,
                _ => 0
            };
            return xtermMod != 0 ? $"\u001b[{number};{xtermMod + 1}~" : $"\u001b[{number}~";
        }

        var simple = key switch
        {
            TerminalKey.Enter => "\r",
            TerminalKey.Tab => shift && !control && !alt && !super ? "\u001b[Z" : "\t",
            TerminalKey.Backspace => control ? "\b" : "\u007f",
            TerminalKey.Escape => "\u001b",
            _ => null
        };
        if (simple is not null) return alt ? "\u001b" + simple : simple;
        return null;
    }

    public static string? EncodeText(
        string text,
        bool control,
        bool shift,
        bool alt,
        TerminalKittyKeyboardFlags kittyFlags,
        TerminalKeyEventType eventType = TerminalKeyEventType.Press,
        bool super = false)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var reportEvents = (kittyFlags & TerminalKittyKeyboardFlags.ReportEventTypes) != 0;
        if (eventType == TerminalKeyEventType.Release && !reportEvents) return null;
        var reportAll = (kittyFlags & TerminalKittyKeyboardFlags.ReportAllKeysAsEscapeCodes) != 0;
        var disambiguate = (kittyFlags & TerminalKittyKeyboardFlags.DisambiguateEscapeCodes) != 0;
        var reportText = (kittyFlags & TerminalKittyKeyboardFlags.ReportAssociatedText) != 0;
        var mods = (shift ? 1 : 0) | (alt ? 2 : 0) | (control ? 4 : 0) | (super ? 8 : 0);

        if (kittyFlags != TerminalKittyKeyboardFlags.None && text.EnumerateRunes().Count() == 1)
        {
            var rune = text.EnumerateRunes().First().Value;
            var needsCsiU = reportAll || (reportEvents && eventType != TerminalKeyEventType.Press)
                || (disambiguate && (control || alt || super));
            if (needsCsiU)
            {
                var baseCode = char.IsUpper((char)rune) && rune < 128 ? char.ToLowerInvariant((char)rune) : rune;
                var builder = new StringBuilder();
                builder.Append("\u001b[").Append(baseCode);
                var emitMods = mods != 0 || (reportEvents && eventType != TerminalKeyEventType.Press) || reportText;
                if (emitMods)
                {
                    builder.Append(';').Append(mods + 1);
                    if (reportEvents && eventType != TerminalKeyEventType.Press)
                        builder.Append(':').Append((int)eventType);
                }
                if (reportText && eventType != TerminalKeyEventType.Release)
                    builder.Append(';').Append(rune);
                builder.Append('u');
                return builder.ToString();
            }
        }

        if (eventType == TerminalKeyEventType.Release) return null;
        return alt ? "\u001b" + text : text;
    }

    private static bool TryEncodeKitty(
        TerminalKey key,
        int mods,
        TerminalKeyEventType eventType,
        bool applicationCursor,
        bool disambiguate,
        bool reportEvents,
        bool reportAll,
        out string? encoded)
    {
        encoded = null;
        var includeEvent = reportEvents && eventType != TerminalKeyEventType.Press;

        // Letters (Ctrl / Alt / Super or reportAll or event!=press)
        if (key is >= TerminalKey.A and <= TerminalKey.Z)
        {
            var hasNonShiftMod = (mods & ~1) != 0;
            if (!reportAll && !includeEvent && !(disambiguate && hasNonShiftMod))
                return false;
            var codepoint = 'a' + (key - TerminalKey.A);
            encoded = FormatCsiU(codepoint, mods, includeEvent ? eventType : null);
            return true;
        }

        // Escape, Enter, Tab, Backspace
        if (key is TerminalKey.Escape or TerminalKey.Enter or TerminalKey.Tab or TerminalKey.Backspace)
        {
            var codepoint = key switch
            {
                TerminalKey.Escape => 27,
                TerminalKey.Enter => 13,
                TerminalKey.Tab => 9,
                TerminalKey.Backspace => 127,
                _ => 0
            };
            var mustUseCsiU = reportAll || includeEvent
                || (disambiguate && (key == TerminalKey.Escape || mods != 0));
            if (!mustUseCsiU) return false;
            encoded = FormatCsiU(codepoint, mods, includeEvent ? eventType : null);
            return true;
        }

        // Cursor and Home/End keys
        if (key is TerminalKey.Up or TerminalKey.Down or TerminalKey.Right or TerminalKey.Left or TerminalKey.Home or TerminalKey.End)
        {
            var finalChar = key switch
            {
                TerminalKey.Up => 'A',
                TerminalKey.Down => 'B',
                TerminalKey.Right => 'C',
                TerminalKey.Left => 'D',
                TerminalKey.Home => 'H',
                TerminalKey.End => 'F',
                _ => 'A'
            };
            if (mods == 0 && !includeEvent)
            {
                encoded = (applicationCursor ? "\u001bO" : "\u001b[") + finalChar;
                return true;
            }
            encoded = FormatCsiFunctional(1, finalChar, mods, includeEvent ? eventType : null);
            return true;
        }

        // F1-F4
        if (key is TerminalKey.F1 or TerminalKey.F2 or TerminalKey.F3 or TerminalKey.F4)
        {
            var finalChar = (char)('P' + (key - TerminalKey.F1));
            if (mods == 0 && !includeEvent)
            {
                encoded = "\u001bO" + finalChar;
                return true;
            }
            encoded = FormatCsiFunctional(1, finalChar, mods, includeEvent ? eventType : null);
            return true;
        }

        // Tilde keys (Insert, Delete, PageUp, PageDown, F5-F12)
        var number = key switch
        {
            TerminalKey.Insert => 2,
            TerminalKey.Delete => 3,
            TerminalKey.PageUp => 5,
            TerminalKey.PageDown => 6,
            TerminalKey.F5 => 15,
            TerminalKey.F6 => 17,
            TerminalKey.F7 => 18,
            TerminalKey.F8 => 19,
            TerminalKey.F9 => 20,
            TerminalKey.F10 => 21,
            TerminalKey.F11 => 23,
            TerminalKey.F12 => 24,
            _ => 0
        };
        if (number != 0)
        {
            if (mods == 0 && !includeEvent)
            {
                encoded = $"\u001b[{number}~";
                return true;
            }
            encoded = FormatCsiFunctional(number, '~', mods, includeEvent ? eventType : null);
            return true;
        }

        return false;
    }

    private static string FormatCsiU(int codepoint, int mods, TerminalKeyEventType? eventType)
    {
        if (mods == 0 && eventType is null) return $"\u001b[{codepoint}u";
        if (eventType is null) return $"\u001b[{codepoint};{mods + 1}u";
        return $"\u001b[{codepoint};{mods + 1}:{(int)eventType}u";
    }

    private static string FormatCsiFunctional(int number, char finalChar, int mods, TerminalKeyEventType? eventType)
    {
        if (eventType is null) return $"\u001b[{number};{mods + 1}{finalChar}";
        return $"\u001b[{number};{mods + 1}:{(int)eventType}{finalChar}";
    }

    private static bool TryGetAsciiKeyCode(TerminalKey key, bool shift, out int codepoint)
    {
        if (key is >= TerminalKey.A and <= TerminalKey.Z)
        {
            codepoint = (shift ? 'A' : 'a') + (key - TerminalKey.A);
            return true;
        }
        codepoint = key switch
        {
            TerminalKey.Enter => 13,
            TerminalKey.Tab => 9,
            TerminalKey.Escape => 27,
            TerminalKey.Backspace => 127,
            _ => 0
        };
        return codepoint != 0;
    }

    private static bool NeedsModifyOtherKeysLevel1(TerminalKey key, bool control, bool shift, bool alt)
        => key is TerminalKey.Enter or TerminalKey.Tab or TerminalKey.Escape or TerminalKey.Backspace
            && (control || shift || alt)
            && !(key == TerminalKey.Tab && shift && !control && !alt);
}
