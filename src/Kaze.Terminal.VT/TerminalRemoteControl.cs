namespace Kaze.Terminal.VT;

using System.IO.Pipes;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

public sealed class TerminalRemoteRequest
{
    [System.Text.Json.Serialization.JsonPropertyName("command")]
    public string Command { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("target")]
    public string? Target { get; set; }
    [System.Text.Json.Serialization.JsonPropertyName("text")]
    public string? Text { get; set; }
}

public sealed class TerminalRemoteControl(string name, Func<TerminalRemoteRequest, Task<string>> dispatch, Action<string>? error = null) : IDisposable
{
    internal const string DefaultName = "kaze-terminal";
    private readonly CancellationTokenSource cancellation = new();
    public event Action<string>? Event;
    public static string SocketPath(string name) => SocketPath(name, Path.GetTempPath(), Environment.UserName);

    internal static string SocketPath(string name, string temporaryDirectory, string user)
    {
        const int maximum = 103;
        var owner = Encoding.UTF8.GetByteCount(user) <= 14 ? user : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(user)))[..12];
        var directory = "kaze-terminal-" + owner;
        var longest = new string('a', 64) + ".sock";
        if (Encoding.UTF8.GetByteCount(Path.Combine(temporaryDirectory, directory, longest)) > maximum) temporaryDirectory = "/tmp";
        return Path.Combine(temporaryDirectory, directory, name + ".sock");
    }

    public void Start()
    {
        if (!Regex.IsMatch(name, "^[A-Za-z0-9_.-]{1,64}$")) throw new ArgumentException(TerminalStrings.RemoteNameInvalid);
        _ = Task.Run(() => this.Listen(this.cancellation.Token));
    }

    private async Task Listen(CancellationToken token)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                while (!token.IsCancellationRequested)
                {
                    var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    try { await pipe.WaitForConnectionAsync(token); }
                    catch { pipe.Dispose(); throw; }
                    _ = this.Client(pipe, token);
                }
            }
            else
            {
                var path = SocketPath(name);
                if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()) Directory.CreateDirectory(Path.GetDirectoryName(path)!, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                else Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (File.Exists(path)) File.Delete(path);
                using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                socket.Bind(new UnixDomainSocketEndPoint(path));
                if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                socket.Listen(8);
                try
                {
                    while (!token.IsCancellationRequested)
                    {
                        var client = await socket.AcceptAsync(token);
                        _ = this.Client(new NetworkStream(client, true), token);
                    }
                }
                finally { File.Delete(path); }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SocketException) { error?.Invoke(TerminalStrings.RemoteControlError(exception.Message)); }
    }

    private async Task Client(Stream stream, CancellationToken token)
    {
        using (stream)
        {
            try
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromSeconds(10));
                using var reader = new StreamReader(stream, Encoding.UTF8, false, 1024, true);
                var line = new StringBuilder();
                while (line.Length <= 64 * 1024)
                {
                    var buffer = new char[1];
                    if (await reader.ReadAsync(buffer, deadline.Token) == 0) return;
                    if (buffer[0] == '\n') break;
                    line.Append(buffer[0]);
                }
                if (line.Length > 64 * 1024) return;
                var request = JsonSerializer.Deserialize(line.ToString(), TerminalJsonContext.Default.TerminalRemoteRequest);
                if (request is null) return;
                if (request.Command == "events")
                {
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(TerminalIds.RemoteOk + "\n"), deadline.Token);
                    deadline.CancelAfter(Timeout.InfiniteTimeSpan);
                    using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
                    Action<string> listener = value => { try { var bytes = Encoding.UTF8.GetBytes(value + "\n"); if (bytes.Length <= 64 * 1024) lock (stream) stream.Write(bytes); } catch (Exception exception) when (exception is IOException or ObjectDisposedException) { lifetime.Cancel(); } };
                    this.Event += listener;
                    try
                    {
                        var buffer = new char[1];
                        while (await reader.ReadAsync(buffer, lifetime.Token) > 0) { }
                    }
                    finally { this.Event -= listener; }
                    return;
                }
                var response = await dispatch(request).WaitAsync(deadline.Token);
                var encoded = Encoding.UTF8.GetBytes(response + "\n");
                if (encoded.Length > 1024 * 1024) return;
                await stream.WriteAsync(encoded, deadline.Token);
                await stream.FlushAsync(deadline.Token);
            }
            catch (Exception exception) when (exception is IOException or JsonException or OperationCanceledException) { }
        }
    }

    public static async Task<string> Send(string name, TerminalRemoteRequest request)
    {
        using var stream = await Connect(name);
        await stream.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request, TerminalJsonContext.Default.TerminalRemoteRequest) + "\n"));
        using var reader = new StreamReader(stream);
        return (await reader.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10))).TrimEnd('\n', '\r');
    }

    public static async Task StreamEvents(string name, Action<string> receive, CancellationToken cancellation)
    {
        using var stream = await Connect(name);
        await stream.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new TerminalRemoteRequest { Command = "events" }, TerminalJsonContext.Default.TerminalRemoteRequest) + "\n"), cancellation);
        using var reader = new StreamReader(stream);
        while (await reader.ReadLineAsync(cancellation) is { } line) if (line != TerminalIds.RemoteOk) receive(line);
    }

    private static async Task<Stream> Connect(string name)
    {
        Stream stream;
        if (OperatingSystem.IsWindows())
        {
            var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(2000);
            stream = pipe;
        }
        else
        {
            var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(SocketPath(name)));
            stream = new NetworkStream(socket, true);
        }
        return stream;
    }

    public void Dispose() => this.cancellation.Cancel();
    public void Publish(string value) => this.Event?.Invoke(value);
}
