$ErrorActionPreference = "Stop"
$orbitData = Join-Path $env:LOCALAPPDATA "Orbit"
$orbitExe = Join-Path $env:LOCALAPPDATA "Programs\Orbit\Orbit.exe"
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

if (-not (Test-Path $orbitExe)) {
    Write-Warning "Orbit is not installed at $orbitExe. Install Orbit first: https://github.com/hamedsh82/Orbit/releases/latest"
}

Get-Process -Name Orbit -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Seconds 1

New-Item -ItemType Directory -Force -Path "$orbitData\themes", "$orbitData\scripts" | Out-Null
Copy-Item "$here\themes\iphone-16-pro.json" "$orbitData\themes\iphone-16-pro.json" -Force
Copy-Item "$here\scripts\*" "$orbitData\scripts\" -Force
Copy-Item "$here\settings.template.json" "$orbitData\settings.json" -Force

$runKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
Set-ItemProperty -Path $runKey -Name "OrbitLiveBridge" -Value "wscript.exe `"$orbitData\scripts\Start-OrbitBridge.vbs`""
Set-ItemProperty -Path $runKey -Name "OrbitPiluneHotkeys" -Value "wscript.exe `"$orbitData\scripts\Start-PiluneHotkeys.vbs`""

if (Test-Path $orbitExe) {
    Set-ItemProperty -Path $runKey -Name "Orbit" -Value "`"$orbitExe`""
    Start-Process "explorer.exe" -ArgumentList "`"$orbitExe`""
}
Start-Process "explorer.exe" -ArgumentList "`"$orbitData\scripts\Start-OrbitBridge.vbs`""
Start-Process "explorer.exe" -ArgumentList "`"$orbitData\scripts\Start-PiluneHotkeys.vbs`""
Write-Host "Orbit iPhone 16 Pro Edition installed successfully!" -ForegroundColor Green
