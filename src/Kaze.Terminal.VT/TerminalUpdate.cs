namespace Kaze.Terminal.VT;

using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

public sealed class TerminalUpdateManifest
{
    [System.Text.Json.Serialization.JsonPropertyName("version")]
    public string Version { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("url")]
    public string Url { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("sha256")]
    public string Sha256 { get; set; } = "";
}

public sealed class TerminalUpdate(string url, HttpClient? client = null)
{
    private readonly HttpClient http = client ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
    private TerminalUpdateManifest? manifest;
    private string? staged;
    private bool archive;
    public string? Staged => this.staged;
    public string Url => url;
    public bool IsUpdateAvailable => this.manifest is not null;

    public async Task<string> Check(Version? current = null)
    {
        current ??= typeof(TerminalUpdate).Assembly.GetName().Version ?? new Version(0, 0);
        var source = new Uri(url, UriKind.Absolute);
        if (source.Scheme != "https" && !source.IsLoopback) throw new InvalidDataException(TerminalStrings.InsecureUpdateUrl);
        var text = await this.http.GetStringAsync(source);
        var value = JsonSerializer.Deserialize(text, TerminalJsonContext.Default.TerminalUpdateManifest);
        if (value is null || !Version.TryParse(value.Version, out var available) || !Uri.TryCreate(value.Url, UriKind.Absolute, out var download) || download.Scheme != "https" && !download.IsLoopback) throw new InvalidDataException(TerminalStrings.InvalidUpdateManifest);
        if (available <= current) { this.manifest = null; return TerminalStrings.AlreadyUpToDate; }
        if (value.Sha256.Length != 64 || !value.Sha256.All(Uri.IsHexDigit)) throw new InvalidDataException(TerminalStrings.UpdateDigestRequired);
        this.manifest = value;
        return TerminalStrings.UpdateAvailable(available);
    }

    public async Task<string> Download()
    {
        if (this.manifest is not { } manifest) throw new InvalidDataException(TerminalStrings.NoUpdateSelected);
        using var response = await this.http.GetAsync(manifest.Url, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > 256 * 1024 * 1024) throw new InvalidDataException(TerminalStrings.UpdateFileTooLarge);
        await using var content = await response.Content.ReadAsStreamAsync();
        using var downloaded = new MemoryStream();
        var bytesBuffer = new byte[8192]; int count;
        while ((count = await content.ReadAsync(bytesBuffer)) > 0)
        {
            if (downloaded.Length + count > 256 * 1024 * 1024) throw new InvalidDataException(TerminalStrings.UpdateFileTooLarge);
            downloaded.Write(bytesBuffer, 0, count);
        }
        var bytes = downloaded.ToArray();
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(manifest.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(TerminalStrings.UpdateDigestMismatch);
        var directory = Directory.CreateTempSubdirectory("kaze-update-");
        var path = Path.Combine(directory.FullName, "update.bin");
        await File.WriteAllBytesAsync(path, bytes);
        if (bytes.Length >= 2 && bytes[0] == 0x50 && bytes[1] == 0x4b)
        {
            using var input = new MemoryStream(bytes);
            using var zip = new ZipArchive(input, ZipArchiveMode.Read);
            var output = Path.Combine(directory.FullName, "contents");
            Directory.CreateDirectory(output);
            foreach (var entry in zip.Entries)
            {
                var relative = entry.FullName.Replace('\\', '/');
                if (relative.StartsWith('/') || relative.Contains(':') || relative.Split('/').Any(part => part is ".." or ".")) throw new InvalidDataException(TerminalStrings.UnsafeUpdateArchive);
                if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000) throw new InvalidDataException(TerminalStrings.UpdateSymbolicLink);
                var target = Path.GetFullPath(Path.Combine(output, relative));
                if (!target.StartsWith(output + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw new InvalidDataException(TerminalStrings.UnsafeUpdatePath);
                if (entry.Name.Length == 0) { Directory.CreateDirectory(target); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target);
            }
            File.Delete(path);
            this.staged = output;
            this.archive = true;
        }
        else { this.staged = path; this.archive = false; }
        return this.staged;
    }

    public void Install()
    {
        if (this.staged is not { } file || !File.Exists(file) && !Directory.Exists(file)) throw new InvalidDataException(TerminalStrings.DownloadUpdateFirst);
        var process = Environment.ProcessPath ?? throw new InvalidDataException(TerminalStrings.CannotLocateExecutable);
        var directory = Path.GetDirectoryName(process)!;
        var destination = Path.Combine(directory, Path.GetFileName(process));
        var script = Path.Combine(this.archive ? Path.GetDirectoryName(file)! : Path.GetDirectoryName(file)!, OperatingSystem.IsWindows() ? "install.ps1" : "install.sh");
        var pid = Environment.ProcessId;
        if (OperatingSystem.IsWindows())
        {
            var copy = this.archive ? "Copy-Item -Path (Join-Path $source '*') -Destination $root -Recurse -Force" : "Move-Item $source $target -Force";
            var data = $"$source = '{file.Replace("'", "''")}'; $target = '{destination.Replace("'", "''")}'; $root = '{directory.Replace("'", "''")}'; Wait-Process -Id {pid} -ErrorAction SilentlyContinue; {copy}; Start-Process $target";
            File.WriteAllText(script, data);
            Process.Start(new ProcessStartInfo("powershell.exe") { UseShellExecute = false, ArgumentList = { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script } });
        }
        else
        {
            static string Quote(string value) => "'" + value.Replace("'", "'\\''") + "'";
            File.WriteAllText(script, "#!/bin/sh\nwhile kill -0 " + pid + " 2>/dev/null; do sleep 1; done\n" + (this.archive ? "cp -R " + Quote(file) + "/. " + Quote(directory) + "/" : "mv -f " + Quote(file) + " " + Quote(destination)) + "\nchmod +x " + Quote(destination) + "\n" + Quote(destination) + " &\n");
            Process.Start(new ProcessStartInfo("/bin/sh") { UseShellExecute = false, ArgumentList = { script } });
        }
    }
}
