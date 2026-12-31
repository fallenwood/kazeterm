#requires -Version 7.0
<# Verifies the VT NuGet artifact without publishing it. #>
[CmdletBinding()]
param([string]$PackageDirectory = (Join-Path (Split-Path -Parent $PSScriptRoot) 'dists'))

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Assert-Package {
  param([bool]$Condition, [string]$Message)
  if (-not $Condition) { throw $Message }
}

function Get-PackageEntry {
  param([string]$Path)
  $entry = $archive.GetEntry($Path)
  Assert-Package ($null -ne $entry -and $entry.Length -gt 0) "Missing or empty package entry: $Path"
  $entry
}

function Get-PackageText {
  param([string]$Path)
  $entry = Get-PackageEntry $Path
  $reader = [IO.StreamReader]::new($entry.Open())
  try { $reader.ReadToEnd() } finally { $reader.Dispose() }
}

$packages = @(Get-ChildItem -LiteralPath $PackageDirectory -Filter 'Kaze.Terminal.VT.*.nupkg' -File)
Assert-Package ($packages.Count -eq 1) "Expected exactly one VT .nupkg in $PackageDirectory; found $($packages.Count)"
$archive = [IO.Compression.ZipFile]::OpenRead($packages[0].FullName)
try {
  [xml]$spec = Get-PackageText 'Kaze.Terminal.VT.nuspec'
  $metadata = $spec.SelectSingleNode('//*[local-name()="metadata"]')
  Assert-Package ($null -ne $metadata) 'Missing NuGet metadata'
  $id = $metadata.SelectSingleNode('*[local-name()="id"]').InnerText
  $version = $metadata.SelectSingleNode('*[local-name()="version"]').InnerText
  Assert-Package ($id -ceq 'Kaze.Terminal.VT') "Unexpected package ID: $id"
  Assert-Package ($version -match '^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$') "Unexpected NuGet version: $version"
  Assert-Package ($packages[0].Name -ceq "$id.$version.nupkg") "Package filename does not match its ID and version: $($packages[0].Name)"
  Assert-Package ($metadata.SelectSingleNode('*[local-name()="authors"]').InnerText -eq 'Kazeterm contributors') 'Missing package authors'
  Assert-Package ($metadata.SelectSingleNode('*[local-name()="projectUrl"]').InnerText -eq 'https://github.com/fallenwood/kazeterm') 'Missing project URL'
  $repository = $metadata.SelectSingleNode('*[local-name()="repository"]')
  Assert-Package ($repository.type -eq 'git' -and $repository.url -eq 'https://github.com/fallenwood/kazeterm.git') 'Missing Git repository metadata'
  $license = $metadata.SelectSingleNode('*[local-name()="license"]')
  Assert-Package ($license.type -eq 'expression' -and $license.InnerText -eq 'BSD-3-Clause') 'Missing BSD-3-Clause package license'
  $readme = $metadata.SelectSingleNode('*[local-name()="readme"]').InnerText
  $icon = $metadata.SelectSingleNode('*[local-name()="icon"]').InnerText
  Assert-Package ($readme -eq 'README.md' -and $icon -eq 'kazeterm.png') 'Missing NuGet README or icon metadata'
  $null = Get-PackageEntry $icon
  foreach ($framework in @('net8.0', 'net10.0', 'net11.0')) {
    $null = Get-PackageEntry "lib/$framework/Kaze.Terminal.VT.dll"
  }
  Assert-Package ((Get-PackageText $readme).Contains('dotnet add package Kaze.Terminal.VT')) 'The README does not explain NuGet installation'
  Assert-Package ((Get-PackageText 'LICENSE').Contains('BSD 3-Clause License')) 'Missing project license'
  $conptyLicense = Get-PackageText 'ConPTY-LICENSE.txt'
  Assert-Package ($conptyLicense.Contains('MIT License') -and $conptyLicense.Contains('Microsoft Corporation')) 'Missing bundled ConPTY license'
  foreach ($runtime in @('win-x64', 'win-arm64', 'win-x86')) {
    foreach ($asset in @('conpty.dll', 'OpenConsole.exe')) {
      $null = Get-PackageEntry "runtimes/$runtime/native/$asset"
    }
  }
  $groups = @($metadata.SelectNodes('*[local-name()="dependencies"]/*[local-name()="group"]'))
  $frameworks = @($groups | ForEach-Object { $_.targetFramework } | Sort-Object)
  Assert-Package (($frameworks -join ',') -eq 'net10.0,net11.0,net8.0') "Unexpected NuGet target frameworks: $($frameworks -join ', ')"
  foreach ($group in $groups) {
    $dependencies = @($group.SelectNodes('*[local-name()="dependency"]') | ForEach-Object { $_.id })
    Assert-Package ($dependencies.Count -eq 2 -and $dependencies -contains 'Tomlyn' -and $dependencies -contains 'ZLinq') "Unexpected NuGet dependencies for $($group.targetFramework): $($dependencies -join ', ')"
  }
} finally {
  $archive.Dispose()
}

Write-Host "VT NuGet package verified: $($packages[0].Name)"
