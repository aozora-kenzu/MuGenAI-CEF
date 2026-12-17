<#
.SYNOPSIS
    Packages the pinned Chromium Embedded Framework (CEF) win-x64 runtime from
    the NuGet package cache (cef.runtime.win-x64) into a standalone archive
    (MuGenAI-CEF-runtime-<version>-win-x64.zip + .sha256) for GitHub Releases
    tag cef-runtime-<version> and on-demand installation into data\cef\.
#>
param(
    [string]$CefRuntimeVersion = '',
    [string]$Runtime = 'win-x64',
    [switch]$InstallToDistData
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$rootDir = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$appProj = Join-Path $rootDir 'src\MuGenAI.App\MuGenAI.App.csproj'
$distRoot = Join-Path $rootDir 'dist'

if ([string]::IsNullOrWhiteSpace($CefRuntimeVersion)) {
    [xml]$csprojXml = Get-Content -Path $appProj -Encoding UTF8
    $CefRuntimeVersion = ($csprojXml.Project.PropertyGroup | ForEach-Object { $_.CefRuntimeVersion } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -First 1)
    if ([string]::IsNullOrWhiteSpace($CefRuntimeVersion)) {
        $CefRuntimeVersion = '158.0.7'
    }
}
$CefRuntimeVersion = $CefRuntimeVersion.Trim().TrimStart('v', 'V')

# Resolve NuGet global packages folder
$nugetRoot = $env:NUGET_PACKAGES
if ([string]::IsNullOrWhiteSpace($nugetRoot)) {
    $localsLine = (& dotnet nuget locals global-packages --list) | Select-Object -First 1
    if ($localsLine -match 'global-packages:\s*(.+)$') {
        $nugetRoot = $Matches[1].Trim()
    }
}
if ([string]::IsNullOrWhiteSpace($nugetRoot)) {
    $nugetRoot = Join-Path $env:USERPROFILE '.nuget\packages'
}

$cefSourceDir = Join-Path $nugetRoot "cef.runtime.$Runtime\$CefRuntimeVersion\CEF\$Runtime"
if (-not (Test-Path -LiteralPath $cefSourceDir)) {
    throw "CEF runtime source directory not found: $cefSourceDir. Run 'dotnet restore MuGenAI-CEF.slnx' first."
}

$requiredFiles = @(
    'libcef.dll',
    'chrome_elf.dll',
    'icudtl.dat',
    'resources.pak',
    'chrome_100_percent.pak',
    'chrome_200_percent.pak',
    'v8_context_snapshot.bin',
    'locales\en-US.pak'
)

foreach ($rel in $requiredFiles) {
    $full = Join-Path $cefSourceDir $rel
    if (-not (Test-Path -LiteralPath $full)) {
        throw "NuGet CEF runtime package is missing required file: $rel"
    }
}

New-Item -ItemType Directory -Force -Path $distRoot | Out-Null

$zipName = "MuGenAI-CEF-runtime-$CefRuntimeVersion-$Runtime.zip"
$zipPath = Join-Path $distRoot $zipName
$zipShaPath = "$zipPath.sha256"
$stagingDir = Join-Path $distRoot "_cef-runtime-staging-$CefRuntimeVersion"

Write-Host '============================================================'
Write-Host " MuGenAI-CEF Runtime Packager (v$CefRuntimeVersion / $Runtime)"
Write-Host '============================================================'

if (Test-Path -LiteralPath $stagingDir) {
    Remove-Item -LiteralPath $stagingDir -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $stagingDir | Out-Null

try {
    Copy-Item -Path (Join-Path $cefSourceDir '*') -Destination $stagingDir -Recurse -Force
    [System.IO.File]::WriteAllText(
        (Join-Path $stagingDir '.cef-version'),
        "$CefRuntimeVersion`r`n",
        [System.Text.Encoding]::ASCII)

    if (Test-Path -LiteralPath $zipPath) {
        Remove-Item -LiteralPath $zipPath -Force
    }

    $items = Get-ChildItem -LiteralPath $stagingDir -Force | Select-Object -ExpandProperty FullName
    Compress-Archive -Path $items -DestinationPath $zipPath -CompressionLevel Optimal -Force

    $zipHash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    [System.IO.File]::WriteAllText($zipShaPath, "$zipHash  $zipName`r`n", [System.Text.Encoding]::ASCII)

    if ($InstallToDistData) {
        $distCefDir = Join-Path $distRoot "$Runtime\data\cef"
        if (Test-Path -LiteralPath $distCefDir) {
            Remove-Item -LiteralPath $distCefDir -Recurse -Force
        }
        New-Item -ItemType Directory -Force -Path $distCefDir | Out-Null
        Copy-Item -Path (Join-Path $stagingDir '*') -Destination $distCefDir -Recurse -Force
        Write-Host "  Installed to : $distCefDir"
    }

    $zipSizeMb = [Math]::Round(((Get-Item $zipPath).Length / 1MB), 2)
    Write-Host "  Source       : $cefSourceDir"
    Write-Host "  Runtime ZIP  : $zipPath ($zipSizeMb MB)"
    Write-Host "  ZIP SHA-256  : $zipHash"
    Write-Host "  Release Tag  : cef-runtime-$CefRuntimeVersion"
    Write-Host '============================================================'
}
finally {
    if (Test-Path -LiteralPath $stagingDir) {
        Remove-Item -LiteralPath $stagingDir -Recurse -Force
    }
}
