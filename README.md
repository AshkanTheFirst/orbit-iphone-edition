# Orbit iPhone 16 Pro Edition

Customized **iPhone 16 Pro OLED Dynamic Island** setup for [hamedsh82/Orbit](https://github.com/hamedsh82/Orbit) on Windows 11, including:

- **Pitch-black rimless OLED theme** (`themes/iphone-16-pro.json`) with pure `#000000` surface, rounded clock, and iOS 18 palette + jelly press motion.
- **Tailored Orbit configuration** (`settings.template.json`):
  - Capsule pill (`126x32`, auto-width, click-to-expand, scroll to switch pages, hides in fullscreen).
  - Clean pitch-black idle state (`CapsuleSummary: false`, `MusicPausedHide: 3`).
  - AirDrop-style File Shelf (`Ctrl+Alt+V`) and global hotkeys.
  - Solar Hijri calendar + Iranian holidays (`SolarExtras`) & Tehran weather.
  - Custom **Freebuff** provider script (`https://www.codebuff.com/api/v1/freebuff/usage-summary` — add your own token inside Orbit Settings; no secrets stored in this repo).
- **Live Activity Bridge** (`scripts/Orbit-LiveBridge.ps1`):
  - VPN connection/disconnection alerts (Arman VPN, OpenVPN, Windscribe, Happ, etc.).
  - Internet Download Manager (IDM) live progress bar & completion alerts.
  - Smart Dell Battery Health Guardian (80% optimal, 95% unplug, 20% low, 10% critical).
  - Global **`F10`** Snipping Tool trigger with live thumbnail preview and `Open` / `Folder` buttons.
- **Pilune-inspired extras** (`scripts/Orbit-ControlCenter.ps1`, `scripts/Orbit-Focus.ps1`, `scripts/Orbit-PiluneHotkeys.ps1`):
  - **`Ctrl+Alt+C`** → Floating OLED Control Center right below the Dynamic Island.
  - **`Ctrl+Alt+P`** → 25-minute Focus Session countdown.
  - **`Alt+~`** → Quick Windows Terminal launcher.

## Hotkeys

| Shortcut | Action |
|---|---|
| `Ctrl+Alt+Space` | Expand / collapse Dynamic Island |
| `Ctrl+Alt+V` | Open Clipboard & AirDrop File Shelf |
| `Ctrl+Alt+N` | Open Notices |
| `Alt+Q` | Hold Click-Through |
| `Ctrl+Alt+T` | Toggle Click-Through |
| `Ctrl+Alt+H` | Hide / show Dynamic Island |
| `F10` | Windows Snipping Tool + live thumbnail preview |
| `Ctrl+Alt+C` | Floating Control Center |
| `Ctrl+Alt+P` | Start 25m Focus Session |
| `Alt+~` | Open Windows Terminal |

## Install

1. Install [Orbit v1.2.1+](https://github.com/hamedsh82/Orbit/releases/latest).
2. Run:
   ```powershell
   .\Install.ps1
   ```
3. Inside Orbit **Settings → Quotas and usage**, sign in to your own AI providers (and paste your Freebuff token into the **Freebuff** column if you use it).
