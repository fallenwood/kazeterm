namespace Kaze;

using System.Runtime.InteropServices;

internal sealed unsafe class WindowsTrayNotifications : IDisposable
{
    internal const int DisplayTime = 4000;
    internal const int IconTime = 5000;
    internal const uint Add = 0;
    internal const uint Modify = 1;
    internal const uint Delete = 2;
    internal const uint SetVersion = 4;
    internal const uint Icon = 0x2;
    internal const uint Tip = 0x4;
    internal const uint State = 0x8;
    internal const uint Info = 0x10;
    internal const uint Hidden = 0x1;
    internal const uint NoBalloonIcon = 0;

    private const uint Id = 1;
    private const nint ApplicationIcon = 32512;
    private readonly nint owner;
    private readonly string tooltip;
    private readonly nint icon;
    private readonly SendNotification send;
    private bool visible;
    private bool disposed;
    private long? removeAt;

    internal delegate bool SendNotification(uint command, ref NotificationData data);

    internal WindowsTrayNotifications(nint owner, string tooltip, SendNotification? send = null, nint icon = 0)
    {
        this.owner = owner;
        this.tooltip = tooltip;
        this.send = send ?? ShellNotifyIcon;
        this.icon = icon != 0 ? icon : OperatingSystem.IsWindows() ? ApplicationIconHandle() : 0;
    }

    internal bool Show(string title, string message, long now)
    {
        if (this.disposed || this.owner == 0)
        {
            return false;
        }

        var data = this.Data();
        // Keep the application icon for shell attribution, but do not display it twice: once in the tray and once in the balloon.
        data.Flags = Tip | State | Info | (this.icon != 0 ? Icon : 0);
        data.State = Hidden;
        data.StateMask = Hidden;
        data.InfoFlags = NoBalloonIcon;
        data.Timeout = DisplayTime;
        data.SetText(title, message);
        if (this.visible && !this.send(Modify, ref data))
        {
            this.visible = false;
        }
        if (!this.visible)
        {
            if (!this.send(Add, ref data))
            {
                return false;
            }

            this.visible = true;
            var version = this.Data();
            version.Timeout = 4;
            this.send(SetVersion, ref version);
        }

        this.removeAt = now + IconTime;
        return true;
    }

    internal int Delay(long now) => this.removeAt is { } deadline ? (int)Math.Clamp(deadline - now, 0, int.MaxValue) : int.MaxValue;

    internal void Update(long now)
    {
        if (this.removeAt is { } deadline && now >= deadline)
        {
            this.Remove();
        }
    }

    public void Dispose()
    {
        if (this.disposed)
        {
            return;
        }

        this.disposed = true;
        this.Remove();
    }

    private NotificationData Data()
    {
        var data = new NotificationData
        {
            Size = Marshal.SizeOf<NotificationData>(),
            Owner = this.owner,
            Id = Id,
            Icon = this.icon
        };
        data.SetTooltip(this.tooltip);
        return data;
    }

    private void Remove()
    {
        if (this.visible)
        {
            var data = this.Data();
            this.send(Delete, ref data);
            this.visible = false;
        }
        this.removeAt = null;
    }

    private static nint ApplicationIconHandle()
    {
        var module = GetModuleHandle(null);
        return module != 0 ? LoadIcon(module, ApplicationIcon) : 0;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct NotificationData
    {
        internal int Size;
        internal nint Owner;
        internal uint Id;
        internal uint Flags;
        internal uint CallbackMessage;
        internal nint Icon;
        private fixed char tip[128];
        internal uint State;
        internal uint StateMask;
        private fixed char info[256];
        internal uint Timeout;
        private fixed char title[64];
        internal uint InfoFlags;
        internal Guid Guid;
        internal nint BalloonIcon;

        internal readonly string Tooltip { get { fixed (char* value = this.tip) return Read(value, 128); } }
        internal readonly string Message { get { fixed (char* value = this.info) return Read(value, 256); } }
        internal readonly string Title { get { fixed (char* value = this.title) return Read(value, 64); } }

        internal void SetTooltip(string value) { fixed (char* text = this.tip) Copy(value, text, 128); }

        internal void SetText(string title, string message)
        {
            fixed (char* titleText = this.title, messageText = this.info)
            {
                Copy(title, titleText, 64);
                Copy(message, messageText, 256);
            }
        }

        private static void Copy(string value, char* destination, int capacity)
        {
            var length = Math.Min(value.Length, capacity - 1);
            if (length < value.Length && char.IsHighSurrogate(value[length - 1]) && char.IsLowSurrogate(value[length]))
            {
                length--;
            }
            for (var index = 0; index < length; index++)
            {
                destination[index] = value[index];
            }
            destination[length] = '\0';
        }

        private static string Read(char* value, int capacity)
        {
            var length = 0;
            while (length < capacity && value[length] != '\0')
            {
                length++;
            }
            return new string(value, 0, length);
        }
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShellNotifyIcon(uint command, ref NotificationData data);

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? name);

    [DllImport("user32.dll", EntryPoint = "LoadIconW", CharSet = CharSet.Unicode)]
    private static extern nint LoadIcon(nint module, nint name);
}
