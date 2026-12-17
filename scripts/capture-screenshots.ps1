<#
.SYNOPSIS
    Captures DPI-aware runtime screenshots of MuGenAI-CEF v2.0.0 (Launcher + CEF workspaces)
    into docs\screenshots\ for README documentation using PrintWindow (PW_RENDERFULLCONTENT)
    so other desktop windows are never captured.
#>
param(
    [int]$WaitSeconds = 8
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class MuGenAICefScreenCapture
{
    public const uint PW_RENDERFULLCONTENT = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool SetProcessDpiAwarenessContext(IntPtr value);

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);

    public static IntPtr FindVisibleWindow(int processId, string titleContains)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((hWnd, lParam) =>
        {
            if (!IsWindowVisible(hWnd))
                return true;

            uint pid;
            GetWindowThreadProcessId(hWnd, out pid);
            if (pid != (uint)processId)
                return true;

            var sb = new StringBuilder(512);
            GetWindowText(hWnd, sb, sb.Capacity);
            var title = sb.ToString();
            if (string.IsNullOrWhiteSpace(title))
                return true;

            if (string.IsNullOrEmpty(titleContains) ||
                title.IndexOf(titleContains, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                found = hWnd;
                return false;
            }

            return true;
        }, IntPtr.Zero);

        return found;
    }
}
"@

# DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4
[void][MuGenAICefScreenCapture]::SetProcessDpiAwarenessContext([IntPtr](-4))

$rootDir = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$distDir = Join-Path $rootDir 'dist\win-x64'
$exePath = Join-Path $distDir 'MuGenAI-CEF.exe'
$dataDir = Join-Path $distDir 'data'
$settingsPath = Join-Path $dataDir 'settings.json'
$windowStatePath = Join-Path $dataDir 'window-state.json'
$outDir = Join-Path $rootDir 'docs\screenshots'

if (-not (Test-Path $exePath)) {
    throw "Executable not found: $exePath. Run build.bat first."
}

New-Item -ItemType Directory -Force -Path $dataDir | Out-Null
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

function Stop-MuGenAICef {
    Get-Process -Name 'MuGenAI-CEF' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 600
}

function Save-Shot {
    param(
        [string]$FileName,
        [string[]]$Arguments,
        [string]$TitleContains,
        [bool]$ShowLiveLogs = $false,
        [int]$DelaySeconds = $WaitSeconds
    )

    Stop-MuGenAICef

    $settingsObj = [ordered]@{
        ActiveService = 'Muse'
        SplitView = $false
        CloseToTray = $false
        StartMinimized = $false
        ShowLiveLogs = $ShowLiveLogs
        EnableGlobalHotkey = $true
        GlobalHotkeyGesture = 'Ctrl+Alt+M'
        CheckUpdatesOnStartup = $false
        EnableSoundNotifications = $false
        EnableToastNotifications = $false
        OpenLastWorkspaceOnStartup = $false
        ZoomMuse = 1.0
        ZoomGemini = 1.0
    }
    $windowObj = [ordered]@{
        X = $null
        Y = $null
        Width = 1280
        Height = 820
        IsMaximized = $false
    }

    [System.IO.File]::WriteAllText($settingsPath, ($settingsObj | ConvertTo-Json -Depth 4), [System.Text.UTF8Encoding]::new($false))
    [System.IO.File]::WriteAllText($windowStatePath, ($windowObj | ConvertTo-Json -Depth 4), [System.Text.UTF8Encoding]::new($false))

    if ($Arguments -and $Arguments.Count -gt 0) {
        $proc = Start-Process -FilePath $exePath -ArgumentList $Arguments -WorkingDirectory $distDir -PassThru
    }
    else {
        $proc = Start-Process -FilePath $exePath -WorkingDirectory $distDir -PassThru
    }

    Start-Sleep -Seconds $DelaySeconds

    $hwnd = [IntPtr]::Zero
    for ($i = 0; $i -lt 30; $i++) {
        $hwnd = [MuGenAICefScreenCapture]::FindVisibleWindow($proc.Id, $TitleContains)
        if ($hwnd -ne [IntPtr]::Zero) {
            break
        }
        Start-Sleep -Milliseconds 250
    }

    if ($hwnd -eq [IntPtr]::Zero) {
        throw "Could not find visible MuGenAI-CEF window matching '$TitleContains' for $FileName."
    }

    [void][MuGenAICefScreenCapture]::ShowWindow($hwnd, 9)
    Start-Sleep -Milliseconds 600

    $rect = New-Object MuGenAICefScreenCapture+RECT
    [void][MuGenAICefScreenCapture]::GetWindowRect($hwnd, [ref]$rect)
    $w = $rect.Right - $rect.Left
    $h = $rect.Bottom - $rect.Top

    if ($w -le 0 -or $h -le 0) {
        throw "Invalid window bounds ($w x $h) for $FileName."
    }

    $bmp = New-Object System.Drawing.Bitmap($w, $h)
    $gfx = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $hdc = $gfx.GetHdc()
        try {
            $ok = [MuGenAICefScreenCapture]::PrintWindow($hwnd, $hdc, [MuGenAICefScreenCapture]::PW_RENDERFULLCONTENT)
            if (-not $ok) {
                throw "PrintWindow failed for $FileName."
            }
        }
        finally {
            $gfx.ReleaseHdc($hdc)
        }

        $target = Join-Path $outDir $FileName
        $bmp.Save($target, [System.Drawing.Imaging.ImageFormat]::Png)
        $kb = [Math]::Round(((Get-Item $target).Length / 1KB), 1)
        Write-Host "Captured $FileName (${w}x${h}, ${kb} KB)"
    }
    finally {
        $gfx.Dispose()
        $bmp.Dispose()
    }
}

try {
    Save-Shot -FileName 'launcher.png' -Arguments @('--launcher') -TitleContains 'Launcher' -ShowLiveLogs $false -DelaySeconds 4
    Save-Shot -FileName 'muse.png' -Arguments @('--profile=muse-default') -TitleContains 'Muse' -ShowLiveLogs $false
    Save-Shot -FileName 'gemini.png' -Arguments @('--profile=gemini-default') -TitleContains 'Gemini' -ShowLiveLogs $false
    Save-Shot -FileName 'split.png' -Arguments @('--split=muse-default,gemini-default') -TitleContains '+' -ShowLiveLogs $false
    Save-Shot -FileName 'live-logs.png' -Arguments @('--profile=muse-default') -TitleContains 'Muse' -ShowLiveLogs $true
}
finally {
    Stop-MuGenAICef
    # Restore clean default settings
    $defaultSettings = [ordered]@{
        ActiveService = 'Muse'
        SplitView = $false
        CloseToTray = $true
        StartMinimized = $false
        ShowLiveLogs = $false
        EnableGlobalHotkey = $true
        GlobalHotkeyGesture = 'Ctrl+Alt+M'
        CheckUpdatesOnStartup = $true
        EnableSoundNotifications = $true
        EnableToastNotifications = $true
        OpenLastWorkspaceOnStartup = $false
        ZoomMuse = 1.0
        ZoomGemini = 1.0
    }
    [System.IO.File]::WriteAllText($settingsPath, ($defaultSettings | ConvertTo-Json -Depth 4), [System.Text.UTF8Encoding]::new($false))
}
