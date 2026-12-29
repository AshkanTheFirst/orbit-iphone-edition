using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

public partial class MainWindow
{
    private BoostPageView? _boostView;
    private bool _boostStale = true;

    private void RenderBoostPage()
    {
        if (!_expanded && !_preview) { _boostStale = true; ShowPageContent(DeckPage.Boost); return; }
        _boostStale = false;
        ShowPageContent(DeckPage.Boost);
        RefreshStatus();
        BoostContent.Margin = new Thickness(_header.ContentSide, 0, _header.ContentSide, 10);
        if (_boostView is null)
        {
            _boostView = new BoostPageView();
            BoostContent.Children.Clear();
            BoostContent.Children.Add(_boostView);
        }
        _boostView.StartLive();
    }

    private void ReleaseBoostPage()
    {
        _boostView?.StopLive();
        _boostView = null;
        _boostStale = true;
    }
}

internal sealed class BoostPageView : Grid
{
    private enum SortMode { Ram, Cpu, Disk }

    private sealed class ProcEntry
    {
        public int Pid;
        public string Name = "";
        public string Display = "";
        public long WorkingSet;
        public float CpuPct;
        public double DiskBps;
        public bool Protected;
    }

    private static readonly HashSet<string> ProtectedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "idle", "registry", "smss", "csrss", "wininit", "winlogon",
        "services", "lsass", "svchost", "dwm", "fontdrvhost", "memory compression",
        "ntoskrnl", "sihost", "ctfmon", "audiodg", "MsMpEng", "SecurityHealthService", "Orbit"
    };

    private static readonly Color ColBlue = Color.FromRgb(10, 132, 255);
    private static readonly Color ColCyan = Color.FromRgb(100, 210, 255);
    private static readonly Color ColGreen = Color.FromRgb(50, 215, 75);
    private static readonly Color ColPurple = Color.FromRgb(191, 90, 242);
    private static readonly Color ColOrange = Color.FromRgb(255, 159, 10);
    private static readonly Color ColRed = Color.FromRgb(255, 94, 87);
    private static readonly Color ColCard = Color.FromArgb(24, 255, 255, 255);
    private static readonly Color ColBorder = Color.FromArgb(38, 255, 255, 255);

    private readonly DispatcherTimer _timer;
    private readonly HashSet<int> _checkedPids = new();
    private readonly Dictionary<int, (TimeSpan Cpu, ulong Io, DateTime Time)> _prev = new();
    private readonly Dictionary<string, string> _descCache = new(StringComparer.OrdinalIgnoreCase);

    private PerformanceCounter? _cpuCounter;
    private PerformanceCounter? _diskCounter;
    private SortMode _sort = SortMode.Ram;
    private int _sampling;
    private bool _turboOn;
    private string _savedPowerGuid = "";
    private readonly List<string> _pausedSvcs = new();

    private readonly GaugeWidget _gRam;
    private readonly GaugeWidget _gCpu;
    private readonly GaugeWidget _gDisk;
    private readonly TextBlock _statusText;
    private readonly Border _turboBtn;
    private readonly TextBlock _turboLabel;
    private readonly TextBlock _procHeader;
    private readonly StackPanel _procListPanel;
    private readonly Border _endTaskBtn;
    private readonly TextBlock _endTaskLabel;
    private readonly Border _sortRamBtn, _sortCpuBtn, _sortDiskBtn;

    public BoostPageView()
    {
        try { _cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total"); _cpuCounter.NextValue(); } catch { }
        try { _diskCounter = new PerformanceCounter("PhysicalDisk", "% Disk Time", "_Total"); _diskCounter.NextValue(); } catch { }

        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(268) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // ===== LEFT COLUMN: 3 Radial Gauges + Status + 2x2 Action Pills =====
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Stretch };
        SetColumn(left, 0);
        Children.Add(left);

        var gaugesRow = new UniformGridLike(3);
        _gRam = new GaugeWidget("RAM", ColBlue, () => SetSort(SortMode.Ram));
        _gCpu = new GaugeWidget("CPU", ColPurple, () => SetSort(SortMode.Cpu));
        _gDisk = new GaugeWidget("Disk", ColGreen, () => SetSort(SortMode.Disk));
        gaugesRow.Add(_gRam);
        gaugesRow.Add(_gCpu);
        gaugesRow.Add(_gDisk);
        left.Children.Add(gaugesRow);

        var statusPill = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(20, 10, 132, 255)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(55, 10, 132, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 8, 0, 8)
        };
        _statusText = new TextBlock
        {
            Text = "Ready · 1-Click RAM Boost & Task Control",
            Foreground = new SolidColorBrush(ColCyan),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        statusPill.Child = _statusText;
        left.Children.Add(statusPill);

        var actionsGrid = new Grid();
        actionsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actionsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        actionsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actionsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        actionsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(8) });
        actionsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var boostBtn = MakeActionBtn("Boost RAM", ColBlue, true, out _, RunRamBoost);
        SetRow(boostBtn, 0); SetColumn(boostBtn, 0); actionsGrid.Children.Add(boostBtn);

        _turboBtn = MakeActionBtn("Turbo Mode", ColGreen, false, out _turboLabel, ToggleTurbo);
        SetRow(_turboBtn, 0); SetColumn(_turboBtn, 2); actionsGrid.Children.Add(_turboBtn);

        var cleanBtn = MakeActionBtn("Quick Clean", ColCyan, false, out _, RunQuickClean);
        SetRow(cleanBtn, 2); SetColumn(cleanBtn, 0); actionsGrid.Children.Add(cleanBtn);

        var snapBtn = MakeActionBtn("Screenshot", ColPurple, false, out _, RunScreenshot);
        SetRow(snapBtn, 2); SetColumn(snapBtn, 2); actionsGrid.Children.Add(snapBtn);

        left.Children.Add(actionsGrid);

        // ===== RIGHT COLUMN: Live Interactive Process Killer =====
        var rightCard = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(ColBorder),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 8, 10, 8)
        };
        SetColumn(rightCard, 2);
        Children.Add(rightCard);

        var rightGrid = new Grid();
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        rightCard.Child = rightGrid;

        var topBar = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        SetRow(topBar, 0);
        rightGrid.Children.Add(topBar);

        _endTaskBtn = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(40, 255, 94, 87)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(120, 255, 94, 87)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 3, 10, 3),
            Cursor = Cursors.Hand,
            Opacity = 0.45
        };
        _endTaskLabel = new TextBlock { Text = "End Task", Foreground = Brushes.White, FontSize = 11, FontWeight = FontWeights.SemiBold };
        _endTaskBtn.Child = _endTaskLabel;
        _endTaskBtn.MouseLeftButtonUp += (_, _) => EndChecked();
        DockPanel.SetDock(_endTaskBtn, Dock.Right);
        topBar.Children.Add(_endTaskBtn);

        var sortStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        _sortRamBtn = MakeSortChip("RAM", () => SetSort(SortMode.Ram));
        _sortCpuBtn = MakeSortChip("CPU", () => SetSort(SortMode.Cpu));
        _sortDiskBtn = MakeSortChip("Disk", () => SetSort(SortMode.Disk));
        sortStack.Children.Add(_sortRamBtn);
        sortStack.Children.Add(_sortCpuBtn);
        sortStack.Children.Add(_sortDiskBtn);
        DockPanel.SetDock(sortStack, Dock.Right);
        topBar.Children.Add(sortStack);

        _procHeader = new TextBlock
        {
            Text = "High RAM usage",
            Foreground = new SolidColorBrush(Color.FromRgb(226, 230, 240)),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        topBar.Children.Add(_procHeader);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        _procListPanel = new StackPanel();
        scroll.Content = _procListPanel;
        SetRow(scroll, 1);
        rightGrid.Children.Add(scroll);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _timer.Tick += (_, _) => PollAsync();

        UpdateSortVisuals();
        IsVisibleChanged += (_, _) => { if (IsVisible) StartLive(); else StopLive(); };
    }

    public void StartLive()
    {
        if (!_timer.IsEnabled) { _timer.Start(); PollAsync(); }
    }

    public void StopLive()
    {
        _timer.Stop();
    }

    private void SetSort(SortMode mode)
    {
        _sort = mode;
        UpdateSortVisuals();
        PollAsync();
    }

    private void UpdateSortVisuals()
    {
        StyleChip(_sortRamBtn, _sort == SortMode.Ram, ColBlue);
        StyleChip(_sortCpuBtn, _sort == SortMode.Cpu, ColPurple);
        StyleChip(_sortDiskBtn, _sort == SortMode.Disk, ColGreen);
        _gRam.SetSelected(_sort == SortMode.Ram);
        _gCpu.SetSelected(_sort == SortMode.Cpu);
        _gDisk.SetSelected(_sort == SortMode.Disk);
    }

    private static Border MakeSortChip(string text, Action onClick)
    {
        var b = new Border
        {
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(2, 0, 2, 0),
            Cursor = Cursors.Hand,
            BorderThickness = new Thickness(1)
        };
        b.Child = new TextBlock { Text = text, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
        b.MouseLeftButtonUp += (_, _) => onClick();
        return b;
    }

    private static void StyleChip(Border b, bool active, Color accent)
    {
        b.Background = new SolidColorBrush(active ? Color.FromArgb(70, accent.R, accent.G, accent.B) : Color.FromArgb(16, 255, 255, 255));
        b.BorderBrush = new SolidColorBrush(active ? accent : Color.FromArgb(30, 255, 255, 255));
    }

    private static Border MakeActionBtn(string text, Color accent, bool filled, out TextBlock label, Action onClick)
    {
        var b = new Border
        {
            Background = new SolidColorBrush(filled ? Color.FromArgb(190, accent.R, accent.G, accent.B) : ColCard),
            BorderBrush = new SolidColorBrush(filled ? accent : Color.FromArgb(70, accent.R, accent.G, accent.B)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 8, 8, 8),
            Cursor = Cursors.Hand
        };
        label = new TextBlock
        {
            Text = text,
            Foreground = Brushes.White,
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        b.Child = label;
        b.MouseEnter += (_, _) => b.Opacity = 0.88;
        b.MouseLeave += (_, _) => b.Opacity = 1.0;
        b.MouseLeftButtonUp += (_, _) => onClick();
        return b;
    }

    private void PollAsync()
    {
        if (Interlocked.CompareExchange(ref _sampling, 1, 0) != 0) return;
        Task.Run(() =>
        {
            try
            {
                float cpu = 0, disk = 0, ram = 0;
                double ramUsed = 0, ramTotal = 0;
                try { if (_cpuCounter is not null) cpu = Math.Clamp(_cpuCounter.NextValue(), 0, 100); } catch { }
                try { if (_diskCounter is not null) disk = Math.Clamp(_diskCounter.NextValue(), 0, 100); } catch { }
                try
                {
                    var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
                    if (GlobalMemoryStatusEx(m))
                    {
                        ram = Math.Clamp(m.dwMemoryLoad, 0, 100);
                        ramTotal = m.ullTotalPhys / 1073741824.0;
                        ramUsed = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0;
                    }
                }
                catch { }

                var procs = SampleProcesses();
                Dispatcher.BeginInvoke(() => RenderSnapshot(ram, ramUsed, ramTotal, cpu, disk, procs));
            }
            catch { }
            finally { Interlocked.Exchange(ref _sampling, 0); }
        });
    }

    private List<ProcEntry> SampleProcesses()
    {
        var list = new List<ProcEntry>();
        Process[] all;
        try { all = Process.GetProcesses(); } catch { return list; }
        var now = DateTime.Now;
        int cores = Math.Max(1, Environment.ProcessorCount);
        var alive = new HashSet<int>();

        foreach (var p in all)
        {
            try
            {
                int pid = p.Id;
                alive.Add(pid);
                if (pid <= 4) continue;
                long ws = p.WorkingSet64;
                string name = p.ProcessName;
                TimeSpan curCpu = TimeSpan.Zero;
                bool hasCpu = false;
                try { curCpu = p.TotalProcessorTime; hasCpu = true; } catch { }
                ulong curIo = 0;
                bool hasIo = TryGetIo(pid, out curIo);

                float cpuPct = 0;
                double ioBps = 0;
                if (_prev.TryGetValue(pid, out var prev))
                {
                    double dt = (now - prev.Time).TotalSeconds;
                    if (dt > 0.15)
                    {
                        if (hasCpu) cpuPct = Math.Clamp((float)((curCpu - prev.Cpu).TotalMilliseconds / (dt * 1000.0 * cores) * 100.0), 0, 100);
                        if (hasIo && curIo >= prev.Io) ioBps = (curIo - prev.Io) / dt;
                    }
                }
                _prev[pid] = (curCpu, curIo, now);

                string disp = name;
                if (ws >= 20 * 1048576 || cpuPct >= 0.5f || ioBps >= 8192)
                {
                    try
                    {
                        string? exe = p.MainModule?.FileName;
                        if (!string.IsNullOrEmpty(exe))
                        {
                            if (!_descCache.TryGetValue(exe, out disp!))
                            {
                                var fv = FileVersionInfo.GetVersionInfo(exe);
                                disp = !string.IsNullOrWhiteSpace(fv.FileDescription) ? fv.FileDescription.Trim() : name;
                                if (_descCache.Count > 300) _descCache.Clear();
                                _descCache[exe] = disp;
                            }
                        }
                    }
                    catch { }
                }

                list.Add(new ProcEntry
                {
                    Pid = pid, Name = name, Display = disp,
                    WorkingSet = ws, CpuPct = cpuPct, DiskBps = ioBps,
                    Protected = ProtectedNames.Contains(name)
                });
            }
            catch { }
            finally { try { p.Dispose(); } catch { } }
        }
        foreach (var k in _prev.Keys.Where(k => !alive.Contains(k)).ToList()) _prev.Remove(k);
        return list;
    }

    private void RenderSnapshot(float ram, double ramUsed, double ramTotal, float cpu, float disk, List<ProcEntry> procs)
    {
        _gRam.Update(ram, $"{ramUsed:F1}G");
        _gCpu.Update(cpu, $"{Environment.ProcessorCount}T");
        _gDisk.Update(disk, "I/O");

        var alive = procs.Select(p => p.Pid).ToHashSet();
        _checkedPids.RemoveWhere(id => !alive.Contains(id));

        IEnumerable<ProcEntry> sorted = _sort switch
        {
            SortMode.Cpu => procs.OrderByDescending(p => p.CpuPct).ThenByDescending(p => p.WorkingSet),
            SortMode.Disk => procs.OrderByDescending(p => p.DiskBps).ThenByDescending(p => p.WorkingSet),
            _ => procs.OrderByDescending(p => p.WorkingSet)
        };
        var top = sorted.Take(16).ToList();

        if (_sort == SortMode.Ram)
        {
            double hiGb = procs.Where(p => p.WorkingSet >= 80 * 1048576).Sum(p => (double)p.WorkingSet) / 1073741824.0;
            _procHeader.Text = $"High RAM usage · {hiGb:F2} GB";
        }
        else if (_sort == SortMode.Cpu) _procHeader.Text = $"High CPU usage · {cpu:F0}%";
        else _procHeader.Text = $"Active Disk I/O · {disk:F0}%";

        double maxV = _sort switch
        {
            SortMode.Cpu => Math.Max(10, top.Select(x => (double)x.CpuPct).DefaultIfEmpty(10).Max()),
            SortMode.Disk => Math.Max(1024, top.Select(x => x.DiskBps).DefaultIfEmpty(1024).Max()),
            _ => Math.Max(1, top.Select(x => (double)x.WorkingSet).DefaultIfEmpty(1).Max())
        };

        _procListPanel.Children.Clear();
        foreach (var p in top)
        {
            bool sel = _checkedPids.Contains(p.Pid);
            double raw = _sort == SortMode.Ram ? p.WorkingSet : (_sort == SortMode.Cpu ? p.CpuPct : p.DiskBps);
            double frac = Math.Clamp(raw / maxV, 0.02, 1.0);
            Color barC = _sort == SortMode.Ram ? ColBlue : (_sort == SortMode.Cpu ? ColPurple : ColGreen);

            var row = new Border
            {
                Background = new SolidColorBrush(sel ? Color.FromArgb(46, 10, 132, 255) : Color.FromArgb(14, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(sel ? ColBlue : Colors.Transparent),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(0, 1.5, 0, 1.5),
                Cursor = Cursors.Hand
            };

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var dot = new Ellipse
            {
                Width = 12, Height = 12,
                Fill = sel ? new SolidColorBrush(ColBlue) : Brushes.Transparent,
                Stroke = new SolidColorBrush(sel ? ColCyan : Color.FromArgb(120, 255, 255, 255)),
                StrokeThickness = 1.4,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            SetColumn(dot, 0); g.Children.Add(dot);

            var nameStack = new StackPanel();
            nameStack.Children.Add(new TextBlock
            {
                Text = p.Protected ? p.Display + " [sys]" : p.Display,
                Foreground = new SolidColorBrush(p.Protected ? Color.FromRgb(145, 150, 165) : Colors.White),
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var barTrack = new Border { Height = 2.2, Margin = new Thickness(0, 2, 10, 0), Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)), CornerRadius = new CornerRadius(1) };
            barTrack.Child = new Border { HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(4, 150 * frac), Background = new SolidColorBrush(barC), CornerRadius = new CornerRadius(1) };
            nameStack.Children.Add(barTrack);
            SetColumn(nameStack, 1); g.Children.Add(nameStack);

            string valStr = _sort == SortMode.Ram ? FmtBytes(p.WorkingSet) : (_sort == SortMode.Cpu ? $"{p.CpuPct:F1}%" : FmtSpeed(p.DiskBps));
            Color vc = Color.FromRgb(200, 206, 220);
            if (_sort == SortMode.Ram && p.WorkingSet >= 500L * 1048576) vc = ColOrange;
            if (_sort == SortMode.Ram && p.WorkingSet >= 1024L * 1048576) vc = ColRed;
            var valTb = new TextBlock { Text = valStr, Foreground = new SolidColorBrush(vc), FontSize = 11, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            SetColumn(valTb, 2); g.Children.Add(valTb);

            row.Child = g;
            int pid = p.Pid;
            row.MouseLeftButtonUp += (_, _) =>
            {
                if (!_checkedPids.Add(pid)) _checkedPids.Remove(pid);
                UpdateEndBtn();
                PollAsync();
            };
            _procListPanel.Children.Add(row);
        }
        UpdateEndBtn();
    }

    private void UpdateEndBtn()
    {
        int n = _checkedPids.Count;
        _endTaskLabel.Text = n > 0 ? $"End Task ({n})" : "End Task";
        _endTaskBtn.Opacity = n > 0 ? 1.0 : 0.4;
        _endTaskBtn.Background = new SolidColorBrush(n > 0 ? Color.FromRgb(235, 68, 62) : Color.FromArgb(40, 255, 94, 87));
    }

    private void EndChecked()
    {
        if (_checkedPids.Count == 0) return;
        int killed = 0, skipped = 0; double freed = 0;
        int myPid = Environment.ProcessId;
        foreach (int pid in _checkedPids.ToList())
        {
            if (pid <= 4 || pid == myPid) { skipped++; continue; }
            try
            {
                using var p = Process.GetProcessById(pid);
                if (ProtectedNames.Contains(p.ProcessName)) { skipped++; continue; }
                long ws = 0; try { ws = p.WorkingSet64; } catch { }
                p.Kill();
                killed++; freed += ws / 1048576.0;
            }
            catch { }
        }
        _checkedPids.Clear();
        UpdateEndBtn();
        SetStatus(killed > 0 ? $"Ended {killed} task(s) · freed ~{freed:F0} MB" : (skipped > 0 ? "Protected system process skipped" : "Could not end task"), killed > 0 ? ColGreen : ColOrange);
        PollAsync();
    }

    private void RunRamBoost()
    {
        SetStatus("Trimming memory working sets...", ColCyan);
        Task.Run(() =>
        {
            var m1 = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            double before = GlobalMemoryStatusEx(m1) ? (m1.ullTotalPhys - m1.ullAvailPhys) / 1073741824.0 : 0;
            int trimmed = 0, myPid = Environment.ProcessId;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id <= 4 || p.Id == myPid) continue;
                    IntPtr h = OpenProcess(0x1100, false, p.Id);
                    if (h != IntPtr.Zero)
                    {
                        try { if (EmptyWorkingSet(h)) trimmed++; } finally { CloseHandle(h); }
                    }
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
            Thread.Sleep(140);
            var m2 = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            double after = GlobalMemoryStatusEx(m2) ? (m2.ullTotalPhys - m2.ullAvailPhys) / 1073741824.0 : before;
            double freedMb = Math.Max(0, (before - after) * 1024.0);
            Dispatcher.BeginInvoke(() =>
            {
                SetStatus(freedMb >= 1 ? $"Freed {freedMb:F0} MB RAM · {trimmed} apps trimmed" : $"Trimmed {trimmed} apps ({after:F1} GB in use)", ColGreen);
                PollAsync();
            });
        });
    }

    private void ToggleTurbo()
    {
        Task.Run(() =>
        {
            string[] svcs = ["SysMain", "WSearch", "Spooler", "Fax", "DiagTrack", "MapsBroker", "WerSvc"];
            if (!_turboOn)
            {
                string cur = RunProc("powercfg", "/getactivescheme");
                var m = Regex.Match(cur, "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
                _savedPowerGuid = m.Success ? m.Value : "381b4222-f694-41f0-9685-ff5bb260df2e";
                RunProc("powercfg", "/setactive 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
                _pausedSvcs.Clear();
                foreach (var s in svcs)
                {
                    try { using var sc = new ServiceController(s); if (sc.Status == ServiceControllerStatus.Running && sc.CanStop) { sc.Stop(); _pausedSvcs.Add(s); } } catch { }
                }
                _turboOn = true;
                Dispatcher.BeginInvoke(() =>
                {
                    _turboBtn.Background = new SolidColorBrush(Color.FromArgb(180, ColGreen.R, ColGreen.G, ColGreen.B));
                    _turboLabel.Text = "Turbo: ON";
                    SetStatus($"Turbo ON · High Perf + {_pausedSvcs.Count} svcs paused", ColGreen);
                });
            }
            else
            {
                if (!string.IsNullOrEmpty(_savedPowerGuid)) RunProc("powercfg", "/setactive " + _savedPowerGuid);
                foreach (var s in _pausedSvcs) { try { using var sc = new ServiceController(s); if (sc.Status == ServiceControllerStatus.Stopped) sc.Start(); } catch { } }
                _pausedSvcs.Clear();
                _turboOn = false;
                Dispatcher.BeginInvoke(() =>
                {
                    _turboBtn.Background = new SolidColorBrush(ColCard);
                    _turboLabel.Text = "Turbo Mode";
                    SetStatus("Turbo OFF · Normal mode restored", ColCyan);
                });
            }
        });
    }

    private void RunQuickClean()
    {
        SetStatus("Cleaning temp files & flushing DNS...", ColCyan);
        Task.Run(() =>
        {
            int count = 0; long bytes = 0;
            try
            {
                foreach (var f in Directory.GetFiles(System.IO.Path.GetTempPath()))
                {
                    try { bytes += new FileInfo(f).Length; File.Delete(f); count++; } catch { }
                }
            }
            catch { }
            RunProc("ipconfig", "/flushdns");
            Dispatcher.BeginInvoke(() => SetStatus($"Cleaned {count} temp files ({FmtBytes(bytes)}) + DNS flushed", ColGreen));
        });
    }

    private void RunScreenshot()
    {
        try { Process.Start(new ProcessStartInfo("ms-screenclip:") { UseShellExecute = true }); }
        catch { SetStatus("Press Win+Shift+S to capture", ColCyan); }
    }

    private void SetStatus(string text, Color c)
    {
        _statusText.Text = text;
        _statusText.Foreground = new SolidColorBrush(c);
    }

    private static string RunProc(string file, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true });
            if (p is null) return "";
            string o = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            return o;
        }
        catch { return ""; }
    }

    private static string FmtBytes(double b) => b >= 1073741824.0 ? $"{b / 1073741824.0:F2} GB" : b >= 1048576.0 ? $"{b / 1048576.0:F1} MB" : $"{b / 1024.0:F0} KB";
    private static string FmtSpeed(double b) => b >= 1048576.0 ? $"{b / 1048576.0:F1} MB/s" : $"{b / 1024.0:F0} KB/s";

    // Crisp WPF Radial Arc Gauge
    private sealed class GaugeWidget : Border
    {
        private readonly Color _color;
        private readonly System.Windows.Shapes.Path _arc;
        private readonly TextBlock _pctTb;
        private readonly TextBlock _subTb;

        public GaugeWidget(string label, Color color, Action onClick)
        {
            _color = color;
            CornerRadius = new CornerRadius(12);
            Padding = new Thickness(4, 6, 4, 6);
            Margin = new Thickness(2, 0, 2, 0);
            BorderThickness = new Thickness(1);
            Cursor = Cursors.Hand;
            MouseLeftButtonUp += (_, _) => onClick();

            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var canvas = new Canvas { Width = 54, Height = 54 };
            canvas.Children.Add(new Ellipse
            {
                Width = 50, Height = 50,
                Stroke = new SolidColorBrush(Color.FromArgb(42, 255, 255, 255)),
                StrokeThickness = 4.5
            });
            Canvas.SetLeft(canvas.Children[0], 2); Canvas.SetTop(canvas.Children[0], 2);

            _arc = new System.Windows.Shapes.Path
            {
                Stroke = new SolidColorBrush(color),
                StrokeThickness = 4.5,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };
            canvas.Children.Add(_arc);

            _pctTb = new TextBlock
            {
                Text = "0%", Foreground = Brushes.White, FontSize = 11.5, FontWeight = FontWeights.Bold,
                Width = 54, TextAlignment = TextAlignment.Center
            };
            Canvas.SetTop(_pctTb, 19);
            canvas.Children.Add(_pctTb);

            stack.Children.Add(canvas);
            stack.Children.Add(new TextBlock { Text = label, Foreground = Brushes.White, FontSize = 10.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0) });
            _subTb = new TextBlock { Text = "--", Foreground = new SolidColorBrush(Color.FromRgb(145, 150, 165)), FontSize = 9.5, HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(_subTb);
            Child = stack;
        }

        public void SetSelected(bool sel)
        {
            Background = new SolidColorBrush(sel ? Color.FromArgb(42, _color.R, _color.G, _color.B) : Color.FromArgb(14, 255, 255, 255));
            BorderBrush = new SolidColorBrush(sel ? _color : Color.FromArgb(26, 255, 255, 255));
        }

        public void Update(float pct, string sub)
        {
            _pctTb.Text = $"{pct:F0}%";
            _subTb.Text = sub;
            double angle = Math.Clamp(pct, 0.5, 99.8) * 3.6;
            double rad = (angle - 90.0) * Math.PI / 180.0;
            double cx = 27, cy = 27, r = 25;
            var start = new Point(cx, cy - r);
            var end = new Point(cx + r * Math.Cos(rad), cy + r * Math.Sin(rad));
            var fig = new PathFigure { StartPoint = start };
            fig.Segments.Add(new ArcSegment(end, new Size(r, r), 0, angle > 180, SweepDirection.Clockwise, true));
            var geo = new PathGeometry();
            geo.Figures.Add(fig);
            _arc.Data = geo;
        }
    }

    private sealed class UniformGridLike : Grid
    {
        private int _col;
        public UniformGridLike(int cols) { for (int i = 0; i < cols; i++) ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); }
        public void Add(UIElement e) { SetColumn(e, _col++); Children.Add(e); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private class MEMORYSTATUSEX { public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual; }
    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS { public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount; }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX b);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint a, bool i, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetProcessIoCounters(IntPtr h, out IO_COUNTERS io);
    [DllImport("psapi.dll", SetLastError = true)] private static extern bool EmptyWorkingSet(IntPtr h);

    private static bool TryGetIo(int pid, out ulong total)
    {
        total = 0;
        try
        {
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return false;
            try { if (GetProcessIoCounters(h, out var io)) { total = io.ReadTransferCount + io.WriteTransferCount; return true; } }
            finally { CloseHandle(h); }
        }
        catch { }
        return false;
    }
}
