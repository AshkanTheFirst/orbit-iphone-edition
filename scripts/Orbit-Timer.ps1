param(
    [Parameter(Position = 0)]
    [string]$Action = "25m",
    [Parameter(Position = 1)]
    [string]$Title = "Focus"
)

$cli = Join-Path $env:LOCALAPPDATA "Programs\Orbit\orbit-cli.exe"
if (-not (Test-Path $cli)) {
    Write-Error "orbit-cli.exe not found at $cli"
    exit 1
}

switch ($Action.ToLowerInvariant()) {
    "stop" {
        if ($Title -eq "Focus") {
            Write-Host "Usage: .\Orbit-Timer.ps1 stop <KEY>"
            exit 1
        }
        & $cli timer stop $Title
    }
    "stopwatch" {
        & $cli stopwatch start $Title
    }
    "stop-watch" {
        & $cli stopwatch stop $Title
    }
    default {
        if ($Action -match '^\d{1,2}:\d{2}$') {
            & $cli timer start --at $Action $Title
        } else {
            & $cli timer start $Action $Title
        }
    }
}
