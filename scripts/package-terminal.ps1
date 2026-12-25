#requires -Version 7.0
<# Packages an already published standalone terminal, including its native runtime assets. #>
[CmdletBinding()]
param(
  [Parameter(Mandatory)][ValidateSet('win-x64', 'win-arm64', 'linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64')][string]$Runtime,
  [string]$PublishDirectory = (Join-Path (Split-Path -Parent $PSScriptRoot) "artifacts/terminal-$Runtime"),
  [string]$OutputDirectory = (Join-Path (Split-Path -Parent $PSScriptRoot) 'dists'),
  [string]$Tag = 'wip'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Write-UnixTar {
  param([string]$Root, [string]$RootName, [string]$Output, [string]$Executable)
  $file = [IO.File]::Create($Output)
  try {
    $gzip = [IO.Compression.GZipStream]::new($file, [IO.Compression.CompressionLevel]::Optimal)
    try {
      $tar = [System.Formats.Tar.TarWriter]::new($gzip, [System.Formats.Tar.TarEntryFormat]::Pax, $true)
      try {
        $directory = [System.Formats.Tar.PaxTarEntry]::new([System.Formats.Tar.TarEntryType]::Directory, "$RootName/")
        $directory.Mode = [IO.UnixFileMode]::UserRead -bor [IO.UnixFileMode]::UserWrite -bor [IO.UnixFileMode]::UserExecute -bor [IO.UnixFileMode]::GroupRead -bor [IO.UnixFileMode]::GroupExecute -bor [IO.UnixFileMode]::OtherRead -bor [IO.UnixFileMode]::OtherExecute
        $tar.WriteEntry($directory)
        foreach ($item in @(Get-ChildItem -LiteralPath $Root -Recurse -Force | Sort-Object FullName)) {
          $name = "$RootName/$([IO.Path]::GetRelativePath($Root, $item.FullName).Replace('\', '/'))"
          $entryType = if ($item.PSIsContainer) { [System.Formats.Tar.TarEntryType]::Directory } else { [System.Formats.Tar.TarEntryType]::RegularFile }
          $entry = [System.Formats.Tar.PaxTarEntry]::new($entryType, $name)
          $entry.Mode = [IO.UnixFileMode]::UserRead -bor [IO.UnixFileMode]::GroupRead -bor [IO.UnixFileMode]::OtherRead
          if ($item.PSIsContainer) {
            $entry.Mode = $directory.Mode
          } elseif ($item.FullName -eq $Executable) {
            $entry.Mode = $directory.Mode
          } else {
            $entry.Mode = $entry.Mode -bor [IO.UnixFileMode]::UserWrite
          }
          if ($item.PSIsContainer) {
            $tar.WriteEntry($entry)
          } else {
            $entry.DataStream = [IO.File]::OpenRead($item.FullName)
            try { $tar.WriteEntry($entry) } finally { $entry.DataStream.Dispose() }
          }
        }
      } finally { $tar.Dispose() }
    } finally { $gzip.Dispose() }
  } finally { $file.Dispose() }
}

$windows = $Runtime.StartsWith('win-', [StringComparison]::Ordinal)
$macos = $Runtime.StartsWith('osx-', [StringComparison]::Ordinal)
$executable = if ($windows) { 'kazeterm.exe' } else { 'kazeterm' }
$publish = (Resolve-Path -LiteralPath $PublishDirectory).Path
if (-not (Test-Path -LiteralPath (Join-Path $publish $executable) -PathType Leaf)) { throw "Published executable not found: $executable" }
$root = Split-Path -Parent $PSScriptRoot
$license = Join-Path $root 'LICENSE'
$fontLicense = Join-Path $root 'assets/fonts/LICENSE'
$icon = Join-Path $root 'assets/icons/kazeterm.png'
$macIcon = Join-Path $root 'assets/icons/kazeterm.icns'
$stage = Join-Path ([IO.Path]::GetTempPath()) "kazeterm-package-$([guid]::NewGuid())"
$null = New-Item -ItemType Directory -Force -Path $stage
$null = New-Item -ItemType Directory -Force -Path $OutputDirectory
$output = (Resolve-Path -LiteralPath $OutputDirectory).Path
$variant = $Runtime.Replace('win-', 'windows-').Replace('osx-', 'macos-')
$safeTag = [regex]::Replace($Tag, '[^A-Za-z0-9._-]', '-')
if ([string]::IsNullOrWhiteSpace($safeTag)) { $safeTag = 'wip' }
$base = "kazeterm-$variant-$safeTag"
$zip = Join-Path $output "$base.zip"
try {
  Get-ChildItem -LiteralPath $publish -Force | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $stage -Recurse -Force }
  $symbols = @(Get-ChildItem -LiteralPath $stage -Recurse -Force | Where-Object { $_.Name -match '\.(pdb|dbg|debug|dsym|dwarf|sym)$' } | Sort-Object { $_.FullName.Length })
  foreach ($symbol in $symbols) {
    if (Test-Path -LiteralPath $symbol.FullName) { Remove-Item -LiteralPath $symbol.FullName -Recurse -Force }
  }
  Copy-Item -LiteralPath $license -Destination (Join-Path $stage 'LICENSE') -Force
  Copy-Item -LiteralPath $fontLicense -Destination (Join-Path $stage 'LICENSE-CascadiaCodeNF') -Force
  Copy-Item -LiteralPath $icon -Destination (Join-Path $stage 'kazeterm.png') -Force
  if ($Runtime.StartsWith('linux-', [StringComparison]::Ordinal)) {
    Copy-Item -LiteralPath (Join-Path $root 'assets/linux/kazeterm.desktop') -Destination (Join-Path $stage 'kazeterm.desktop') -Force
  }
  if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip }
  [IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
  if (-not $windows) {
    $archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Update)
    try {
      $entry = $archive.GetEntry($executable)
      $entry.ExternalAttributes = (0x81ed -shl 16) -bor 0x20
    } finally { $archive.Dispose() }
  }
  Write-Host $zip

  if (-not $windows) {
    $tar = Join-Path $output "$base.tar.gz"
    Write-UnixTar -Root $stage -RootName '.' -Output $tar -Executable (Join-Path $stage $executable)
    Write-Host $tar
  }

  if ($macos) {
    $bundleRoot = Join-Path ([IO.Path]::GetTempPath()) "kazeterm-bundle-$([guid]::NewGuid())"
    $bundle = Join-Path $bundleRoot 'Kazeterm.app'
    $contents = Join-Path $bundle 'Contents'
    $mac = Join-Path $contents 'MacOS'
    $resources = Join-Path $contents 'Resources'
    $null = New-Item -ItemType Directory -Force -Path $mac, $resources
    try {
      Get-ChildItem -LiteralPath $stage -Force | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $mac -Recurse -Force }
      if (-not $IsWindows) {
        & chmod +x (Join-Path $mac $executable)
        if ($LASTEXITCODE -ne 0) { throw "chmod failed (exit $LASTEXITCODE)" }
      }
      [xml]$project = Get-Content -LiteralPath (Join-Path $root 'src/Kaze.Terminal/Kaze.Terminal.csproj') -Raw
      $version = $project.SelectSingleNode('//PropertyGroup/Version').InnerText
      $icns = Join-Path $resources 'kazeterm.icns'
      $iconKey = ''
      if ((Test-Path -LiteralPath $icon) -and (Get-Command sips -ErrorAction SilentlyContinue) -and (Get-Command iconutil -ErrorAction SilentlyContinue)) {
        $iconset = Join-Path $bundleRoot 'kazeterm.iconset'
        $null = New-Item -ItemType Directory -Force -Path $iconset
        foreach ($size in @(16, 32, 128, 256, 512)) {
          foreach ($scale in @(1, 2)) {
            $suffix = if ($scale -eq 1) { '' } else { '@2x' }
            $pixels = $size * $scale
            & sips -z $pixels $pixels $icon --out (Join-Path $iconset "icon_${size}x${size}${suffix}.png") | Out-Null
            if ($LASTEXITCODE -ne 0) { throw "sips failed (exit $LASTEXITCODE)" }
          }
        }
        & iconutil -c icns $iconset -o $icns
        if ($LASTEXITCODE -ne 0) { throw "iconutil failed (exit $LASTEXITCODE)" }
        $iconKey = '<key>CFBundleIconFile</key><string>kazeterm</string>'
      } elseif (Test-Path -LiteralPath $macIcon -PathType Leaf) {
        Copy-Item -LiteralPath $macIcon -Destination $icns -Force
        $iconKey = '<key>CFBundleIconFile</key><string>kazeterm</string>'
      }
      $plist = @"
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleName</key><string>Kazeterm</string>
<key>CFBundleDisplayName</key><string>Kazeterm</string>
<key>CFBundleIdentifier</key><string>net.fallenwood.kazeterm</string>
<key>CFBundleExecutable</key><string>kazeterm</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleShortVersionString</key><string>$version</string>
<key>CFBundleVersion</key><string>$version</string>
<key>NSHighResolutionCapable</key><true/>
$iconKey
</dict></plist>
"@
      Set-Content -LiteralPath (Join-Path $contents 'Info.plist') -Value $plist -Encoding utf8
      $appTar = Join-Path $output "$base-app.tar.gz"
      Write-UnixTar -Root $bundle -RootName 'Kazeterm.app' -Output $appTar -Executable (Join-Path $mac $executable)
      Write-Host $appTar
    } finally {
      Remove-Item -LiteralPath $bundleRoot -Recurse -Force
    }
  }
} finally {
  Remove-Item -LiteralPath $stage -Recurse -Force
}
