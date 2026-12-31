namespace Kaze.Terminal.Tests;

using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

public sealed class TerminalPublishTests
{
    [Fact]
    public void StandaloneExecutableUsesKazetermIdentity()
    {
        Assert.Equal("kazeterm", typeof(Application).Assembly.GetName().Name);
        Assert.Equal("Kaze.Terminal.VT", typeof(Kaze.Terminal.VT.TerminalBuffer).Assembly.GetName().Name);
        Assert.Equal("Kaze.Terminal.UI", typeof(Kaze.Terminal.UI.TerminalUi).Assembly.GetName().Name);
    }

    [Fact]
    public void ApplicationPublishesItsIconAndBundledFontLicense()
    {
        using var result = JsonDocument.Parse(RunMsbuild("src/Kaze.Terminal/Kaze.Terminal.csproj", "-getProperty:ApplicationIcon", "-getItem:None"));
        Assert.EndsWith("assets/icons/kazeterm.ico", result.RootElement.GetProperty("Properties").GetProperty("ApplicationIcon").GetString()!.Replace('\\', '/'));
        var items = result.RootElement.GetProperty("Items").GetProperty("None").EnumerateArray().Where(item => item.TryGetProperty("Link", out var link) && link.GetString() is "kazeterm.png" or "LICENSE-CascadiaCodeNF").ToArray();
        Assert.Equal(2, items.Length);
        Assert.All(items, item => Assert.Equal("PreserveNewest", item.GetProperty("CopyToPublishDirectory").GetString()));
    }

