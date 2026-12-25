#requires -Version 7.0
# No Pester or restored NuGet packages are required for these script tests.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'check-workspace.ps1')

function Assert-True {
  param([bool]$Condition, [string]$Message)
  if (-not $Condition) { throw $Message }
}

function Assert-License {
  param([IO.Compression.ZipArchive]$Zip, [string]$Path)
  $entry = $Zip.GetEntry($Path)
  Assert-True ($null -ne $entry) "Missing $Path"
  $reader = [IO.StreamReader]::new($entry.Open())
  try {
    $text = $reader.ReadToEnd()
    Assert-True ($text.Contains('BSD 3-Clause License')) 'Missing BSD 3-Clause license'
    Assert-True ($text.Contains('Kazeterm contributors')) 'Missing Kazeterm copyright holder'
  } finally { $reader.Dispose() }
}

function Assert-NoDebugSymbols {
  param([IO.Compression.ZipArchive]$Zip)
  $symbols = @($Zip.Entries | Where-Object { $_.FullName -match '\.(pdb|dbg|debug|dsym|dwarf|sym)(/|$)' })
  if ($symbols.Count -ne 0) { throw "Debug symbols were packaged: $($symbols[0].FullName)" }
}

function New-Fixture {
  param([string]$Root)
  $null = New-Item -ItemType Directory -Force -Path $Root
  $editor = Join-Path $Root 'src/Kaze'
  if (Test-Path -LiteralPath $editor) { Remove-Item -LiteralPath $editor -Recurse -Force }
  Set-Content -LiteralPath (Join-Path $Root 'global.json') -Value '{"sdk":{"version":"11.0.100"}}'
  Set-Content -LiteralPath (Join-Path $Root 'Directory.Packages.props') -Value '<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup><ItemGroup><PackageVersion Include="Tomlyn" Version="1.0" /><PackageVersion Include="SkiaSharp" Version="1.0" /></ItemGroup></Project>'
  $members = @($script:ProjectPaths.Values | ForEach-Object { '<Project Path="' + $_ + '" />' }) -join "`n"
  Set-Content -LiteralPath (Join-Path $Root 'Kazeterm.slnx') -Value "<Solution>$members</Solution>"
  foreach ($entry in $script:ProjectPaths.GetEnumerator()) {
    $name = $entry.Key
    $file = Join-Path $Root $entry.Value
    $null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $file)
    $references = @($script:AllowedDependencies[$name] | ForEach-Object {
      $target = Join-Path $Root $script:ProjectPaths[$_]
      $relative = [IO.Path]::GetRelativePath((Split-Path -Parent $file), $target).Replace('\', '/')
      '<ProjectReference Include="' + $relative + '" />'
    }) -join "`n"
    $package = if ($name -eq 'Kaze.Terminal.VT') { '<PackageReference Include="Tomlyn" />' } else { '' }
    Set-Content -LiteralPath $file -Value "<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup><ItemGroup>$references$package</ItemGroup></Project>"
  }
}

function Set-FixtureProject {
  param([string]$Root, [string]$Name, [string]$Item)
  $file = Join-Path $Root $script:ProjectPaths[$Name]
  [xml]$project = Get-Content -LiteralPath $file -Raw
  $group = $project.Project.SelectSingleNode('ItemGroup')
  $group.InnerXml += $Item
  $project.Save($file)
}

function Invoke-RegressionTest {
  param([string]$Name, [scriptblock]$Body)
  try {
    & $Body
    Write-Host "PASS: $Name"
  } catch {
    $script:Failures++
    [Console]::Error.WriteLine("FAIL: ${Name}: $($_.Exception.Message)")
  }
}

