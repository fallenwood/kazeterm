#requires -Version 7.0
<# Checks the .NET standalone terminal dependency graph without restoring packages. #>
[CmdletBinding()]
param([string]$Root = (Split-Path -Parent $PSScriptRoot))

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:ProjectPaths = [ordered]@{
  'Kaze.Terminal.VT' = 'src/Kaze.Terminal.VT/Kaze.Terminal.VT.csproj'
  'Kaze.UI.Framework' = 'src/Kaze.UI.Framework/Kaze.UI.Framework.csproj'
  'Kaze.Workbench.UI' = 'src/Kaze.Workbench.UI/Kaze.Workbench.UI.csproj'
  'Kaze.Terminal.UI' = 'src/Kaze.Terminal.UI/Kaze.Terminal.UI.csproj'
  'Kaze.Graphics' = 'src/Kaze.Graphics/Kaze.Graphics.csproj'
  'Kaze.Platform' = 'src/Kaze.Platform/Kaze.Platform.csproj'
  'Kaze.Terminal' = 'src/Kaze.Terminal/Kaze.Terminal.csproj'
  'Kaze.Terminal.Tests' = 'tests/Kaze.Terminal.Tests/Kaze.Terminal.Tests.csproj'
  'Kaze.UI.Framework.Tests' = 'tests/Kaze.UI.Framework.Tests/Kaze.UI.Framework.Tests.csproj'
  'Kaze.Terminal.Benchmarks' = 'benchmarks/Kaze.Terminal.Benchmarks/Kaze.Terminal.Benchmarks.csproj'
}
$script:AllowedDependencies = [ordered]@{
  'Kaze.Terminal.VT' = @()
  'Kaze.UI.Framework' = @()
  'Kaze.Workbench.UI' = @('Kaze.UI.Framework')
  'Kaze.Terminal.UI' = @('Kaze.Terminal.VT', 'Kaze.UI.Framework', 'Kaze.Workbench.UI')
  'Kaze.Graphics' = @()
  'Kaze.Platform' = @()
  'Kaze.Terminal' = @('Kaze.Graphics', 'Kaze.Platform', 'Kaze.Terminal.UI', 'Kaze.UI.Framework', 'Kaze.Workbench.UI')
  'Kaze.Terminal.Tests' = @('Kaze.Terminal.VT', 'Kaze.Terminal.UI', 'Kaze.Terminal', 'Kaze.UI.Framework')
  'Kaze.UI.Framework.Tests' = @('Kaze.UI.Framework')
  'Kaze.Terminal.Benchmarks' = @('Kaze.Terminal.VT')
}

