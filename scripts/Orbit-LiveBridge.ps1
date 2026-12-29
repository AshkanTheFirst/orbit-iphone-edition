$ErrorActionPreference = "SilentlyContinue"

# Single-instance guard so duplicate watchers never pile up
$createdNew = $false
$mutex = New-Object System.Threading.Mutex($true, "Local\OrbitLiveBridgeMutex", [ref]$createdNew)
if (-not $createdNew) { exit 0 }

$cli = Join-Path $env:LOCALAPPDATA "Programs\Orbit\orbit-cli.exe"
if (-not (Test-Path $cli)) { exit 0 }

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

# Win32 window enumerator for IDM download progress dialogs
$winType = @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public static class OrbitIdmWin {
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsProc enumProc, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxLength);

    [DllImport("user32.dll")]
    public static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    public static List<string> GetTitlesForPids(HashSet<uint> targetPids) {
        var results = new List<string>();
        EnumWindows((hWnd, lParam) => {
            uint pid;
            GetWindowThreadProcessId(hWnd, out pid);
            if (!targetPids.Contains(pid)) return true;
            int len = GetWindowTextLength(hWnd);
            if (len <= 0) return true;
            var sb = new StringBuilder(len + 1);
            GetWindowText(hWnd, sb, sb.Capacity);
            results.Add(hWnd.ToInt64() + "|" + sb.ToString());
            return true;
        }, IntPtr.Zero);
        return results;
    }
}
"@
Add-Type -TypeDefinition $winType -Language CSharp

# Global F10 hotkey listener + clipboard sequence helper for Windows Snipping Tool
$snipType = @"
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

