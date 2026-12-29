param(
    [Parameter(Position = 0)]
    [string]$Mode = "25m",
    [Parameter(Position = 1)]
    [string]$Label = "Focus Session"
)

$cli = Join-Path $env:LOCALAPPDATA "Programs\Orbit\orbit-cli.exe"
if (-not (Test-Path $cli)) { exit 1 }

switch ($Mode.ToLowerInvariant()) {
    "stop" {
        & $cli timer stop "pilune-focus" | Out-Null
        & $cli notify send "Focus Ended" "Back to normal mode" -s "Orbit" -c info -l 2 | Out-Null
    }
    "break" {
        & $cli timer start 5m "Short Break" | Out-Null
        & $cli notify send "Break Started" "5 min recharge" -s "Orbit" -c success --glow "#32D74B" -l 2 | Out-Null
    }
    default {
        & $cli timer start $Mode $Label | Out-Null
        & $cli notify send "Focus Session Started" "$Mode · Stay in flow" -s "Orbit" -c warning --glow "#FF9F0A" -l 2 | Out-Null
    }
}