function Get-WorkspaceViolations {
  param([Parameter(Mandatory)][string]$Root)

  $violations = [System.Collections.Generic.List[string]]::new()
  $solution = Join-Path $Root 'Kazeterm.slnx'
  $central = Join-Path $Root 'Directory.Packages.props'
  $global = Join-Path $Root 'global.json'
  if (-not (Test-Path -LiteralPath $solution)) { $violations.Add('Missing Kazeterm.slnx'); return $violations.ToArray() }
  if (-not (Test-Path -LiteralPath $central)) { $violations.Add('Missing Directory.Packages.props'); return $violations.ToArray() }
  if (-not (Test-Path -LiteralPath $global)) { $violations.Add('Missing global.json'); return $violations.ToArray() }
  [xml]$solutionXml = Get-Content -LiteralPath $solution -Raw
  [xml]$centralXml = Get-Content -LiteralPath $central -Raw
  $sdk = Get-Content -LiteralPath $global -Raw | ConvertFrom-Json
  if ($sdk.sdk.version -notlike '11.*') { $violations.Add('global.json must pin .NET 11') }
  if (@($centralXml.SelectNodes('//PropertyGroup/ManagePackageVersionsCentrally') | ForEach-Object { $_.InnerText }) -notcontains 'true') { $violations.Add('Directory.Packages.props must enable central package versions') }
  $versions = @($centralXml.Project.ItemGroup.PackageVersion | ForEach-Object { $_.Include })
  $members = @($solutionXml.SelectNodes('//Project') | ForEach-Object { $_.Path.Replace('\', '/') })
  foreach ($entry in $script:ProjectPaths.GetEnumerator()) {
    $name = $entry.Key
    $path = $entry.Value
    if ($members -cnotcontains $path) { $violations.Add("${name}: missing from Kazeterm.slnx") }
    $manifest = Join-Path $Root $path
    if (-not (Test-Path -LiteralPath $manifest)) { $violations.Add("${name}: missing project $path"); continue }
    [xml]$project = Get-Content -LiteralPath $manifest -Raw
    if ($project.Project.GetAttribute('Sdk') -ne 'Microsoft.NET.Sdk') { $violations.Add("${name}: expected Microsoft.NET.Sdk") }
    $frameworks = @($project.SelectNodes('//PropertyGroup/TargetFramework') | ForEach-Object { $_.InnerText })
    if ($name -eq 'Kaze.Terminal.VT') {
      $frameworks += @($project.SelectNodes('//PropertyGroup/TargetFrameworks') | ForEach-Object { $_.InnerText -split ';' } | ForEach-Object { $_.Trim() })
    }
    if ($frameworks -notcontains 'net11.0') { $violations.Add("${name}: expected TargetFramework net11.0") }
    foreach ($reference in $project.SelectNodes('//ProjectReference')) {
      $include = $reference.Include.Replace('\', '/')
      $referencePath = [IO.Path]::GetFullPath((Join-Path (Split-Path -Parent $manifest) $include))
      $referenceName = [IO.Path]::GetFileNameWithoutExtension($referencePath)
      if (-not (Test-Path -LiteralPath $referencePath)) { $violations.Add("${name}: missing project reference $include") }
      if ($script:AllowedDependencies[$name] -cnotcontains $referenceName) { $violations.Add("${name}: forbidden project dependency $referenceName") }
    }
    foreach ($package in $project.SelectNodes('//PackageReference')) {
      $packageName = $package.Include
      if ($package.HasAttribute('Version')) { $violations.Add("${name}: declare $packageName version in Directory.Packages.props") }
      if ($versions -cnotcontains $packageName) { $violations.Add("${name}: $packageName is missing from Directory.Packages.props") }
      if ($name -eq 'Kaze.Terminal.VT' -and ($packageName -match '^SkiaSharp' -or $packageName -match '^Silk\.NET\.' -or $packageName -match '^Kaze\.')) { $violations.Add("${name}: terminal kernel must remain independent of GUI packages ($packageName)") }
    }
  }
  foreach ($member in $members) {
    if ($script:ProjectPaths.Values -cnotcontains $member) { $violations.Add("${member}: undeclared solution member") }
  }
  foreach ($folder in @('src', 'tests', 'benchmarks')) {
    $directory = Join-Path $Root $folder
    if (Test-Path -LiteralPath $directory) {
      Get-ChildItem -LiteralPath $directory -Filter '*.csproj' -Recurse -File | ForEach-Object {
        $relative = [IO.Path]::GetRelativePath($Root, $_.FullName).Replace('\', '/')
        if ($relative -match '(^|/)(bin|obj)/') { return }
        if ($script:ProjectPaths.Values -cnotcontains $relative) { $violations.Add("${relative}: undeclared project") }
      }
    }
  }
  $violations.ToArray()
}

if ($MyInvocation.InvocationName -ne '.') {
  try {
    $violations = @(Get-WorkspaceViolations -Root $Root)
    if ($violations.Count -gt 0) { throw ("Workspace boundary violations:`n- " + ($violations -join "`n- ")) }
    Write-Host 'Workspace dependency boundaries are valid.'
  } catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
  }
}
