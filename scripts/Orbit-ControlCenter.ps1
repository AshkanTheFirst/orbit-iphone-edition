Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$cli = Join-Path $env:LOCALAPPDATA "Programs\Orbit\orbit-cli.exe"
$focusScript = Join-Path $scriptDir "Orbit-Focus.ps1"

$form = New-Object System.Windows.Forms.Form
$form.Text = "Orbit Control Center"
$form.FormBorderStyle = "None"
$form.StartPosition = "Manual"
$form.TopMost = $true
$form.ShowInTaskbar = $false
$form.BackColor = [System.Drawing.Color]::FromArgb(10, 10, 12)
$form.ForeColor = [System.Drawing.Color]::White
$form.Width = 340
$form.Height = 250
$form.Opacity = 0.97

# Position centered right below the Dynamic Island
$screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
$form.Left = [int](($screen.Width - $form.Width) / 2)
$form.Top = 50

# Rounded corners
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class OrbitRound {
    [DllImport("gdi32.dll")]
    public static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
}
"@
$form.Region = [System.Drawing.Region]::FromHrgn([OrbitRound]::CreateRoundRectRgn(0, 0, $form.Width, $form.Height, 24, 24))

$title = New-Object System.Windows.Forms.Label
$title.Text = "Control Center"
$title.Font = New-Object System.Drawing.Font("Segoe UI Semibold", 10.5)
$title.ForeColor = [System.Drawing.Color]::FromArgb(220, 220, 228)
$title.Location = New-Object System.Drawing.Point(16, 12)
$title.AutoSize = $true
$form.Controls.Add($title)

$closeBtn = New-Object System.Windows.Forms.Label
$closeBtn.Text = "ESC"
$closeBtn.Font = New-Object System.Drawing.Font("Segoe UI", 8)
$closeBtn.ForeColor = [System.Drawing.Color]::FromArgb(140, 140, 152)
$closeBtn.Location = New-Object System.Drawing.Point(298, 14)
$closeBtn.AutoSize = $true
$closeBtn.Cursor = [System.Windows.Forms.Cursors]::Hand
$closeBtn.Add_Click({ $form.Close() })
$form.Controls.Add($closeBtn)

function Add-Tile([string]$text, [int]$x, [int]$y, [int]$w, [int]$h, [string]$accentHex, [scriptblock]$onClick) {
    $btn = New-Object System.Windows.Forms.Button
    $btn.Text = $text
    $btn.Location = New-Object System.Drawing.Point($x, $y)
    $btn.Size = New-Object System.Drawing.Size($w, $h)
    $btn.FlatStyle = "Flat"
    $btn.FlatAppearance.BorderSize = 1
    $btn.FlatAppearance.BorderColor = [System.Drawing.Color]::FromArgb(38, 38, 44)
    $btn.BackColor = [System.Drawing.Color]::FromArgb(24, 24, 28)
    $btn.ForeColor = [System.Drawing.ColorTranslator]::FromHtml($accentHex)
    $btn.Font = New-Object System.Drawing.Font("Segoe UI Semibold", 9.5)
    $btn.Cursor = [System.Windows.Forms.Cursors]::Hand
    $btn.Add_Click({
        try { & $onClick } catch {}
        $form.Close()
    }.GetNewClosure())
    $form.Controls.Add($btn)
}

$col1 = 16; $col2 = 176; $tw = 148; $th = 42
Add-Tile "Focus 25m"     $col1 44  $tw $th "#FF9F0A" { Start-Process powershell.exe -ArgumentList "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$focusScript`" 25m" }
Add-Tile "Break 5m"      $col2 44  $tw $th "#32D74B" { Start-Process powershell.exe -ArgumentList "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$focusScript`" break" }
Add-Tile "Terminal"      $col1 94  $tw $th "#64D2FF" { Start-Process "wt.exe" -ErrorAction SilentlyContinue }
Add-Tile "Screenshot"    $col2 94  $tw $th "#0A84FF" { Start-Process "ms-screenclip:" }
Add-Tile "Display/Night" $col1 144 $tw $th "#FFD60A" { Start-Process "ms-settings:nightlight" }
Add-Tile "Sound Mixer"   $col2 144 $tw $th "#BF5AF2" { Start-Process "ms-settings:apps-volume" }
Add-Tile "Network/VPN"   $col1 194 $tw $th "#30D158" { Start-Process "ms-settings:network-vpn" }
Add-Tile "Bluetooth"     $col2 194 $tw $th "#5E9BFF" { Start-Process "ms-settings:bluetooth" }

$form.KeyPreview = $true
$form.Add_KeyDown({ if ($_.KeyCode -eq "Escape") { $form.Close() } })
$form.Add_Deactivate({ $form.Close() })

[System.Windows.Forms.Application]::Run($form)
