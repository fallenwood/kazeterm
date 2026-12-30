namespace Kaze.Terminal.VT;

using System.Globalization;
using System.Text;

/// <summary>Helper routines for DEC special graphics, DCS (XTGETTCAP/Sixel), and reflow.</summary>
internal static class TerminalVtHelpers
{
    internal const string TerminalName = "kazeterm";
    internal const string TerminalVersion = "0.5.0";

    // DEC Special Graphics Character Set (ESC ( 0): maps 0x5F..0x7E
    internal static char MapDecSpecialGraphics(char value) => value switch
    {
        '`' => '\u25c6', // ◆
        'a' => '\u2592', // ▒
        'b' => '\u2409', // ␉
        'c' => '\u240c', // ␌
        'd' => '\u240d', // ␍
        'e' => '\u240a', // ␊
        'f' => '\u00b0', // °
        'g' => '\u00b1', // ±
        'h' => '\u2424', // ␤
        'i' => '\u240b', // ␋
        'j' => '\u2518', // ┘
        'k' => '\u2510', // ┐
        'l' => '\u250c', // ┌
        'm' => '\u2514', // └
        'n' => '\u253c', // ┼
        'o' => '\u23ba', // ⎺
        'p' => '\u23bb', // ⎻
        'q' => '\u2500', // ─
        'r' => '\u23bc', // ⎼
        's' => '\u23bd', // ⎽
        't' => '\u251c', // ├
        'u' => '\u2524', // ┤
        'v' => '\u2534', // ┴
        'w' => '\u252c', // ┬
        'x' => '\u2502', // │
        'y' => '\u2264', // ≤
        'z' => '\u2265', // ≥
        '{' => '\u03c0', // π
        '|' => '\u2260', // ≠
        '}' => '\u00a3', // £
        '~' => '\u00b7', // ·
        '_' => ' ',
        _ => value
    };

    private static readonly Dictionary<string, string> Termcaps = new(StringComparer.Ordinal)
    {
        ["TN"] = "xterm-256color",
        ["RGB"] = "",
        ["Tc"] = "",
        ["Smulx"] = "\u001b[4:%p1%dm",
        ["Setulc"] = "\u001b[58:2::%p1%{65536}%/%d:%p1%{256}%/%{255}%&%d:%p1%{255}%&%d%;m",
        ["setrgbf"] = "\u001b[38;2;%p1%d;%p2%d;%p3%dm",
        ["setrgbb"] = "\u001b[48;2;%p1%d;%p2%d;%p3%dm",
        ["Sync"] = "\u001b[?2026h",
        ["Su"] = "",
        ["Ms"] = "\u001b]52;%p1%s;%p2%s\u001b\\",
        ["smol"] = "\u001b[53m",
        ["rmol"] = "\u001b[55m",
        ["colors"] = "256",
        ["Co"] = "256",
        ["Ss"] = "\u001b[%p1%d q",
        ["Se"] = "\u001b[2 q",
        ["Cs"] = "\u001b]12;%p1%s\u0007",
        ["Cr"] = "\u001b]112\u0007"
    };

    internal static void HandleXtgettcap(string payload, Action<string> respond)
    {
        // DCS + q Pt ST where Pt is ';' separated hex-encoded capability names
        foreach (var hexName in payload.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!TryDecodeHex(hexName, out var name))
            {
                respond($"\u001bP0+r{hexName}\u001b\\");
                continue;
            }
            if (Termcaps.TryGetValue(name, out var value))
            {
                if (value.Length == 0) respond($"\u001bP1+r{hexName}\u001b\\");
                else respond($"\u001bP1+r{hexName}={EncodeHex(value)}\u001b\\");
            }
            else
            {
                respond($"\u001bP0+r{hexName}\u001b\\");
            }
        }
    }

    internal static string EncodeHex(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        return Convert.ToHexString(bytes);
    }

    internal static bool TryDecodeHex(string hex, out string text)
    {
        text = string.Empty;
        if (hex.Length == 0 || (hex.Length & 1) != 0) return false;
        var bytes = new byte[hex.Length / 2];
        for (var i = 0; i < bytes.Length; i++)
        {
            if (!byte.TryParse(hex.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bytes[i]))
                return false;
        }
        text = Encoding.UTF8.GetString(bytes);
        return true;
    }

    internal static bool TryParseITerm2Image(string data, out byte[] rawBytes, out int columns, out int rows)
    {
        rawBytes = [];
        columns = 0;
        rows = 0;
        // OSC 1337;File=inline=1;width=N;height=M:<base64>
        if (!data.StartsWith("File=", StringComparison.Ordinal)) return false;
        var colon = data.IndexOf(':');
        if (colon < 5) return false;
        var args = data[5..colon];
        var inline = false;
        foreach (var part in args.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            if (eq < 0) continue;
            var key = part[..eq];
            var val = part[(eq + 1)..];
            if (key.Equals("inline", StringComparison.OrdinalIgnoreCase)) inline = val == "1";
            else if (key.Equals("width", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out var w) && w > 0) columns = w;
            else if (key.Equals("height", StringComparison.OrdinalIgnoreCase) && int.TryParse(val, out var h) && h > 0) rows = h;
        }
        if (!inline) return false;
        try
        {
            rawBytes = Convert.FromBase64String(data[(colon + 1)..]);
            return rawBytes.Length > 0;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
