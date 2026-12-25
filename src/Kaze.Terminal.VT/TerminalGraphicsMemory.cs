namespace Kaze.Terminal.VT;

using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

internal static partial class TerminalGraphicsMemory
{
    static TerminalGraphicsMemory() { if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()) UnixPseudoTerminal.RegisterLibraryResolver(); }

    public static byte[] Read(byte[] nameBytes, int offset, int size)
    {
        var name = Encoding.UTF8.GetString(nameBytes);
        if (name.Length == 0 || name.Length > 255 || name.Any(char.IsControl)) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "InvalidSharedMemoryName"));
        if (offset < 0 || size < 0 || (long)offset + size > TerminalGraphics.MaxImageBytes) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsTooLarge, "SharedMemoryRangeExceedsQuota"));
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var file = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read);
                using var view = file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
                if (view.Capacity < offset) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "SharedMemoryRangeExceedsObjectSize"));
                if (view.Capacity - offset > TerminalGraphics.MaxImageBytes && size == 0) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsTooLarge, "SharedMemoryRangeExceedsQuota"));
                if (size == 0) size = (int)(view.Capacity - offset);
                if (view.Capacity < (long)offset + size) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "SharedMemoryRangeExceedsObjectSize"));
                var data = new byte[size];
                view.ReadArray(offset, data, 0, size);
                return data;
            }
            catch (FileNotFoundException) { throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsNotFound, "SharedMemoryNotFound")); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException) { throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "CannotReadSharedMemory")); }
        }
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
        var handle = ShmOpen(name, 0, 0);
        if (handle < 0)
        {
            var error = Marshal.GetLastPInvokeError();
            if (error == 2) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsNotFound, "SharedMemoryNotFound"));
            throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "CannotOpenSharedMemory", error));
        }
        using var safe = new SafeFileHandle(handle, true);
        var read = false;
        try
        {
            using var stream = new FileStream(safe, FileAccess.Read, 4096, true);
            if (stream.Length < offset) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "SharedMemoryRangeExceedsObjectSize"));
            if (stream.Length - offset > TerminalGraphics.MaxImageBytes && size == 0) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsTooLarge, "SharedMemoryRangeExceedsQuota"));
            if (size == 0) size = (int)(stream.Length - offset);
            if (stream.Length < (long)offset + size) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "SharedMemoryRangeExceedsObjectSize"));
            stream.Position = offset;
            var data = new byte[size];
            stream.ReadExactly(data);
            read = true;
            return data;
        }
        catch (IOException) { throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "CannotReadSharedMemory")); }
        finally
        {
            if (ShmUnlink(name) != 0 && read && Marshal.GetLastPInvokeError() != 2) throw new InvalidDataException(TerminalStrings.Protocol(TerminalIds.GraphicsInvalid, "CannotUnlinkSharedMemory"));
        }
    }

    [LibraryImport("terminal_libc", EntryPoint = "shm_open", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int ShmOpen(string name, int flags, uint mode);

    [LibraryImport("terminal_libc", EntryPoint = "shm_unlink", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int ShmUnlink(string name);
}