$script:Failures = 0
$directory = Join-Path ([IO.Path]::GetTempPath()) "kazeterm-workspace-$([guid]::NewGuid())"
$null = New-Item -ItemType Directory -Path $directory
try {
  $fixture = Join-Path $directory 'fixture'
  New-Fixture $fixture
  Invoke-RegressionTest 'Allowed standalone graph and central versions' {
    $violations = @(Get-WorkspaceViolations -Root $fixture)
    Assert-True ($violations.Count -eq 0) ($violations -join '; ')
    try {
      Set-FixtureProject $fixture 'Kaze.Terminal' '<Sdk Name="PublishWithSatoriGC" Version="1.0" />'
      $violations = @(Get-WorkspaceViolations -Root $fixture)
      Assert-True ($violations.Count -eq 0) ($violations -join '; ')
      $project = Join-Path $fixture $script:ProjectPaths['Kaze.Terminal']
      [xml]$xml = Get-Content -LiteralPath $project -Raw
      $xml.Project.SetAttribute('Sdk', 'Unexpected.Sdk')
      $xml.Save($project)
      $violations = @(Get-WorkspaceViolations -Root $fixture)
      Assert-True (@($violations | Where-Object { $_ -like '*expected Microsoft.NET.Sdk*' }).Count -eq 1) ($violations -join '; ')
    } finally { New-Fixture $fixture }
  }
  Invoke-RegressionTest 'VT rejects GUI packages and forbidden project edges' {
    Set-FixtureProject $fixture 'Kaze.Terminal.VT' '<PackageReference Include="SkiaSharp" /><ProjectReference Include="../Kaze.Terminal.UI/Kaze.Terminal.UI.csproj" />'
    $violations = @(Get-WorkspaceViolations -Root $fixture)
    Assert-True (@($violations | Where-Object { $_ -like '*must remain independent*SkiaSharp*' }).Count -gt 0) ($violations -join '; ')
    Assert-True (@($violations | Where-Object { $_ -like '*forbidden project dependency Kaze.Terminal.UI*' }).Count -gt 0) ($violations -join '; ')
    New-Fixture $fixture
  }
  Invoke-RegressionTest 'Package versions are centralized and editor projects are not allowed' {
    Set-FixtureProject $fixture 'Kaze.Terminal' '<PackageReference Include="Tomlyn" Version="2.0" />'
    $file = Join-Path $fixture 'src/Kaze/Kaze.csproj'
    $null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $file)
    Set-Content -LiteralPath $file -Value '<Project />'
    $violations = @(Get-WorkspaceViolations -Root $fixture)
    Assert-True (@($violations | Where-Object { $_ -like '*declare Tomlyn version*' }).Count -gt 0) ($violations -join '; ')
    Assert-True (@($violations | Where-Object { $_ -like '*Kaze.csproj: undeclared project*' }).Count -gt 0) ($violations -join '; ')
    New-Fixture $fixture
  }
  Invoke-RegressionTest 'The solution and SDK pin are checked' {
    Set-Content -LiteralPath (Join-Path $fixture 'Kazeterm.slnx') -Value '<Solution><Project Path="src/Kaze/Kaze.csproj" /></Solution>'
    Set-Content -LiteralPath (Join-Path $fixture 'global.json') -Value '{"sdk":{"version":"10.0.100"}}'
    $violations = @(Get-WorkspaceViolations -Root $fixture)
    Assert-True (@($violations | Where-Object { $_ -like '*missing from Kazeterm.slnx*' }).Count -gt 0) ($violations -join '; ')
    Assert-True (@($violations | Where-Object { $_ -like '*undeclared solution member*' }).Count -gt 0) ($violations -join '; ')
    Assert-True (@($violations | Where-Object { $_ -like '*pin .NET 11*' }).Count -gt 0) ($violations -join '; ')
  }
  Invoke-RegressionTest 'Build workflows use Windows hosts and cross-build Unix on Windows ARM64' {
    $expected = @{
      'win-x64' = 'windows-latest'
      'win-arm64' = 'windows-11-arm'
      'linux-x64' = 'windows-11-arm'
      'linux-arm64' = 'windows-11-arm'
      'osx-x64' = 'windows-11-arm'
      'osx-arm64' = 'windows-11-arm'
    }
    foreach ($name in @('ci', 'pr')) {
      $workflow = Get-Content -LiteralPath (Join-Path $PSScriptRoot "../.github/workflows/$name.yaml") -Raw
      foreach ($lineEnding in @("`n", "`r`n")) {
        $normalized = $workflow -replace '\r?\n', $lineEnding
        $rows = [regex]::Matches($normalized, '(?m)^[ \t]+- os: ([^\r\n]+)\r?\n[ \t]+runtime: ([^\r\n]+)')
        Assert-True ($rows.Count -eq $expected.Count) "$name workflow has unexpected build hosts or targets"
        foreach ($row in $rows) {
          $runnerHost = $row.Groups[1].Value.Trim()
          $runtime = $row.Groups[2].Value.Trim()
          Assert-True ($expected.ContainsKey($runtime)) "$name workflow has an unexpected target: $runtime"
          Assert-True ($runnerHost -eq $expected[$runtime]) "$name workflow builds $runtime on $runnerHost"
        }
        $coverage = [regex]::Matches($normalized, "(?m)^[ \t]+if: matrix\.runtime == 'win-x64'[ \t]*\r?$")
        Assert-True ($coverage.Count -eq 2) "$name workflow must collect and upload coverage once on Windows"
      }
    }
  }
  Invoke-RegressionTest 'Test workflows preserve failure diagnostics and coverage' {
    foreach ($name in @('ci', 'pr')) {
      $workflow = Get-Content -LiteralPath (Join-Path $PSScriptRoot "../.github/workflows/$name.yaml") -Raw
      $test = [regex]::Match($workflow, '(?m)^[ \t]+- name: Test\r?\n[ \t]+id: test\r?\n[ \t]+run: ([^\r\n]+)')
      $coverage = [regex]::Match($workflow, '(?m)^[ \t]+- name: Coverage\r?\n[ \t]+id: coverage\r?\n[ \t]+if: ([^\r\n]+)\r?\n[ \t]+run: ([^\r\n]+)')
      Assert-True ($test.Success -and $coverage.Success) "$name workflow must identify the test and coverage steps"
      foreach ($command in @($test.Groups[1].Value, $coverage.Groups[2].Value)) {
        foreach ($flag in @('--logger "console;verbosity=normal"', '--logger "trx;', '--blame-crash', '--blame-crash-dump-type mini')) {
          Assert-True ($command.Contains($flag)) "$name workflow is missing $flag"
        }
        Assert-True (-not $command.Contains('--blame-crash-collect-always')) "$name workflow must collect dumps only when the host crashes"
      }
      Assert-True ($test.Groups[1].Value.Contains('--results-directory TestResults')) "$name workflow must store test diagnostics"
      Assert-True ($coverage.Groups[2].Value.Contains('--collect:"XPlat Code Coverage" --results-directory coverage')) "$name workflow must still collect coverage"
      $diagnostics = [regex]::Match($workflow, '(?m)^[ \t]+- name: Upload test diagnostics\r?\n[ \t]+if: ([^\r\n]+)\r?\n[ \t]+uses: [^\r\n]+\r?\n[ \t]+with:\r?\n[ \t]+name: ([^\r\n]+)\r?\n[ \t]+path: \|\r?\n((?:[ \t]+[^\r\n]+\r?\n)+)[ \t]+if-no-files-found: ignore')
      Assert-True $diagnostics.Success "$name workflow must upload diagnostics after a failed test"
      Assert-True ($diagnostics.Groups[1].Value -eq "failure() && (steps.test.outcome == 'failure' || steps.coverage.outcome == 'failure')") "$name workflow must upload diagnostics for failed tests or coverage"
      Assert-True ($diagnostics.Groups[2].Value.Contains('test-diagnostics-${{ matrix.runtime }}')) "$name workflow must keep diagnostics per target"
      foreach ($path in @('TestResults/**', 'coverage/**/Sequence*.xml', 'coverage/**/*.trx', 'coverage/**/*.dmp')) {
        Assert-True ($diagnostics.Groups[3].Value.Contains($path)) "$name workflow must upload $path"
      }
    }
  }
  Invoke-RegressionTest 'Unix cross-builds install and use Zig from Windows' {
    $cross = "startsWith(matrix.runtime, 'linux-') || startsWith(matrix.runtime, 'osx-')"
    $zigVersion = ''
    foreach ($name in @('ci', 'pr')) {
      $workflow = Get-Content -LiteralPath (Join-Path $PSScriptRoot "../.github/workflows/$name.yaml") -Raw
      foreach ($lineEnding in @("`n", "`r`n")) {
        $normalized = $workflow -replace '\r?\n', $lineEnding
        $setup = [regex]::Matches($normalized, '(?m)^[ \t]+- name: Install Zig for Unix cross-builds\r?\n[ \t]+if: ([^\r\n]+)\r?\n[ \t]+uses: mlugg/setup-zig@([0-9a-f]{40})(?:[ \t]+#[^\r\n]*)?\r?\n[ \t]+with:\r?\n[ \t]+version: ([^\r\n]+)')
        Assert-True ($setup.Count -eq 1) "$name workflow must install Zig once for Unix cross-builds"
        Assert-True ($setup[0].Groups[1].Value.Trim() -eq $cross) "$name workflow must restrict Zig installation to Unix cross-builds"
        $version = $setup[0].Groups[3].Value.Trim()
        Assert-True ($version -match '^\d+\.\d+\.\d+$') "$name workflow must pin a stable Zig version"
        if ($zigVersion -eq '') { $zigVersion = $version }
        Assert-True ($version -eq $zigVersion) "$name workflow must use the same Zig version as the other workflow"
        $verify = [regex]::Matches($normalized, '(?m)^[ \t]+- name: Verify Zig\r?\n[ \t]+if: ([^\r\n]+)\r?\n[ \t]+run: zig version[ \t]*\r?$')
        Assert-True ($verify.Count -eq 1) "$name workflow must verify Zig once"
        Assert-True ($verify[0].Groups[1].Value.Trim() -eq $cross) "$name workflow must restrict Zig verification to Unix cross-builds"
        $publish = [regex]::Match($normalized, '(?m)^[ \t]+- name: Publish NativeAOT\r?\n[ \t]+run: ([^\r\n]+)')
        Assert-True $publish.Success "$name workflow must publish NativeAOT"
        Assert-True ($setup[0].Index -lt $verify[0].Index -and $verify[0].Index -lt $publish.Index) "$name workflow must install and verify Zig before publication"
        Assert-True ($publish.Groups[1].Value.Contains('-p:UseExternalZig=' + '${{ ' + $cross + ' }}')) "$name workflow must use the installed Zig only for Unix cross-builds"
      }
    }
  }
  Invoke-RegressionTest 'macOS cross SDK paths survive Windows compiler argument quoting' {
    $project = Join-Path $PSScriptRoot '../src/Kaze.Terminal/Kaze.Terminal.csproj'
    $targets = Join-Path $PSScriptRoot '../src/Kaze.Terminal/MacOSCross.targets'
    [xml]$crossProject = Get-Content -LiteralPath $project -Raw
    [xml]$crossTargets = Get-Content -LiteralPath $targets -Raw
    $sdk = $crossProject.Project.PropertyGroup | Where-Object { $_.SelectSingleNode('KazetermMacOSCrossSdk') } | ForEach-Object { $_.KazetermMacOSCrossSdk }
    Assert-True ($sdk.EndsWith('macos-cross-sdk')) 'The macOS cross SDK must not end in a directory separator'
    $sdkRoot = Join-Path $directory 'sdk with spaces'
    $null = New-Item -ItemType Directory -Force -Path $sdkRoot
    $arguments = Join-Path $directory 'arguments.ps1'
    Set-Content -LiteralPath $arguments -Value '$args | ForEach-Object { $_ }'
    $linker = $crossTargets.Project.Target | Where-Object { $_.Name -eq 'ConfigureKazetermMacOSCrossLinker' }
    $flags = $linker.ItemGroup.LinkerArg | Where-Object { $_.GetAttribute('Include') -like '-F *' } | ForEach-Object { $_.GetAttribute('Include') }
    Assert-True ($flags -match '^-F ".*";-L ".*";-L ".*";') 'Framework and library paths must be separate quoted arguments'
    if ($IsWindows) {
      $command = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$arguments`"", '-isysroot', "`"$sdkRoot`"")
      $command += @('-F', "`"$sdkRoot/System/Library/Frameworks`"")
      $command += @('-L', "`"$sdkRoot/usr/lib`"")
      $passed = & $env:ComSpec /c "powershell.exe $($command -join ' ')"
      if ($LASTEXITCODE -ne 0) { throw "PowerShell argument forwarding failed (exit $LASTEXITCODE)" }
      Assert-True ($passed.Count -eq 6 -and $passed[1] -ceq $sdkRoot -and $passed[3] -ceq "$sdkRoot/System/Library/Frameworks" -and $passed[5] -ceq "$sdkRoot/usr/lib") 'Windows compiler argument forwarding split or escaped a macOS SDK path'
    }
  }
  Invoke-RegressionTest 'Package includes the executable and native assets and sanitizes tags' {
    $publish = Join-Path $directory 'publish'
    $output = Join-Path $directory 'dists'
    $native = Join-Path $publish 'runtimes/win-x64/native'
    $null = New-Item -ItemType Directory -Force -Path $native
    Set-Content -LiteralPath (Join-Path $publish 'kazeterm.exe') -Value 'executable'
    Set-Content -LiteralPath (Join-Path $native 'conpty.dll') -Value 'native'
    Set-Content -LiteralPath (Join-Path $publish 'kazeterm.pdb') -Value 'debug'
    Set-Content -LiteralPath (Join-Path $native 'libSkiaSharp.PDB') -Value 'debug'
    Set-Content -LiteralPath (Join-Path $native 'keep.pdb.txt') -Value 'keep'
    & (Join-Path $PSScriptRoot 'package-terminal.ps1') -Runtime win-x64 -PublishDirectory $publish -OutputDirectory $output -Tag 'feature/topic'
    $zip = [IO.Compression.ZipFile]::OpenRead((Join-Path $output 'kazeterm-windows-x64-feature-topic.zip'))
    try {
      Assert-True ($null -ne $zip.GetEntry('kazeterm.exe')) 'Missing executable'
      Assert-True ($null -ne $zip.GetEntry('runtimes/win-x64/native/conpty.dll')) 'Missing native asset'
      Assert-License $zip 'LICENSE'
      Assert-True ($null -ne $zip.GetEntry('kazeterm.png')) 'Missing application icon'
      Assert-True ($null -ne $zip.GetEntry('LICENSE-CascadiaCodeNF')) 'Missing bundled font license'
      Assert-True ($null -ne $zip.GetEntry('runtimes/win-x64/native/keep.pdb.txt')) 'Non-symbol file was excluded'
      Assert-NoDebugSymbols $zip
    } finally { $zip.Dispose() }
    Assert-True (Test-Path -LiteralPath (Join-Path $publish 'kazeterm.pdb')) 'Packaging removed source debug symbols'
    Assert-True (Test-Path -LiteralPath (Join-Path $native 'libSkiaSharp.PDB')) 'Packaging removed nested source debug symbols'
    Assert-True (-not (Test-Path -LiteralPath (Join-Path $publish 'LICENSE'))) 'Packaging modified the published input'
    $failed = $false
    try { & (Join-Path $PSScriptRoot 'package-terminal.ps1') -Runtime linux-x64 -PublishDirectory $publish -OutputDirectory $output } catch { $failed = $true }
    Assert-True $failed 'A Windows executable must not be packaged as Linux'
    foreach ($runtime in @('linux-x64', 'linux-arm64')) {
      $arch = $runtime.Substring(6)
      $linuxPublish = Join-Path $directory "$runtime-publish"
      $linuxNative = Join-Path $linuxPublish "runtimes/$runtime/native"
      $null = New-Item -ItemType Directory -Force -Path $linuxNative
      Set-Content -LiteralPath (Join-Path $linuxPublish 'kazeterm') -Value 'executable'
      Set-Content -LiteralPath (Join-Path $linuxNative 'libSkiaSharp.so') -Value 'native'
      Set-Content -LiteralPath (Join-Path $linuxPublish 'kazeterm.dbg') -Value 'debug'
      Set-Content -LiteralPath (Join-Path $linuxPublish 'kazeterm.debug') -Value 'debug'
      Set-Content -LiteralPath (Join-Path $linuxPublish 'keep.dbg.txt') -Value 'keep'
      & (Join-Path $PSScriptRoot 'package-terminal.ps1') -Runtime $runtime -PublishDirectory $linuxPublish -OutputDirectory $output -Tag 'feature/topic'
      $linuxZip = [IO.Compression.ZipFile]::OpenRead((Join-Path $output "kazeterm-linux-$arch-feature-topic.zip"))
      try {
        $entry = $linuxZip.GetEntry('kazeterm')
        Assert-True ($null -ne $entry) 'Missing Linux executable'
        Assert-True ((($entry.ExternalAttributes -shr 16) -band 0x1ff) -eq 0x1ed) 'Linux ZIP executable permissions are incorrect'
        Assert-True ($null -ne $linuxZip.GetEntry('kazeterm.desktop')) 'Missing Linux desktop entry'
        Assert-True ($null -ne $linuxZip.GetEntry('kazeterm.png')) 'Missing Linux application icon'
        Assert-True ($null -ne $linuxZip.GetEntry('LICENSE-CascadiaCodeNF')) 'Missing Linux font license'
        Assert-True ($null -ne $linuxZip.GetEntry('keep.dbg.txt')) 'Non-symbol Linux file was excluded'
        Assert-True ($null -ne $linuxZip.GetEntry("runtimes/$runtime/native/libSkiaSharp.so")) 'Missing Linux native asset'
        Assert-NoDebugSymbols $linuxZip
      } finally { $linuxZip.Dispose() }
      $linuxTar = Join-Path $output "kazeterm-linux-$arch-feature-topic.tar.gz"
      $linuxEntries = & tar -tzf $linuxTar
      if ($LASTEXITCODE -ne 0) { throw "tar failed (exit $LASTEXITCODE)" }
      Assert-True (@($linuxEntries | Where-Object { $_ -match '\.(pdb|dbg|debug|dsym|dwarf|sym)(/|$)' }).Count -eq 0) 'Linux tar contains debug symbols'
      Assert-True ($linuxEntries -contains './keep.dbg.txt') 'Linux tar excluded a non-symbol file'
      $linuxModes = & tar -tvzf $linuxTar
      if ($LASTEXITCODE -ne 0) { throw "tar failed (exit $LASTEXITCODE)" }
      Assert-True (@($linuxModes | Where-Object { $_ -match '^-rwxr-xr-x .* \./kazeterm$' }).Count -eq 1) 'Linux tar executable permissions are incorrect'
      Assert-True (Test-Path -LiteralPath (Join-Path $linuxPublish 'kazeterm.dbg')) 'Packaging removed Linux source debug symbols'
    }
  }
  Invoke-RegressionTest 'macOS includes a Finder bundle and a flat updater ZIP' {
    foreach ($runtime in @('osx-x64', 'osx-arm64')) {
      $arch = $runtime.Substring(4)
      $publish = Join-Path $directory "$runtime-publish"
      $output = Join-Path $directory "$runtime-dists"
      $native = Join-Path $publish "runtimes/$runtime/native"
      $null = New-Item -ItemType Directory -Force -Path $native
      Set-Content -LiteralPath (Join-Path $publish 'kazeterm') -Value 'executable'
      Set-Content -LiteralPath (Join-Path $native 'libSkiaSharp.dylib') -Value 'native'
      $dwarf = Join-Path $publish 'kazeterm.dSYM/Contents/Resources/DWARF'
      $null = New-Item -ItemType Directory -Force -Path $dwarf
      Set-Content -LiteralPath (Join-Path $dwarf 'kazeterm') -Value 'debug'
      Set-Content -LiteralPath (Join-Path $publish 'kazeterm.pdb') -Value 'debug'
      Set-Content -LiteralPath (Join-Path $native 'libSkiaSharp.dylib.dSYM') -Value 'debug'
      & (Join-Path $PSScriptRoot 'package-terminal.ps1') -Runtime $runtime -PublishDirectory $publish -OutputDirectory $output -Tag wip
      $zip = [IO.Compression.ZipFile]::OpenRead((Join-Path $output "kazeterm-macos-$arch-wip.zip"))
      try {
        $entry = $zip.GetEntry('kazeterm')
        Assert-True ($null -ne $entry) 'Missing flat executable for the updater'
        Assert-True ((($entry.ExternalAttributes -shr 16) -band 0x1ff) -eq 0x1ed) 'Flat ZIP executable permissions are incorrect'
        Assert-License $zip 'LICENSE'
        Assert-True ($null -ne $zip.GetEntry('kazeterm.png')) 'Missing application icon'
        Assert-True ($null -ne $zip.GetEntry('LICENSE-CascadiaCodeNF')) 'Missing bundled font license'
        Assert-NoDebugSymbols $zip
      } finally { $zip.Dispose() }
      $flatTar = Join-Path $output "kazeterm-macos-$arch-wip.tar.gz"
      $flatEntries = & tar -tzf $flatTar
      if ($LASTEXITCODE -ne 0) { throw "tar failed (exit $LASTEXITCODE)" }
      Assert-True ($flatEntries -contains './LICENSE') 'Missing license in flat tar archive'
      Assert-True (@($flatEntries | Where-Object { $_ -match '\.(pdb|dbg|debug|dsym|dwarf|sym)(/|$)' }).Count -eq 0) 'macOS flat tar contains debug symbols'
      $flatModes = & tar -tvzf $flatTar
      if ($LASTEXITCODE -ne 0) { throw "tar failed (exit $LASTEXITCODE)" }
      Assert-True (@($flatModes | Where-Object { $_ -match '^-rwxr-xr-x .* \./kazeterm$' }).Count -eq 1) 'Flat tar executable permissions are incorrect'
      $tar = Join-Path $output "kazeterm-macos-$arch-wip-app.tar.gz"
      $entries = & tar -tzf $tar
      if ($LASTEXITCODE -ne 0) { throw "tar failed (exit $LASTEXITCODE)" }
      Assert-True ($entries -contains 'Kazeterm.app/Contents/Info.plist') 'Missing Finder bundle metadata'
      Assert-True ($entries -contains 'Kazeterm.app/Contents/MacOS/kazeterm') 'Missing Finder bundle executable'
      Assert-True ($entries -contains "Kazeterm.app/Contents/MacOS/runtimes/$runtime/native/libSkiaSharp.dylib") 'Missing Finder bundle native asset'
      Assert-True ($entries -contains 'Kazeterm.app/Contents/MacOS/LICENSE') 'Missing Finder bundle license'
      Assert-True ($entries -contains 'Kazeterm.app/Contents/MacOS/LICENSE-CascadiaCodeNF') 'Missing Finder bundle font license'
      Assert-True ($entries -contains 'Kazeterm.app/Contents/MacOS/kazeterm.png') 'Missing Finder bundle application icon'
      Assert-True ($entries -contains 'Kazeterm.app/Contents/Resources/kazeterm.icns') 'Missing Finder bundle icon'
      Assert-True (@($entries | Where-Object { $_ -match '\.(pdb|dbg|debug|dsym|dwarf|sym)(/|$)' }).Count -eq 0) 'Finder bundle contains debug symbols'
      $bundleModes = & tar -tvzf $tar
      if ($LASTEXITCODE -ne 0) { throw "tar failed (exit $LASTEXITCODE)" }
      Assert-True (@($bundleModes | Where-Object { $_ -match '^-rwxr-xr-x .* Kazeterm\.app/Contents/MacOS/kazeterm$' }).Count -eq 1) 'Finder bundle executable permissions are incorrect'
      $plist = & tar -xOzf $tar 'Kazeterm.app/Contents/Info.plist'
      if ($LASTEXITCODE -ne 0) { throw "tar failed (exit $LASTEXITCODE)" }
      Assert-True (($plist -join "`n").Contains('<key>CFBundleIconFile</key><string>kazeterm</string>')) 'Finder bundle does not select its icon'
      Assert-True (Test-Path -LiteralPath (Join-Path $dwarf 'kazeterm')) 'Packaging removed the source dSYM bundle'
    }
  }
} finally {
  Remove-Item -LiteralPath $directory -Recurse -Force
}

if ($script:Failures -gt 0) {
  [Console]::Error.WriteLine("$script:Failures workspace checker test(s) failed.")
  exit 1
}
Write-Host 'All 9 workspace and packaging regression tests passed.'
