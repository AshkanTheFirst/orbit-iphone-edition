$ErrorActionPreference = "SilentlyContinue"

$createdNew = $false
$mutex = New-Object System.Threading.Mutex($true, "Local\OrbitPiluneHotkeysMutex", [ref]$createdNew)
if (-not $createdNew) { exit 0 }

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$ccScript = Join-Path $scriptDir "Orbit-ControlCenter.ps1"
$focusScript = Join-Path $scriptDir "Orbit-Focus.ps1"

$code = @"
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

public static class OrbitPiluneKeys {
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_NOREPEAT = 0x4000;
    private const uint WM_HOTKEY = 0x0312;

    private const int ID_CONTROL_CENTER = 101; // Ctrl+Alt+C
    private const int ID_FOCUS_25M = 102;      // Ctrl+Alt+P
    private const int ID_TERMINAL = 103;       // Alt+` (tilde)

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

    public static void Run(string ccScript, string focusScript) {
        bool r1 = RegisterHotKey(IntPtr.Zero, ID_CONTROL_CENTER, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 0x43); // C
        bool r2 = RegisterHotKey(IntPtr.Zero, ID_FOCUS_25M, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 0x50);      // P
        bool r3 = RegisterHotKey(IntPtr.Zero, ID_TERMINAL, MOD_ALT | MOD_NOREPEAT, 0xC0);                     // ` / ~

        try {
            MSG msg;
            while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0) {
                if (msg.message != WM_HOTKEY) continue;
                int id = msg.wParam.ToInt32();
                try {
                    if (id == ID_CONTROL_CENTER) {
                        Process.Start(new ProcessStartInfo("powershell.exe",
                            "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + ccScript + "\"") { UseShellExecute = false, CreateNoWindow = true });
                    } else if (id == ID_FOCUS_25M) {
                        Process.Start(new ProcessStartInfo("powershell.exe",
                            "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + focusScript + "\" 25m") { UseShellExecute = false, CreateNoWindow = true });
                    } else if (id == ID_TERMINAL) {
                        Process.Start(new ProcessStartInfo("wt.exe") { UseShellExecute = true });
                    }
                } catch {}
            }
        } finally {
            if (r1) UnregisterHotKey(IntPtr.Zero, ID_CONTROL_CENTER);
            if (r2) UnregisterHotKey(IntPtr.Zero, ID_FOCUS_25M);
            if (r3) UnregisterHotKey(IntPtr.Zero, ID_TERMINAL);
        }
    }
}
"@
Add-Type -TypeDefinition $code -Language CSharp

try {
    [OrbitPiluneKeys]::Run($ccScript, $focusScript)
} finally {
    if ($mutex) {
        try { $mutex.ReleaseMutex() } catch {}
        $mutex.Dispose()
    }
}
