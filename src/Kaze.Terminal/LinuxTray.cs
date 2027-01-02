namespace Kaze.Terminal;

using System.Text;
using Kaze.Terminal.VT;
using Tmds.DBus.Protocol;

internal sealed class LinuxTray : IPathMethodHandler, IDisposable
{
    internal const string Interface = "org.kde.StatusNotifierItem";
    internal const string Watcher = "org.kde.StatusNotifierWatcher";
    internal const string ItemPath = "/StatusNotifierItem";
    private const string WatcherPath = "/StatusNotifierWatcher";
    private const string Properties = "org.freedesktop.DBus.Properties";
    private const string Introspect = "org.freedesktop.DBus.Introspectable";
    private static readonly string[] PropertyNames =
        ["Category", "Id", "Title", "Status", "WindowId", "IconThemePath", "Menu", "ItemIsMenu", "IconName",
            "IconPixmap", "OverlayIconName", "OverlayIconPixmap", "AttentionIconName", "AttentionIconPixmap", "AttentionMovieName", "ToolTip"];
    private static readonly ReadOnlyMemory<byte> Introspection = Encoding.UTF8.GetBytes(
        """<interface name="org.kde.StatusNotifierItem"><method name="Activate"><arg type="i" direction="in"/><arg type="i" direction="in"/></method><method name="ContextMenu"><arg type="i" direction="in"/><arg type="i" direction="in"/></method><method name="SecondaryActivate"><arg type="i" direction="in"/><arg type="i" direction="in"/></method><method name="Scroll"><arg type="i" direction="in"/><arg type="s" direction="in"/></method><method name="ProvideXdgActivationToken"><arg type="s" direction="in"/></method><property name="Category" type="s" access="read"/><property name="Id" type="s" access="read"/><property name="Title" type="s" access="read"/><property name="Status" type="s" access="read"/><property name="WindowId" type="i" access="read"/><property name="IconName" type="s" access="read"/><property name="IconPixmap" type="a(iiay)" access="read"/><property name="IconThemePath" type="s" access="read"/><property name="Menu" type="o" access="read"/><property name="ItemIsMenu" type="b" access="read"/><property name="OverlayIconName" type="s" access="read"/><property name="OverlayIconPixmap" type="a(iiay)" access="read"/><property name="AttentionIconName" type="s" access="read"/><property name="AttentionIconPixmap" type="a(iiay)" access="read"/><property name="AttentionMovieName" type="s" access="read"/><property name="ToolTip" type="(sa(iiay)ss)" access="read"/><signal name="NewTitle"/><signal name="NewIcon"/><signal name="NewStatus"><arg type="s"/></signal></interface>""");
    private readonly Action activate;
    private readonly Action<string>? report;
    private readonly DBusConnection? connection;
    private readonly string service = ServiceName(Environment.ProcessId);
    private bool disposed;

    internal LinuxTray(Action activate, Action<string>? report = null)
    {
        this.activate = activate;
        this.report = report;
        if (DBusAddress.Session is not { } address)
        {
            this.Registration = Task.CompletedTask;
            return;
        }
        this.connection = new DBusConnection(address);
        this.Registration = this.Register();
    }

    internal static string ServiceName(int processId) => $"{Interface}-{processId}-1";
    internal Task Registration { get; }

    public string Path => ItemPath;
    public bool HandlesChildPaths => false;

