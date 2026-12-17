<#
.SYNOPSIS
    Runs unit tests and publishes MuGenAI-CEF as a single-file portable win-x64
    executable without bundled CEF runtime files (CEF is downloaded on-demand
    into data\cef\ on first launch), along with a portable ZIP and SHA-256 checksums.
#>
param(
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64',
    [string]$VersionTag = '',
    [switch]$SkipTests,
    [switch]$NoRestore
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$rootDir = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$slnPath = Join-Path $rootDir 'MuGenAI-CEF.slnx'
$appProj = Join-Path $rootDir 'src\MuGenAI.App\MuGenAI.App.csproj'
$distRoot = Join-Path $rootDir 'dist'
$distDir = Join-Path $distRoot $Runtime
$exeName = 'MuGenAI-CEF.exe'
$exePath = Join-Path $distDir $exeName
$exeShaPath = Join-Path $distDir "$exeName.sha256"

if ([string]::IsNullOrWhiteSpace($VersionTag)) {
    [xml]$csprojXml = Get-Content -Path $appProj -Encoding UTF8
    $projVer = ($csprojXml.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -First 1)
    if ([string]::IsNullOrWhiteSpace($projVer)) {
        $projVer = '1.0.0'
    }
    $VersionTag = "v$($projVer.TrimStart('v', 'V'))"
}

$zipName = "MuGenAI-CEF-$VersionTag-$Runtime-portable.zip"
$zipPath = Join-Path $distRoot $zipName
$zipShaPath = "$zipPath.sha256"

Write-Host '============================================================'
Write-Host ' MuGenAI-CEF Portable Build & Publish (Single-File win-x64)'
Write-Host '============================================================'

if (-not $SkipTests) {
    Write-Host '[1/4] Running unit tests...'
    $testArgs = @('test', $slnPath, '-c', $Configuration, '--nologo')
    if ($NoRestore) {
        $testArgs += '--no-restore'
    }
    & dotnet @testArgs
    if ($LASTEXITCODE -ne 0) {
        throw "Unit tests failed with exit code $LASTEXITCODE."
    }
}

Write-Host "[2/4] Publishing single-file portable executable to dist\$Runtime..."
New-Item -ItemType Directory -Force -Path $distDir | Out-Null

# Preserve portable ./data directory (including data/cef and profiles) while cleaning stale release artifacts
Get-ChildItem -LiteralPath $distDir -Force | Where-Object { $_.Name -ine 'data' } | Remove-Item -Recurse -Force

$publishArgs = @(
    'publish', $appProj,
    '-c', $Configuration,
    '-r', $Runtime,
    '--self-contained', 'true',
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:EnableCompressionInSingleFile=true',
    '-p:IncludeCefRuntimeOnPublish=false',
    '-p:DebugType=none',
    '-p:DebugSymbols=false',
    '-o', $distDir,
    '--nologo'
)
if ($NoRestore) {
    $publishArgs += '--no-restore'
}

& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

# Remove debug symbols and XML documentation if any
Get-ChildItem -Path (Join-Path $distDir '*') -Include '*.pdb', '*.xml' -File | Remove-Item -Force

Write-Host '[3/4] Verifying single-file output (no bundled CEF) and computing SHA-256...'
if (-not (Test-Path -LiteralPath $exePath)) {
    throw "Published executable not found: $exePath"
}

if (Test-Path -LiteralPath (Join-Path $distDir 'libcef.dll')) {
    throw "Unexpected libcef.dll found in $distDir. Single-file app release must not bundle CEF runtime files."
}

$exeHash = (Get-FileHash -Path $exePath -Algorithm SHA256).Hash.ToLowerInvariant()
[System.IO.File]::WriteAllText($exeShaPath, "$exeHash  $exeName`r`n", [System.Text.Encoding]::ASCII)

Write-Host "[4/4] Packaging portable ZIP archive ($zipName)..."
if (Test-Path -LiteralPath $zipPath) {
    Remove-Item -LiteralPath $zipPath -Force
}

Compress-Archive -Path $exePath -DestinationPath $zipPath -CompressionLevel Optimal -Force

$zipHash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
[System.IO.File]::WriteAllText($zipShaPath, "$zipHash  $zipName`r`n", [System.Text.Encoding]::ASCII)

$exeSizeMb = [Math]::Round(((Get-Item $exePath).Length / 1MB), 2)
$zipSizeMb = [Math]::Round(((Get-Item $zipPath).Length / 1MB), 2)
Write-Host ''
Write-Host 'Build & Publish Summary:'
Write-Host "  Executable   : $exePath ($exeSizeMb MB)"
Write-Host "  EXE SHA-256  : $exeHash"
Write-Host "  Portable ZIP : $zipPath ($zipSizeMb MB)"
Write-Host "  ZIP SHA-256  : $zipHash"
Write-Host '  CEF Runtime  : On-demand (installed to data\cef\ on first run)'
Write-Host '============================================================'