public static class OrbitSnipHotkey {
    private const int HOTKEY_ID = 1;
    private const uint MOD_NOREPEAT = 0x4000;
    private const uint VK_F10 = 0x79;
    private const uint WM_HOTKEY = 0x0312;
    private const uint WM_QUIT = 0x0012;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG {
        public IntPtr hWnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(uint idThread, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    public static extern uint GetClipboardSequenceNumber();

    private static Thread _thread;
    private static uint _threadId;
    public static volatile bool Registered;
    public static volatile bool Ready;
    public static long LastTriggerTicks;

    public static void Start() {
        if (_thread != null && _thread.IsAlive) return;
        Ready = false;
        Registered = false;
        _thread = new Thread(() => {
            _threadId = GetCurrentThreadId();
            Registered = RegisterHotKey(IntPtr.Zero, HOTKEY_ID, MOD_NOREPEAT, VK_F10);
            Ready = true;
            if (!Registered) return;
            try {
                MSG msg;
                while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0) {
                    if (msg.message == WM_HOTKEY && msg.wParam.ToInt32() == HOTKEY_ID) {
                        Interlocked.Exchange(ref LastTriggerTicks, DateTime.UtcNow.Ticks);
                        try {
                            Process.Start(new ProcessStartInfo("ms-screenclip:") { UseShellExecute = true });
                        } catch {}
                    }
                }
            } finally {
                UnregisterHotKey(IntPtr.Zero, HOTKEY_ID);
            }
        });
        _thread.IsBackground = true;
        _thread.Start();
        for (int i = 0; i < 40 && !Ready; i++) Thread.Sleep(25);
    }

    public static void Stop() {
        if (_threadId != 0) {
            PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        }
    }

    public static long GetLastTriggerTicks() {
        return Interlocked.Read(ref LastTriggerTicks);
    }
}
"@
Add-Type -TypeDefinition $snipType -Language CSharp

function New-SnipThumbnail([string]$sourcePath, [string]$thumbPath, [int]$maxSide = 512) {
    $img = $null
    $bmp = $null
    $gfx = $null
    try {
        $img = [System.Drawing.Image]::FromFile($sourcePath)
        $origW = $img.Width
        $origH = $img.Height
        $scale = [Math]::Min(1.0, [double]$maxSide / [double][Math]::Max($origW, $origH))
        $newW = [Math]::Max(1, [int][Math]::Round($origW * $scale))
        $newH = [Math]::Max(1, [int][Math]::Round($origH * $scale))
        $bmp = New-Object System.Drawing.Bitmap($newW, $newH)
        $gfx = [System.Drawing.Graphics]::FromImage($bmp)
        $gfx.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $gfx.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $gfx.DrawImage($img, 0, 0, $newW, $newH)
        $bmp.Save($thumbPath, [System.Drawing.Imaging.ImageFormat]::Png)
        return @{ Width = $origW; Height = $origH; Ok = $true }
    } catch {
        return @{ Width = 0; Height = 0; Ok = $false }
    } finally {
        if ($gfx) { $gfx.Dispose() }
        if ($bmp) { $bmp.Dispose() }
        if ($img) { $img.Dispose() }
    }
}

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$screenshotsDir = Join-Path ([Environment]::GetFolderPath("MyPictures")) "Screenshots"
$thumbPath = Join-Path $scriptDir "last-snip-thumb.png"
$clipSavePath = Join-Path $scriptDir "last-snip-clip.png"
$statusPath = Join-Path $scriptDir "bridge-status.txt"

[OrbitSnipHotkey]::Start()
$statusLines = @(
    "Started=$((Get-Date).ToString('o'))",
    "F10HotkeyRegistered=$([OrbitSnipHotkey]::Registered)",
    "ScreenshotsDir=$screenshotsDir"
)
[System.IO.File]::WriteAllLines($statusPath, $statusLines)

function Test-OrbitReady {
    & $cli status | Out-Null
    return ($LASTEXITCODE -eq 0)
}

function Get-ActiveVpnName {
    $adapters = Get-NetAdapter | Where-Object {
        $_.Status -eq 'Up' -and (
            $_.Name -match 'VPN|Arman|Windscribe|Happ|OpenVPN|WireGuard|MLM|SplitRoute|SingBox|Mihomo|TAP|Wintun' -or
            $_.InterfaceDescription -match 'VPN|Tunnel|WireGuard|Wintun|TAP-Windows|OpenVPN|Arman|Windscribe'
        )
    } | Select-Object -First 1
    if ($adapters) { return $adapters.Name }
    return ""
}

$vpnInitialized = $false
$lastVpn = ""
# Track active IDM windows: key = hwnd string, value = hashtable @{ File; Pct }
$idmActive = @{}

# Smart Dell Battery Health Guardian state (hysteresis prevents spam)
$batteryInitialized = $false
$notified80 = $false
$notified95 = $false
$notifiedLow20 = $false
$notifiedCrit10 = $false

# Snipping Tool screenshot watcher state (initialize from current latest so old files don't fire)
$lastSnipKey = ""
if (Test-Path $screenshotsDir) {
    $latestExisting = Get-ChildItem -Path $screenshotsDir -Filter "*.png" -File -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    if ($latestExisting) {
        $lastSnipKey = "$($latestExisting.FullName)|$($latestExisting.LastWriteTimeUtc.Ticks)"
    }
}
$lastClipSeq = [OrbitSnipHotkey]::GetClipboardSequenceNumber()
$pendingClipSeq = [uint32]0
$pendingClipSeenAt = [DateTime]::MinValue

try {
    while ($true) {
        $lastF10Ticks = [OrbitSnipHotkey]::GetLastTriggerTicks()
        $f10Recent = ($lastF10Ticks -gt 0) -and (([DateTime]::UtcNow.Ticks - $lastF10Ticks) -lt [TimeSpan]::FromSeconds(30).Ticks)
        if ($f10Recent) {
            Start-Sleep -Milliseconds 350
        } else {
            Start-Sleep -Seconds 2
        }

        if (-not (Get-Process -Name "Orbit" -ErrorAction SilentlyContinue)) {
            $vpnInitialized = $false
            $idmActive.Clear()
            continue
        }

        if (-not (Test-OrbitReady)) { continue }

        # --- 1. VPN Live Status ---
        $currentVpn = Get-ActiveVpnName
        if (-not $vpnInitialized) {
            $vpnInitialized = $true
            $lastVpn = $currentVpn
            if ($currentVpn -ne "") {
                & $cli notify send "VPN Connected" "$currentVpn" -s "VPN" -k "vpn-status" -c success -l 1 --no-history | Out-Null
            }
        } elseif ($currentVpn -ne $lastVpn) {
            if ($currentVpn -ne "") {
                & $cli notify send "VPN Connected" "$currentVpn" -s "VPN" -k "vpn-status" -c success --glow "#32D74B" -l 2 | Out-Null
            } else {
                $prev = if ($lastVpn -ne "") { $lastVpn } else { "Tunnel" }
                & $cli notify send "VPN Disconnected" "$prev" -s "VPN" -k "vpn-status" -c warning --glow "#FF9F0A" -l 2 | Out-Null
            }
            $lastVpn = $currentVpn
        }

        # --- 2. IDM Download Progress ---
        $idmProcs = Get-Process -Name "IDMan" -ErrorAction SilentlyContinue
        $seen = @{}

        if ($idmProcs) {
            $pidSet = New-Object 'System.Collections.Generic.HashSet[uint32]'
            foreach ($p in $idmProcs) { [void]$pidSet.Add([uint32]$p.Id) }

            $windows = [OrbitIdmWin]::GetTitlesForPids($pidSet)
            foreach ($entry in $windows) {
                $sep = $entry.IndexOf('|')
                if ($sep -lt 1) { continue }
                $hwnd = $entry.Substring(0, $sep)
                $title = $entry.Substring($sep + 1).Trim()

                # IDM download progress dialog titles start with e.g. "45.3% filename.ext"
                if ($title -match '^(\d+(?:\.\d+)?)\s*%\s+(.+)$') {
                    $pctVal = [int][Math]::Floor([double]$Matches[1])
                    $pctVal = [Math]::Max(0, [Math]::Min(100, $pctVal))
                    $fileName = $Matches[2].Trim()
                    if ($fileName.Length -gt 48) { $fileName = $fileName.Substring(0, 45) + "..." }

                    $seen[$hwnd] = $true
                    $prev = $idmActive[$hwnd]
                    if (-not $prev -or $prev.Pct -ne $pctVal) {
                        $idmActive[$hwnd] = @{ File = $fileName; Pct = $pctVal }
                        & $cli notify send "$fileName" "$pctVal% · IDM" -s "IDM" -k "idm-$hwnd" --progress $pctVal -l 1 --no-history | Out-Null
                    }
                }
            }
        }

        # Close or celebrate finished IDM downloads
        $toRemove = @()
        foreach ($key in @($idmActive.Keys)) {
            if (-not $seen.ContainsKey($key)) {
                $info = $idmActive[$key]
                & $cli notify close "idm-$key" -s "IDM" | Out-Null
                if ($info.Pct -ge 90) {
                    & $cli notify send "Download Complete" "$($info.File)" -s "IDM" -c success --glow "#32D74B" -l 2 | Out-Null
                }
                $toRemove += $key
            }
        }
        foreach ($key in $toRemove) { $idmActive.Remove($key) }

        # --- 3. Smart Dell Battery Health Guardian ---
        $ps = [System.Windows.Forms.SystemInformation]::PowerStatus
        $isPlugged = ($ps.PowerLineStatus -eq 'Online')
        $batPct = [int][Math]::Round($ps.BatteryLifePercent * 100)
        if ($batPct -gt 0 -and $batPct -le 100) {
            if (-not $batteryInitialized) {
                $batteryInitialized = $true
                $notified80 = ($isPlugged -and $batPct -ge 80)
                $notified95 = ($isPlugged -and $batPct -ge 95)
                $notifiedLow20 = (-not $isPlugged -and $batPct -le 20)
                $notifiedCrit10 = (-not $isPlugged -and $batPct -le 10)
            } elseif ($isPlugged) {
                $notifiedLow20 = $false
                $notifiedCrit10 = $false
                if ($batPct -ge 95 -and -not $notified95) {
                    $notified95 = $true
                    $notified80 = $true
                    & $cli notify send "Battery at $batPct%" "Unplug charger to protect Dell battery" -s "Battery" -k "battery-health" -c success --glow "#32D74B" -l 2 | Out-Null
                } elseif ($batPct -ge 80 -and -not $notified80) {
                    $notified80 = $true
                    & $cli notify send "Battery at $batPct%" "Optimal charge reached (80%)" -s "Battery" -k "battery-health" -c success --glow "#32D74B" -l 2 | Out-Null
                }
            } else {
                if ($batPct -le 78) {
                    $notified80 = $false
                    $notified95 = $false
                }
                if ($batPct -le 10 -and -not $notifiedCrit10) {
                    $notifiedCrit10 = $true
                    $notifiedLow20 = $true
                    & $cli notify send "Critical Battery · $batPct%" "Plug in charger immediately" -s "Battery" -k "battery-low" -c error --glow "#FF5E57" -l 3 | Out-Null
                } elseif ($batPct -le 20 -and -not $notifiedLow20) {
                    $notifiedLow20 = $true
                    & $cli notify send "Low Battery · $batPct%" "Connect charger soon" -s "Battery" -k "battery-low" -c warning --glow "#FF9F0A" -l 2 | Out-Null
                }
            }
        }

        # --- 4. Windows Snipping Tool Live Screenshot Preview ---
        $snipHandledThisTick = $false
        if (Test-Path $screenshotsDir) {
            $newest = Get-ChildItem -Path $screenshotsDir -Filter "*.png" -File -ErrorAction SilentlyContinue |
                Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
            if ($newest) {
                $snipKey = "$($newest.FullName)|$($newest.LastWriteTimeUtc.Ticks)"
                if ($snipKey -ne $lastSnipKey) {
                    $readable = $false
                    for ($r = 0; $r -lt 20; $r++) {
                        try {
                            $fs = [System.IO.File]::Open($newest.FullName, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
                            $len = $fs.Length
                            $fs.Close()
                            if ($len -gt 0) { $readable = $true; break }
                        } catch {}
                        Start-Sleep -Milliseconds 100
                    }
                    if ($readable) {
                        $lastSnipKey = $snipKey
                        $lastClipSeq = [OrbitSnipHotkey]::GetClipboardSequenceNumber()
                        $pendingClipSeq = [uint32]0
                        $snipHandledThisTick = $true
                        $info = New-SnipThumbnail -sourcePath $newest.FullName -thumbPath $thumbPath -maxSide 512
                        if ($info.Ok) {
                            $dim = "$($info.Width)x$($info.Height)"
                            & $cli notify send "Screenshot Captured" "$dim · Copied & Saved" -s "Snipping Tool" -k "last-snip" -c success --image "$thumbPath" --open "Open=$($newest.FullName)" --open "Folder=$screenshotsDir" --glow "#64D2FF" -l 2 | Out-Null
                        } else {
                            & $cli notify send "Screenshot Captured" "Copied & Saved" -s "Snipping Tool" -k "last-snip" -c success --open "Open=$($newest.FullName)" --open "Folder=$screenshotsDir" --glow "#64D2FF" -l 2 | Out-Null
                        }
                    }
                }
            }
        }

        # Clipboard-only fallback (if Snipping Tool auto-save is off)
        if (-not $snipHandledThisTick -and $f10Recent) {
            $curClipSeq = [OrbitSnipHotkey]::GetClipboardSequenceNumber()
            if ($curClipSeq -ne $lastClipSeq) {
                if ($pendingClipSeq -ne $curClipSeq) {
                    $pendingClipSeq = $curClipSeq
                    $pendingClipSeenAt = [DateTime]::UtcNow
                } elseif (([DateTime]::UtcNow - $pendingClipSeenAt).TotalMilliseconds -ge 800) {
                    $lastClipSeq = $curClipSeq
                    $pendingClipSeq = [uint32]0
                    try {
                        if ([System.Windows.Forms.Clipboard]::ContainsImage()) {
                            $clipImg = [System.Windows.Forms.Clipboard]::GetImage()
                            if ($clipImg) {
                                try {
                                    $clipImg.Save($clipSavePath, [System.Drawing.Imaging.ImageFormat]::Png)
                                } finally {
                                    $clipImg.Dispose()
                                }
                                $info = New-SnipThumbnail -sourcePath $clipSavePath -thumbPath $thumbPath -maxSide 512
                                if ($info.Ok) {
                                    $dim = "$($info.Width)x$($info.Height)"
                                    & $cli notify send "Screenshot Captured" "$dim · Ready in Clipboard" -s "Snipping Tool" -k "last-snip" -c success --image "$thumbPath" --open "Open=$clipSavePath" --glow "#64D2FF" -l 2 | Out-Null
                                }
                            }
                        }
                    } catch {}
                }
            }
        }
    }
} finally {
    [OrbitSnipHotkey]::Stop()
    if ($mutex) {
        try { $mutex.ReleaseMutex() } catch {}
        $mutex.Dispose()
    }
}
