namespace Kaze.Terminal.VT;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

internal enum TerminalVtMode { Ground, Csi, String, RawString }

internal static class TerminalVtScanner
{
    internal static int Find(ReadOnlySpan<byte> data, TerminalVtMode mode, bool scalar = false)
    {
        if (data.IsEmpty) return 0;
        if (Special(data[0], mode)) return 0;
        if (!scalar && data.Length >= 16 && mode != TerminalVtMode.RawString && (mode != TerminalVtMode.String || data.Length < 64))
        {
            var found = mode == TerminalVtMode.String ? data.IndexOfAny((byte)7, (byte)27) : data.IndexOfAnyExceptInRange((byte)0x20, (byte)(mode == TerminalVtMode.Ground ? 0x7e : 0x3f));
            return found < 0 ? data.Length : found;
        }
        var index = 0;
        if (!scalar && Vector256.IsHardwareAccelerated)
        {
            while (index <= data.Length - Vector256<byte>.Count)
            {
                var value = Vector256.LoadUnsafe(ref MemoryMarshal.GetReference(data), (nuint)index);
                if (Mask(value, mode) != Vector256<byte>.Zero) break;
                index += Vector256<byte>.Count;
            }
        }
        if (!scalar && Vector128.IsHardwareAccelerated)
        {
            while (index <= data.Length - Vector128<byte>.Count)
            {
                var value = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(data), (nuint)index);
                if (Mask(value, mode) != Vector128<byte>.Zero) break;
                index += Vector128<byte>.Count;
            }
        }
        for (; index < data.Length; index++) if (Special(data[index], mode)) break;
        return index;
    }

    internal static int Find(ReadOnlySpan<char> data, TerminalVtMode mode, bool scalar = false)
    {
        var values = MemoryMarshal.Cast<char, ushort>(data);
        if (values.IsEmpty) return 0;
        if (Special(values[0], mode)) return 0;
        if (!scalar && values.Length >= 16 && mode != TerminalVtMode.RawString && (mode != TerminalVtMode.String || values.Length < 64))
        {
            var found = mode == TerminalVtMode.String ? data.IndexOfAny('\a', '\u001b') : data.IndexOfAnyExceptInRange(' ', (char)(mode == TerminalVtMode.Ground ? 0x7e : 0x3f));
            return found < 0 ? data.Length : found;
        }
        var index = 0;
        if (!scalar && Vector256.IsHardwareAccelerated)
        {
            while (index <= values.Length - Vector256<ushort>.Count)
            {
                var value = Vector256.LoadUnsafe(ref MemoryMarshal.GetReference(values), (nuint)index);
                if (Mask(value, mode) != Vector256<ushort>.Zero) break;
                index += Vector256<ushort>.Count;
            }
        }
        if (!scalar && Vector128.IsHardwareAccelerated)
        {
            while (index <= values.Length - Vector128<ushort>.Count)
            {
                var value = Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(values), (nuint)index);
                if (Mask(value, mode) != Vector128<ushort>.Zero) break;
                index += Vector128<ushort>.Count;
            }
        }
        for (; index < values.Length; index++) if (Special(values[index], mode)) break;
        return index;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Special(int value, TerminalVtMode mode) => mode switch
    {
        TerminalVtMode.Ground => value < 0x20 || value >= 0x7f,
        TerminalVtMode.Csi => value < 0x20 || value >= 0x40,
        TerminalVtMode.RawString => value is 0x07 or 0x1b || value >= 0x80,
        _ => value is 0x07 or 0x1b
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> Mask(Vector128<byte> value, TerminalVtMode mode)
    {
        if (mode is TerminalVtMode.String or TerminalVtMode.RawString) return Vector128.Equals(value, Vector128.Create((byte)0x07)) | Vector128.Equals(value, Vector128.Create((byte)0x1b)) | (mode == TerminalVtMode.RawString ? Vector128.GreaterThan(value, Vector128.Create((byte)0x7f)) : Vector128<byte>.Zero);
        return Vector128.LessThan(value, Vector128.Create((byte)0x20)) | Vector128.GreaterThan(value, Vector128.Create((byte)(mode == TerminalVtMode.Ground ? 0x7e : 0x3f)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<byte> Mask(Vector256<byte> value, TerminalVtMode mode)
    {
        if (mode is TerminalVtMode.String or TerminalVtMode.RawString) return Vector256.Equals(value, Vector256.Create((byte)0x07)) | Vector256.Equals(value, Vector256.Create((byte)0x1b)) | (mode == TerminalVtMode.RawString ? Vector256.GreaterThan(value, Vector256.Create((byte)0x7f)) : Vector256<byte>.Zero);
        return Vector256.LessThan(value, Vector256.Create((byte)0x20)) | Vector256.GreaterThan(value, Vector256.Create((byte)(mode == TerminalVtMode.Ground ? 0x7e : 0x3f)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ushort> Mask(Vector128<ushort> value, TerminalVtMode mode)
    {
        if (mode is TerminalVtMode.String or TerminalVtMode.RawString) return Vector128.Equals(value, Vector128.Create((ushort)0x07)) | Vector128.Equals(value, Vector128.Create((ushort)0x1b)) | (mode == TerminalVtMode.RawString ? Vector128.GreaterThan(value, Vector128.Create((ushort)0x7f)) : Vector128<ushort>.Zero);
        return Vector128.LessThan(value, Vector128.Create((ushort)0x20)) | Vector128.GreaterThan(value, Vector128.Create((ushort)(mode == TerminalVtMode.Ground ? 0x7e : 0x3f)));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<ushort> Mask(Vector256<ushort> value, TerminalVtMode mode)
    {
        if (mode is TerminalVtMode.String or TerminalVtMode.RawString) return Vector256.Equals(value, Vector256.Create((ushort)0x07)) | Vector256.Equals(value, Vector256.Create((ushort)0x1b)) | (mode == TerminalVtMode.RawString ? Vector256.GreaterThan(value, Vector256.Create((ushort)0x7f)) : Vector256<ushort>.Zero);
        return Vector256.LessThan(value, Vector256.Create((ushort)0x20)) | Vector256.GreaterThan(value, Vector256.Create((ushort)(mode == TerminalVtMode.Ground ? 0x7e : 0x3f)));
    }
}