    [Fact]
    public void ConPtyCopiesOnlyTheSelectedRuntime()
    {
        var host = OperatingSystem.IsWindows() ? RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "win-x64",
            Architecture.Arm64 => "win-arm64",
            Architecture.X86 => "win-x86",
            _ => null
        } : null;
        AssertRuntime(null, host);
        AssertRuntime("win-x64", "win-x64");
        AssertRuntime("win-arm64", "win-arm64");
        AssertRuntime("win-x86", "win-x86");
        AssertRuntime("linux-x64", null);
    }

    [Fact]
    public void VtNugetPackageHasPublicMetadataAndPrivateNativeDependency()
    {
        using var result = JsonDocument.Parse(RunMsbuild("src/Kaze.Terminal.VT/Kaze.Terminal.VT.csproj",
            "-getProperty:IsPackable,PackageId,PackageVersion,Authors,PackageLicenseExpression,PackageReadmeFile,PackageIcon,PackageProjectUrl,RepositoryUrl,RepositoryType,TargetFrameworks", "-getItem:PackageReference"));
        var properties = result.RootElement.GetProperty("Properties");
        var frameworks = properties.GetProperty("TargetFrameworks").GetString()!.Split(';');
        Assert.Equal("net11.0", frameworks[0]);
        Assert.Contains("net10.0", frameworks);
        Assert.Contains("net8.0", frameworks);
        Assert.Equal("true", properties.GetProperty("IsPackable").GetString());
        Assert.Equal("Kaze.Terminal.VT", properties.GetProperty("PackageId").GetString());
        Assert.False(string.IsNullOrWhiteSpace(properties.GetProperty("PackageVersion").GetString()));
        Assert.Equal("Kazeterm contributors", properties.GetProperty("Authors").GetString());
        Assert.Equal("BSD-3-Clause", properties.GetProperty("PackageLicenseExpression").GetString());
        Assert.Equal("README.md", properties.GetProperty("PackageReadmeFile").GetString());
        Assert.Equal("kazeterm.png", properties.GetProperty("PackageIcon").GetString());
        Assert.Equal("https://github.com/fallenwood/kazeterm", properties.GetProperty("PackageProjectUrl").GetString());
        Assert.Equal("https://github.com/fallenwood/kazeterm.git", properties.GetProperty("RepositoryUrl").GetString());
        Assert.Equal("git", properties.GetProperty("RepositoryType").GetString());
        var packages = result.RootElement.GetProperty("Items").GetProperty("PackageReference").EnumerateArray().ToArray();
        var native = Assert.Single(packages, package => package.GetProperty("Identity").GetString() == "Microsoft.Windows.Console.ConPTY");
        Assert.Equal("all", native.GetProperty("PrivateAssets").GetString());
        Assert.Contains(packages, package => package.GetProperty("Identity").GetString() == "Tomlyn");
        Assert.Contains(packages, package => package.GetProperty("Identity").GetString() == "ZLinq");
    }

    [Fact]
    public void TerminalPropagatesTheSelectedRuntimeToItsDependencies()
    {
        foreach (var (project, reference) in new[]
        {
            ("src/Kaze.Terminal/Kaze.Terminal.csproj", "Kaze.Terminal.UI.csproj"),
            ("src/Kaze.Terminal.UI/Kaze.Terminal.UI.csproj", "Kaze.Terminal.VT.csproj")
        })
        {
            using var result = JsonDocument.Parse(RunMsbuild(project, "-getItem:ProjectReference", "-p:RuntimeIdentifier=win-x64"));
            var item = result.RootElement.GetProperty("Items").GetProperty("ProjectReference").EnumerateArray()
                .Single(item => item.GetProperty("Identity").GetString()!.EndsWith(reference, StringComparison.OrdinalIgnoreCase));
            Assert.Contains("ConPtyRuntimeIdentifier=win-x64", item.GetProperty("AdditionalProperties").GetString()!);
        }
    }

    [Fact]
    public void MacOSCrossBuildUsesThePackageAndGeneratesSystemLinkerStubs()
    {
        using var packages = JsonDocument.Parse(RunMsbuild("src/Kaze.Terminal/Kaze.Terminal.csproj", "-getItem:PackageReference", "-p:RuntimeIdentifier=osx-x64"));
        var references = packages.RootElement.GetProperty("Items").GetProperty("PackageReference").EnumerateArray().ToArray();
        if (OperatingSystem.IsMacOS())
        {
            Assert.DoesNotContain(references, item => item.GetProperty("Identity").GetString() == "Fallenwood.PublishAotCross");
            return;
        }

        var cross = Assert.Single(references, item => item.GetProperty("Identity").GetString() == "Fallenwood.PublishAotCross");
        Assert.Equal("all", cross.GetProperty("PrivateAssets").GetString());

        var directory = Path.Combine(Path.GetTempPath(), "kaze-macos-sdk-" + Guid.NewGuid().ToString("N"), "sdk with spaces");
        Directory.CreateDirectory(directory);
        try
        {
            RunMsbuild("src/Kaze.Terminal/Kaze.Terminal.csproj", "-t:PrepareKazetermMacOSCrossSdk", "-p:RuntimeIdentifier=osx-x64",
                "-p:KazetermMacOSCrossSdk=" + directory + Path.DirectorySeparatorChar);
            foreach (var framework in new[] { "CoreFoundation", "CryptoKit", "Foundation", "Network", "Security", "GSS" })
            {
                var stub = Path.Combine(directory, "System", "Library", "Frameworks", framework + ".framework", framework + ".tbd");
                var content = File.ReadAllText(stub);
                Assert.Contains($"install-name: /System/Library/Frameworks/{framework}.framework/Versions/A/{framework}", content);
                Assert.Contains("targets: [ x86_64-macos, arm64-macos ]", content);
            }
            foreach (var (library, installName) in new[]
            {
                ("libobjc", "/usr/lib/libobjc.A.dylib"),
                ("libicucore", "/usr/lib/libicucore.A.dylib"),
                ("swift/libswiftCore", "/usr/lib/swift/libswiftCore.dylib"),
                ("swift/libswiftFoundation", "/usr/lib/swift/libswiftFoundation.dylib")
            })
            {
                var stub = Path.Combine(directory, "usr", "lib", library.Replace('/', Path.DirectorySeparatorChar) + ".tbd");
                var content = File.ReadAllText(stub);
                Assert.Contains("install-name: " + installName, content);
            }
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(directory)!, true);
        }
    }

    [Fact]
    public void FrameworkDependentPublishKeepsOnlyTheHostRuntimeAndGenericAssets()
    {
        var directory = Path.Combine(Path.GetTempPath(), "kaze-publish-filter-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var root = typeof(TerminalPublishTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .Single(attribute => attribute.Key == "KazeRepositoryRoot").Value!;
            var targets = Path.Combine(root, "Directory.Build.targets");
            var project = Path.Combine(directory, "Kaze.Terminal.proj");
            var output = Path.Combine(directory, "runtime-files.txt");
            File.WriteAllText(project, $$"""
                <Project>
                  <Import Project="{{targets}}" />
                  <ItemGroup>
                    <ResolvedFileToPublish Include="app.dll"><RelativePath>app.dll</RelativePath></ResolvedFileToPublish>
                    <ResolvedFileToPublish Include="win-arm64"><RelativePath>runtimes/win-arm64/native/conpty.dll</RelativePath></ResolvedFileToPublish>
                    <ResolvedFileToPublish Include="win-x64"><RelativePath>runtimes/win-x64/native/conpty.dll</RelativePath></ResolvedFileToPublish>
                    <ResolvedFileToPublish Include="win"><RelativePath>runtimes/win/native/generic.dll</RelativePath></ResolvedFileToPublish>
                    <ResolvedFileToPublish Include="linux-x64"><RelativePath>runtimes/linux-x64/native/lib.so</RelativePath></ResolvedFileToPublish>
                    <ResolvedFileToPublish Include="linux-musl-x64"><RelativePath>runtimes/linux-musl-x64/native/lib.so</RelativePath></ResolvedFileToPublish>
                    <ResolvedFileToPublish Include="linux"><RelativePath>runtimes/linux/native/generic.so</RelativePath></ResolvedFileToPublish>
                    <ResolvedFileToPublish Include="osx"><RelativePath>runtimes/osx/native/generic.dylib</RelativePath></ResolvedFileToPublish>
                    <ResolvedFileToPublish Include="osx-x64"><RelativePath>runtimes/osx-x64/native/lib.dylib</RelativePath></ResolvedFileToPublish>
                    <ResolvedFileToPublish Include="osx-arm64"><RelativePath>runtimes/osx-arm64/native/lib.dylib</RelativePath></ResolvedFileToPublish>
                    <ResolvedFileToPublish Include="unix"><RelativePath>runtimes/unix/native/generic.so</RelativePath></ResolvedFileToPublish>
                    <ResolvedFileToPublish Include="any"><RelativePath>runtimes/any/native/generic</RelativePath></ResolvedFileToPublish>
                    <ResolvedFileToPublish Include="unknown"><RelativePath>runtimes/unknown/native/foreign</RelativePath></ResolvedFileToPublish>
                    <ResolvedFileToPublish Include="backslash"><RelativePath>runtimes\win-x64\native\backslash.dll</RelativePath></ResolvedFileToPublish>
                  </ItemGroup>
                  <Target Name="WriteFilteredRuntimeFiles" DependsOnTargets="FilterPublishRuntimes">
                    <WriteLinesToFile File="$(PublishRuntimeResult)" Lines="@(ResolvedFileToPublish->'%(RelativePath)')" Overwrite="true" />
                  </Target>
                </Project>
                """);

            foreach (var (runtime, expected) in new[]
            {
                ("win-arm64", new[] { "app.dll", "runtimes/win-arm64/native/conpty.dll", "runtimes/win/native/generic.dll", "runtimes/any/native/generic" }),
                ("win-x64", new[] { "app.dll", "runtimes/win-x64/native/conpty.dll", "runtimes/win/native/generic.dll", "runtimes/any/native/generic", "runtimes/win-x64/native/backslash.dll" }),
                ("linux-x64", new[] { "app.dll", "runtimes/linux-x64/native/lib.so", "runtimes/linux/native/generic.so", "runtimes/unix/native/generic.so", "runtimes/any/native/generic" }),
                ("linux-musl-x64", new[] { "app.dll", "runtimes/linux-musl-x64/native/lib.so", "runtimes/linux/native/generic.so", "runtimes/unix/native/generic.so", "runtimes/any/native/generic" }),
                ("osx-x64", new[] { "app.dll", "runtimes/osx/native/generic.dylib", "runtimes/osx-x64/native/lib.dylib", "runtimes/unix/native/generic.so", "runtimes/any/native/generic" }),
                ("osx-arm64", new[] { "app.dll", "runtimes/osx/native/generic.dylib", "runtimes/osx-arm64/native/lib.dylib", "runtimes/unix/native/generic.so", "runtimes/any/native/generic" })
            })
            {
                RunMsbuild(project, "-t:WriteFilteredRuntimeFiles", "-p:NETCoreSdkRuntimeIdentifier=" + runtime, "-p:PublishRuntimeResult=" + output);
                var paths = File.ReadAllLines(output).Select(path => path.Replace('\\', '/')).ToArray();
                Assert.Equal(expected, paths);
            }
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void PublishRemovesOnlyStalePackageFilesAndEmptyRuntimeDirectories()
    {
        var directory = Path.Combine(Path.GetTempPath(), "kaze-publish-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            foreach (var runtime in new[] { "win-x64", "win-arm64", "win-x86" })
            {
                var native = Path.Combine(directory, "runtimes", runtime, "native");
                Directory.CreateDirectory(native);
                File.WriteAllText(Path.Combine(native, "conpty.dll"), runtime);
                File.WriteAllText(Path.Combine(native, "OpenConsole.exe"), runtime);
            }

            var stalePackage = Path.Combine(directory, "runtimes", "linux-x64", "native", "libSkiaSharp.so");
            Directory.CreateDirectory(Path.GetDirectoryName(stalePackage)!);
            File.WriteAllText(stalePackage, "stale");
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(stalePackage)!, "libHarfBuzzSharp.so"), "stale");
            var staleWindowsPackage = Path.Combine(directory, "runtimes", "win-x64", "native", "wgpu_native.dll");
            File.WriteAllText(staleWindowsPackage, "stale");
            var currentPackage = Path.Combine(directory, "runtimes", "win-arm64", "native", "glfw3.dll");
            File.WriteAllText(currentPackage, "current");
            var currentHarfBuzz = Path.Combine(directory, "runtimes", "win-arm64", "native", "libHarfBuzzSharp.dll");
            File.WriteAllText(currentHarfBuzz, "current");
            var genericPackage = Path.Combine(directory, "runtimes", "win", "native", "libSkiaSharp.dll");
            Directory.CreateDirectory(Path.GetDirectoryName(genericPackage)!);
            File.WriteAllText(genericPackage, "generic");
            var unrelated = Path.Combine(directory, "runtimes", "win-x86", "native", ".keep");
            File.WriteAllText(unrelated, "keep");
            var unrelatedRuntime = Path.Combine(directory, "runtimes", "other", "native", "keep.dll");
            Directory.CreateDirectory(Path.GetDirectoryName(unrelatedRuntime)!);
            File.WriteAllText(unrelatedRuntime, "keep");

            RunMsbuild("src/Kaze.Terminal/Kaze.Terminal.csproj", "-t:RemoveStalePublishRuntimes", "-p:RuntimeIdentifier=win-arm64", "-p:PublishDir=" + directory + Path.DirectorySeparatorChar);
            Assert.True(File.Exists(Path.Combine(directory, "runtimes", "win-arm64", "native", "conpty.dll")));
            Assert.True(File.Exists(Path.Combine(directory, "runtimes", "win-arm64", "native", "OpenConsole.exe")));
            Assert.True(File.Exists(currentPackage));
            Assert.True(File.Exists(currentHarfBuzz));
            Assert.True(File.Exists(genericPackage));
            Assert.False(Directory.Exists(Path.Combine(directory, "runtimes", "linux-x64")));
            Assert.False(Directory.Exists(Path.Combine(directory, "runtimes", "win-x64")));
            Assert.False(File.Exists(Path.Combine(directory, "runtimes", "win-x86", "native", "conpty.dll")));
            Assert.False(File.Exists(Path.Combine(directory, "runtimes", "win-x86", "native", "OpenConsole.exe")));
            Assert.True(File.Exists(unrelated));
            Assert.True(File.Exists(unrelatedRuntime));

            RunMsbuild("src/Kaze.Terminal/Kaze.Terminal.csproj", "-t:RemoveStalePublishRuntimes", "-p:RuntimeIdentifier=linux-x64", "-p:PublishDir=" + directory + Path.DirectorySeparatorChar);
            Assert.False(Directory.Exists(Path.Combine(directory, "runtimes", "win-arm64")));
            Assert.False(Directory.Exists(Path.Combine(directory, "runtimes", "win")));
            Assert.True(File.Exists(unrelated));
            Assert.True(File.Exists(unrelatedRuntime));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private static void AssertRuntime(string? requested, string? expected)
    {
        var arguments = new List<string> { "-getItem:None" };
        if (requested is not null)
        {
            arguments.Add("-p:RuntimeIdentifier=" + requested);
        }

        using var result = JsonDocument.Parse(RunMsbuild("src/Kaze.Terminal.VT/Kaze.Terminal.VT.csproj", [.. arguments]));
        var native = result.RootElement.GetProperty("Items").GetProperty("None").EnumerateArray()
            .Where(item => item.TryGetProperty("Link", out var link) && link.GetString()?.Replace('\\', '/').StartsWith("runtimes/", StringComparison.Ordinal) == true)
            .ToArray();
        var packed = native.Select(item => item.GetProperty("Link").GetString()!.Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();
        var expectedPacked = new[] { "win-x64", "win-arm64", "win-x86" }
            .SelectMany(runtime => new[] { $"runtimes/{runtime}/native/OpenConsole.exe", $"runtimes/{runtime}/native/conpty.dll" })
            .Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(expectedPacked, packed);
        Assert.All(native, item =>
        {
            var path = item.GetProperty("Link").GetString()!.Replace('\\', '/');
            Assert.Equal("true", item.GetProperty("Pack").GetString());
            Assert.Equal(path[..(path.LastIndexOf('/') + 1)], item.GetProperty("PackagePath").GetString());
        });
        var copied = native.Where(item => item.TryGetProperty("CopyToOutputDirectory", out var copy) && copy.GetString() == "PreserveNewest").ToArray();
        Assert.All(copied, item => Assert.Equal("PreserveNewest", item.GetProperty("CopyToPublishDirectory").GetString()));
        var paths = copied.Select(item => item.GetProperty("Link").GetString()!.Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();
        if (expected is null)
        {
            Assert.Empty(paths);
            return;
        }

        Assert.Equal(new[] { $"runtimes/{expected}/native/OpenConsole.exe", $"runtimes/{expected}/native/conpty.dll" }, paths);
    }

    private static string RunMsbuild(string project, params string[] arguments)
    {
        var root = typeof(TerminalPublishTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "KazeRepositoryRoot").Value!;
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Path.GetFullPath(root),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        start.ArgumentList.Add("msbuild");
        start.ArgumentList.Add(project);
        start.ArgumentList.Add("-nologo");
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        var stdout = output.GetAwaiter().GetResult();
        var stderr = error.GetAwaiter().GetResult();
        Assert.True(process.ExitCode == 0, stdout + stderr);
        return stdout;
    }
}