    public ValueTask HandleMethodAsync(MethodContext context)
    {
        var member = context.Request.MemberAsString;
        var requestInterface = context.Request.InterfaceAsString;
        if (requestInterface == Introspect && member == "Introspect")
        {
            context.ReplyIntrospectXml([Introspection], []);
            return ValueTask.CompletedTask;
        }
        if (requestInterface == Properties)
        {
            var reader = context.Request.GetBodyReader();
            if (reader.ReadString() == Interface)
            {
                if (member == "Get")
                {
                    var property = reader.ReadString();
                    if (PropertyNames.Contains(property))
                    {
                        var writer = context.CreateReplyWriter("v");
                        WriteProperty(ref writer, property);
                        context.Reply(writer.CreateMessage());
                    }
                    else context.ReplyError("org.freedesktop.DBus.Error.UnknownProperty", property);
                }
                else if (member == "GetAll")
                {
                    var writer = context.CreateReplyWriter("a{sv}");
                    var array = writer.WriteDictionaryStart();
                    foreach (var property in PropertyNames)
                    {
                        writer.WriteDictionaryEntryStart();
                        writer.WriteString(property);
                        WriteProperty(ref writer, property);
                    }
                    writer.WriteDictionaryEnd(array);
                    context.Reply(writer.CreateMessage());
                }
                else context.ReplyUnknownMethodError();
            }
            else context.ReplyError("org.freedesktop.DBus.Error.UnknownInterface", requestInterface);
            return ValueTask.CompletedTask;
        }
        if (requestInterface == Interface && member is "Activate" or "SecondaryActivate" or "ContextMenu")
        {
            this.activate();
            context.Reply(context.CreateReplyWriter(null).CreateMessage());
        }
        else if (requestInterface == Interface && member is "Scroll" or "ProvideXdgActivationToken")
            context.Reply(context.CreateReplyWriter(null).CreateMessage());
        else context.ReplyUnknownMethodError();
        return ValueTask.CompletedTask;
    }

    private static void WriteProperty(ref MessageWriter writer, string property)
    {
        switch (property)
        {
            case "Category": writer.WriteVariantString("ApplicationStatus"); break;
            case "Id": case "IconName": writer.WriteVariantString("kazeterm"); break;
            case "Title": writer.WriteVariantString(TerminalStrings.ApplicationName); break;
            case "Status": writer.WriteVariantString("Active"); break;
            case "WindowId": writer.WriteVariantInt32(0); break;
            case "IconThemePath": case "OverlayIconName": case "AttentionIconName": case "AttentionMovieName": writer.WriteVariantString(""); break;
            case "Menu": writer.WriteVariantObjectPath("/"); break;
            case "ItemIsMenu": writer.WriteVariantBool(false); break;
            case "IconPixmap": case "OverlayIconPixmap": case "AttentionIconPixmap":
                writer.WriteVariant(Icon(property == "IconPixmap"));
                break;
            case "ToolTip":
                writer.WriteVariant(VariantValue.Struct("", Icon(false), TerminalStrings.ApplicationName, ""));
                break;
        }
    }

    private static VariantValue Icon(bool include)
    {
        var icons = new Array<Struct<int, int, VariantValue>>();
        if (include)
        {
            foreach (var image in TerminalWindowIcon.Images)
            {
                if (image.Width is not (32 or 48)) continue;
                var data = image.Pixels.Span;
                var pixels = new byte[data.Length];
                for (var index = 0; index < data.Length; index += 4)
                {
                    pixels[index] = data[index + 3];
                    pixels[index + 1] = data[index];
                    pixels[index + 2] = data[index + 1];
                    pixels[index + 3] = data[index + 2];
                }
                icons.Add(Struct.Create(image.Width, image.Height, VariantValue.Array(pixels)));
            }
        }
        return icons;
    }

    private async Task Register()
    {
        if (this.connection is not { } connection) return;
        try
        {
            await connection.ConnectAsync();
            connection.AddMethodHandler(this);
            await connection.RequestNameAsync(this.service);
            var writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader(Watcher, WatcherPath, Watcher, "RegisterStatusNotifierItem", "s");
            writer.WriteString(this.service);
            await connection.CallMethodAsync(writer.CreateMessage());
        }
        catch (DBusErrorReplyException exception) when (exception.ErrorName is "org.freedesktop.DBus.Error.ServiceUnknown" or "org.freedesktop.DBus.Error.NameHasNoOwner")
        {
            // Not every Linux desktop provides a status notifier host.
        }
        catch (Exception exception) when (exception is DBusErrorReplyException or DBusConnectFailedException or System.IO.IOException or System.Net.Sockets.SocketException)
        {
            if (!this.disposed) this.report?.Invoke(exception.Message);
        }
    }

    public void Dispose()
    {
        this.disposed = true;
        this.connection?.Dispose();
    }
}
