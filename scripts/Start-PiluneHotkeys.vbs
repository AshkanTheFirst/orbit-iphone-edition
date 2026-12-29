Set WshShell = CreateObject("WScript.Shell")
scriptPath = WshShell.ExpandEnvironmentStrings("%LOCALAPPDATA%\Orbit\scripts\Orbit-PiluneHotkeys.ps1")
WshShell.Run "powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File """ & scriptPath & """", 0, False
