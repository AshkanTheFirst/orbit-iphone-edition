using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

public partial class MainWindow
{
    private bool _controlCenterOpen;
    private bool _controlCenterBuilt;

    private void ControlCenter_Click(object sender, RoutedEventArgs e)
    {
        if (_controlCenterOpen)
        {
            CloseControlCenter();
            return;
        }
        OpenControlCenter();
    }

    internal void OpenControlCenter()
    {
        EnsureControlCenterBuilt();
        _controlCenterOpen = true;
        foreach (var page in DeckPages.Order)
        {
            var el = PageContent(page);
            if (el.Visibility == Visibility.Visible) el.Visibility = Visibility.Collapsed;
        }
        ControlCenterContent.Visibility = Visibility.Visible;
        ControlCenterContent.IsHitTestVisible = true;
        if (ControlCenterButton is not null)
        {
            ControlCenterButton.Background = TryFindResource("PanelFillSelected") as Brush
                ?? new SolidColorBrush(Color.FromArgb(42, 255, 255, 255));
        }
    }

    internal void CloseControlCenter()
    {
        if (!_controlCenterOpen) return;
        _controlCenterOpen = false;
        ControlCenterContent.Visibility = Visibility.Collapsed;
        if (ControlCenterButton is not null) ControlCenterButton.Background = Brushes.Transparent;
        ShowPageContent(CurrentPage);
    }

    private void EnsureControlCenterBuilt()
    {
        if (_controlCenterBuilt) return;
        _controlCenterBuilt = true;

        var root = new Grid { Margin = new Thickness(14, 4, 14, 12) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { Margin = new Thickness(2, 0, 2, 10) };
        header.Children.Add(new TextBlock
        {
            Text = "Control Center",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(245, 245, 247)),
            VerticalAlignment = VerticalAlignment.Center
        });
        var backBtn = new Button
        {
            Content = "Back",
            HorizontalAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(10, 3, 10, 3),
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(180, 180, 192)),
            Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        backBtn.Click += (_, _) => CloseControlCenter();
        header.Children.Add(backBtn);
        Grid.SetRow(header, 0);
        root.Children.Add(header);

        var grid = new UniformGrid { Columns = 4, Rows = 2 };
        string scriptsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Orbit", "scripts");
        string focusScript = Path.Combine(scriptsDir, "Orbit-Focus.ps1");

        grid.Children.Add(MakeControlTile("Focus 25m", "Pomodoro timer", "#FF9F0A", "\uE916", () => RunPsScript(focusScript, "25m")));
        grid.Children.Add(MakeControlTile("Break 5m", "Quick recharge", "#32D74B", "\uE706", () => RunPsScript(focusScript, "break")));
        grid.Children.Add(MakeControlTile("Terminal", "Windows Terminal", "#64D2FF", "\uE756", () => LaunchShell("wt.exe")));
        grid.Children.Add(MakeControlTile("Screenshot", "Snipping Tool", "#0A84FF", "\uE91B", () => LaunchShell("ms-screenclip:")));
        grid.Children.Add(MakeControlTile("Night Light", "Display warmth", "#FFD60A", "\uE708", () => LaunchShell("ms-settings:nightlight")));
        grid.Children.Add(MakeControlTile("Sound Mixer", "App volumes", "#BF5AF2", "\uE767", () => LaunchShell("ms-settings:apps-volume")));
        grid.Children.Add(MakeControlTile("VPN", "Network tunnels", "#30D158", "\uE701", () => LaunchShell("ms-settings:network-vpn")));
        grid.Children.Add(MakeControlTile("Bluetooth", "Wireless devices", "#5E9BFF", "\uE702", () => LaunchShell("ms-settings:bluetooth")));

        Grid.SetRow(grid, 1);
        root.Children.Add(grid);
        ControlCenterContent.Children.Clear();
        ControlCenterContent.Children.Add(root);
    }

    private UIElement MakeControlTile(string title, string subtitle, string hexColor, string glyph, Action onClick)
    {
        var accent = (Color)ColorConverter.ConvertFromString(hexColor);
        var normalBg = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255));
        var hoverBg = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255));

        var border = new Border
        {
            Margin = new Thickness(4),
            Padding = new Thickness(10, 8, 10, 8),
            CornerRadius = new CornerRadius(12),
            Background = normalBg,
            BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Cursor = System.Windows.Input.Cursors.Hand
        };

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var topRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        topRow.Children.Add(new TextBlock
        {
            Text = glyph,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 14,
            Foreground = new SolidColorBrush(accent),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 7, 0)
        });
        topRow.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(245, 245, 247)),
            VerticalAlignment = VerticalAlignment.Center
        });
        stack.Children.Add(topRow);
        stack.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 10,
            Foreground = new SolidColorBrush(Color.FromArgb(165, 235, 235, 245))
        });

        border.Child = stack;
        border.MouseEnter += (_, _) => border.Background = hoverBg;
        border.MouseLeave += (_, _) => border.Background = normalBg;
        border.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            try { onClick(); } catch { }
        };
        return border;
    }

    private static void LaunchShell(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
    }

    private static void RunPsScript(string scriptPath, string args)
    {
        if (!File.Exists(scriptPath)) return;
        try
        {
            Process.Start(new ProcessStartInfo("powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\" {args}")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }
        catch { }
    }
}
