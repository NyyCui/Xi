using System.Diagnostics;
using System.Globalization;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace Xi;

public partial class App
{
    sealed record DriveReading(int Number, bool Nvme, int Temperature, int Used, int Warning);
    sealed record HardwareReading(DateTime Time, int Cpu, int Frequency, int CpuTemp, int CpuWatts,
        int Gpu, int GpuTemp, int GpuWatts, int GpuFan, int Dedicated, int Capacity, int Shared,
        int RelativePower, int CpuFan, DriveReading[] Disks, int CpuSource, int SensorStatus);
    sealed record ThermalPoint(DateTime Time, int Cpu, int Gpu, int Disk);
    Task<HardwareReading>? sensorProbe;
    long lastProbeStart;
    bool lastProbeHasDisks;

    int lastProbeMode;
    int CpuProbeMode => Opt("EnhancedTemp") == 0 || Opt("TempSource") == 1 ? 0 : Opt("TempSource") == 2 ? 2 : 1;

    // A single outstanding request per pipe. Live sessions reuse the worker.
    // Closing the input ends its blocking read, including on a parent crash.
    sealed class SensorSession : IDisposable
    {
        Process? child;
        readonly CancellationTokenSource lifetime = new();
        public void Dispose()
        {
            lifetime.Cancel();
            lock (lifetime)
            {
                var p = child;
                child = null;
                if (p == null) return;
                _ = Task.Run(async () =>
                {
                    using (p)
                    {
                        try
                        {
                            p.StandardInput.Close();
                            using var grace = new CancellationTokenSource(1500);
                            await p.WaitForExitAsync(grace.Token);
                        }
                        catch { try { if (!p.HasExited) p.Kill(); } catch { } }
                    }
                });
            }
        }
        public async Task<HardwareReading> Read(bool disk, int mode)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            var token = timeout.Token;
            Process p;
            lock (lifetime)
            {
                token.ThrowIfCancellationRequested();
                p = child ??= Process.Start(new ProcessStartInfo(System.IO.Path.Combine(InstallDir, "Xi.exe"), "--sensor-stream")
                {
                    CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true,
                    RedirectStandardInput = true, WorkingDirectory = InstallDir
                }) ?? throw new InvalidOperationException();
            }
            // Windows anonymous pipe reads may still be blocked after cancellation.
            // Break a wedged driver call even if StreamReader cannot cancel it.
            using var interrupt = token.Register(() =>
            {
                try { if (!p.HasExited) p.Kill(); } catch { }
            });
            await p.StandardInput.BaseStream.WriteAsync(new byte[] { (byte)('0' + mode + (disk ? 3 : 0)) }, token);
            await p.StandardInput.BaseStream.FlushAsync(token);
            async Task<int[]> Fields(int count, string prefix = "")
            {
                var line = await p.StandardOutput.ReadLineAsync(token);
                token.ThrowIfCancellationRequested();
                if (line == null || !line.StartsWith(prefix, StringComparison.Ordinal)) throw new InvalidDataException();
                var parts = line[prefix.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != count) throw new InvalidDataException();
                return Array.ConvertAll(parts, x => int.Parse(x, CultureInfo.InvariantCulture));
            }
            var v = await Fields(16, "XI3 ");
            if (v[13] is < 0 or > 16 || v[14] is < 0 or > 2 || v[15] is < 0 or > 5 ||
                (v[14] == 0 ? v[2] != -1 : v[2] is < 1 or > 135)) throw new InvalidDataException();
            var disks = new DriveReading[v[13]];
            for (int i = 0; i < disks.Length; i++)
            {
                var d = await Fields(5);
                disks[i] = new(d[0], d[1] == 1, d[2], d[3], d[4]);
            }
            return new(DateTime.Now, v[0], v[1], v[2], v[3], v[4], v[5], v[6],
                v[7], v[8], v[9], v[10], v[11], v[12], disks, v[14], v[15]);
        }
    }

    static async Task<HardwareReading> ReadOnce(bool disk, int mode)
    {
        using var session = new SensorSession();
        return await session.Read(disk, mode);
    }
    Task<HardwareReading> ProbeHardware(bool refresh, bool disk, bool trial = false, SensorSession? stream = null)
    {
        if (trial) return Task.Run(() => ReadOnce(false, 2));
        int mode = disk ? 0 : CpuProbeMode;
        long now = Environment.TickCount64;
        if (sensorProbe == null || stream != null || lastProbeMode != mode || disk != lastProbeHasDisks ||
            (sensorProbe.IsCompleted && (refresh || !sensorProbe.IsCompletedSuccessfully || now - lastProbeStart >= 15000)))
        {
            lastProbeStart = now;
            lastProbeMode = mode;
            lastProbeHasDisks = disk;
            sensorProbe = Task.Run(() => stream == null ? ReadOnce(disk, mode) : stream.Read(disk, mode));
        }
        return sensorProbe;
    }

    UIElement SensorSettings()
    {
        var alert = WithOption("高温提醒","ThermalAlert",()=>Select("提醒阈值", "ThermalLimit", 85,
            ["65°C", "70°C", "75°C", "80°C", "85°C", "90°C", "95°C"], [65, 70, 75, 80, 85, 90, 95]));
        ToolTipService.SetToolTip(alert,"CPU、GPU 或磁盘达到阈值时提醒，间隔 15 分钟。");
        return Panel("",SettingTitle("\uEA8F","温度记录与提醒"),Switch("记录温度峰值", "SensorHistory"), alert);
    }

    TextBlock SensorNote(string value)
    {
        var note = Text(value, 12, false, Sub);
        note.TextWrapping = TextWrapping.Wrap;
        note.TextTrimming = TextTrimming.None;
        return note;
    }
    static string SensorValueText(int value, string unit) => value < 0 ? "—" : value.ToString("N0") + unit;
    static string Temp(int value) => SensorValueText(value, "°C");
    static string MemorySize(int mb) => mb < 0 ? "—" : mb >= 1024 ? $"{mb / 1024d:N2} GiB" : $"{mb:N0} MiB";

    UIElement SensorPanel() => SensorSection(false);
    UIElement DiskSensorPanel() => SensorSection(true);
    UIElement SensorSection(bool disk)
    {
        int token = version;
        var shell = Col(12);
        var actions = Row();
        var once = new Button { Content = "读取一次", Padding = new Thickness(12, 6, 12, 6) };
        var play = new Button { Content = "连续采样", Padding = once.Padding };
        actions.Children.Add(once);
        if (!disk) actions.Children.Add(play);
        var title = Row(Icon(disk ? "\uEDA2" : "\uE9D9", 17, Accent), Text(disk ? "磁盘传感器" : "硬件传感器", 16, true));
        if (tiny) { shell.Children.Add(title); shell.Children.Add(actions); }
        else shell.Children.Add(Pair(title, actions));
        var status = SensorNote(disk ? "温度与健康状态" : "温度、频率与功耗");
        shell.Children.Add(status);
        var body = Col(12);
        shell.Children.Add(body);

        var samples = new List<HardwareReading>(36);
        bool live = false, loading = false, removed = false, chartPaused = false;
        var dashboard = disk ? null : liveView;
        SensorSession? stream = null;
        int session = 0;
        var timer = new DispatcherTimer();
        bool Current() => !removed && !closed && !moving && token == version;
        void Stop()
        {
            timer.Stop();
            stream?.Dispose();
            stream = null;
            ++session;
            live = false;
            play.IsEnabled = !chartPaused && !loading;
            play.Content = "连续采样";
            once.IsEnabled = !loading;
        }
        async Task Read(bool refresh)
        {
            if (!Current() || loading) return;
            int request = session;
            loading = true;
            play.IsEnabled = live;
            once.IsEnabled = false;
            if (body.Children.Count == 0) status.Text = "正在读取硬件传感器…";
            try
            {
                var value = await ProbeHardware(refresh, disk, stream: live ? stream ??= new() : null);
                if (!Current() || request != session) return;
                if (samples.Count > 0 && (value.Time - samples[^1].Time).TotalSeconds > 45) samples.Clear();
                if (samples.Count == 36) samples.RemoveAt(0);
                samples.Add(value);
                body.Children.Clear();
                if (disk) DisplayDiskHealth(body, value);
                else DisplayHardware(body, value, samples, live);
                status.Text = $"更新于 {value.Time:HH:mm:ss}  ·  " +
                    (live ? $"每 {timer.Interval.TotalSeconds:0} 秒采样，离开页面后停止" : "单次快照");
            }
            catch (Exception)
            {
                if (!Current() || request != session) return;
                Stop();
                status.Text = body.Children.Count == 0 ? "读取失败。请确认汐的程序文件完整，稍后重试。" :
                    "本次读取失败，仍显示上次结果。";
            }
            finally
            {
                loading = false;
                if (Current()) { once.IsEnabled = !live; play.IsEnabled = !chartPaused || live; }
            }
        }
        async void RefreshOnce(object sender, RoutedEventArgs args) => await Read(true);
        async void ToggleLive(object sender, RoutedEventArgs args)
        {
            if (live)
            {
                Stop();
                status.Text = samples.Count > 0 ? $"已暂停  ·  最后更新于 {samples[^1].Time:HH:mm:ss}" : "已停止采样";
                return;
            }
            samples.Clear();
            live = true;
            play.Content = "停止采样";
            once.IsEnabled = false;
            bool slow = Opt("Low") != 0;
            try { slow |= Windows.System.Power.PowerManager.PowerSupplyStatus == Windows.System.Power.PowerSupplyStatus.NotPresent; }
            catch (Exception) { slow = true; }
            timer.Interval = TimeSpan.FromSeconds(slow ? 15 : 5);
            timer.Start();
            await Read(true);
        }
        async void OnTick(object? sender, object args)
        {
            if (!Current() || chartPaused || !live) { timer.Stop(); return; }
            if (!win.AppWindow.IsVisible ||
                win.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized })
            {
                if (!loading) { stream?.Dispose(); stream = null; }
                return;
            }
            await Read(true);
        }
        void PauseSensors(bool pause)
        {
            chartPaused = pause;
            if (live)
            {
                if (pause)
                {
                    ++session;
                    timer.Stop();
                    stream?.Dispose();
                    stream = null;
                    status.Text = "连续采样已随实时监控暂停";
                }
                else
                {
                    timer.Start();
                    _ = Read(true);
                }
            }
            play.IsEnabled = live || (!pause && !loading);
        }
        if (dashboard != null) dashboard.PauseChanged += PauseSensors;
        void Unload(object sender, RoutedEventArgs args)
        {
            if (dashboard != null) dashboard.PauseChanged -= PauseSensors;
            removed = true;
            stream?.Dispose();
            timer.Stop();
            timer.Tick -= OnTick;
            once.Click -= RefreshOnce;
            play.Click -= ToggleLive;
            shell.Unloaded -= Unload;
        }
        once.Click += RefreshOnce;
        play.Click += ToggleLive;
        timer.Tick += OnTick;
        shell.Unloaded += Unload;
        if (disk == lastProbeHasDisks && (disk || lastProbeMode == CpuProbeMode) && sensorProbe?.IsCompletedSuccessfully == true && Environment.TickCount64 - lastProbeStart < 15000)
            _ = Read(false);
        return Panel("", shell);
    }

    UIElement HardwareCard(string title, int load, int temp, string color, params UIElement[] facts)
    {
        var column = Col(9);
        column.Children.Add(Pair(Text(title, 14, true), Text("温度  " + Temp(temp), 14, true, temp < 0 ? Sub : color)));
        column.Children.Add(Pair(Text(SensorValueText(load, "%"), 25, true), Text("当前负载", 12, false, Sub)));
        column.Children.Add(Meter(Math.Clamp(load / 100d, 0, 1), color, 5));
        foreach (var fact in facts) column.Children.Add(fact);
        return new Border
        {
            CornerRadius = new CornerRadius(9), Padding = new Thickness(14, 12, 14, 14),
            Background = Brush(Dark ? "1F2838" : "F4F7FC"), Child = column
        };
    }
    void DisplayHardware(StackPanel body, HardwareReading h, List<HardwareReading> samples, bool live)
    {
        var cpu = HardwareCard("CPU", h.Cpu, h.CpuTemp, Dark ? "77B9FF" : "236FCB",
            Kv("当前频率", SensorValueText(h.Frequency, " MHz")), Kv("封装功耗", SensorValueText(h.CpuWatts, " W")), Kv("风扇", SensorValueText(h.CpuFan, " RPM")));
        string vram = MemorySize(h.Dedicated);
        if (h.Dedicated >= 0 && h.Capacity > 0) vram += " / " + MemorySize(h.Capacity);
        var gpu = HardwareCard("GPU", h.Gpu, h.GpuTemp, Dark ? "55DAC5" : "088274",
            Kv("专用显存", vram), Kv("共享显存", MemorySize(h.Shared)),
            h.GpuWatts < 0 && h.RelativePower >= 0 ? Kv("功耗比例", $"{h.RelativePower / 10d:F1}%") : Kv("功耗", SensorValueText(h.GpuWatts, " W")),
            Kv("风扇", SensorValueText(h.GpuFan, " RPM")));
        body.Children.Add(Columns([cpu, gpu], 2));
        if (live || samples.Count > 1)
        {
            var load = samples.Select(x => new ThermalPoint(x.Time, x.Cpu, x.Gpu, -1)).ToArray();
            var temperature = samples.Select(x => new ThermalPoint(x.Time, x.CpuTemp, x.GpuTemp, -1)).ToArray();
            var plots = new List<UIElement> { SensorPlot("实时负载", load, false, true) };
            if (temperature.Any(p => p.Cpu >= 0 || p.Gpu >= 0)) plots.Add(SensorPlot("实时温度", temperature, true, true));
            body.Children.Add(Columns(plots.ToArray(), 2));
        }
        ToolTipService.SetToolTip(gpu,"GPU 负载取主显卡最忙的引擎。");
        string origin = h.CpuSource switch { 1 => "HWiNFO", 2 => "AMD ADL", _ => "暂无读数" };
        ToolTipService.SetToolTip(cpu,"CPU 温度来源  ·  " + origin);
    }
    void DisplayDiskHealth(StackPanel host, HardwareReading h)
    {
        if (h.Disks.Length == 0) { host.Children.Add(SensorNote("当前驱动未提供可读取的本机固定磁盘。")); return; }
        var cards = h.Disks.Select(d =>
        {
            var box = Col(8);
            string title = $"磁盘 {d.Number}" + (d.Nvme ? "  ·  NVMe" : "");
            box.Children.Add(Pair(Text(title, 14, true), Text(Temp(d.Temperature), 19, true, Accent)));
            box.Children.Add(Kv("SMART 状态", d.Warning < 0 ? "未提供" : d.Warning == 0 ? "无严重警告" : "有严重警告"));
            if (d.Used >= 0)
            {
                box.Children.Add(Kv("额定寿命用量", SensorValueText(d.Used, "%")));
                box.Children.Add(Meter(Math.Min(1, d.Used / 100d), d.Used < 90 ? colors[2] : colors[3], 5));
            }
            return (UIElement)box;
        }).ToArray();
        host.Children.Add(Columns(cards, 2));
        ToolTipService.SetToolTip(host,"额定寿命用量来自 NVMe SMART，可超过 100%。");
    }

    static ThermalPoint[] ReadThermalHistory(string folder, DateTime since, DateTime until, int span)
    {
        using var reader = OpenReader(folder);
        using var cmd = reader.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='thermal'";
        if (cmd.ExecuteScalar() == null) return [];
        cmd.CommandText = "SELECT max(cpu),max(gpu),max(disk) FROM thermal WHERE t >= $lo AND t < $hi";
        var low = cmd.Parameters.AddWithValue("$lo", 0L);
        var high = cmd.Parameters.AddWithValue("$hi", 0L);
        cmd.Prepare();
        var zone = TimeZoneInfo.Local;
        long Boundary(DateTime d) => zone.IsAmbiguousTime(d)
            ? new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Unspecified),
                zone.GetAmbiguousTimeOffsets(d).Max()).ToUnixTimeSeconds()
            : new DateTimeOffset(d).ToUnixTimeSeconds();
        var points = new List<ThermalPoint>();
        long start = Boundary(since);
        for (var date = since; date < until;)
        {
            DateTime next = span switch { 0 => date.AddHours(1), 3 => date.AddMonths(1), _ => date.AddDays(1) };
            long finish = Boundary(next);
            int a = -1, b = -1, c = -1;
            if (finish > start)
            {
                low.Value = start;
                high.Value = finish;
                using var row = cmd.ExecuteReader();
                if (row.Read())
                {
                    int Value(int i) => row.IsDBNull(i) ? -1 : row.GetInt32(i);
                    a = Value(0); b = Value(1); c = Value(2);
                }
                start = finish;
            }
            points.Add(new(date, a, b, c));
            date = next;
        }
        return points.ToArray();
    }
    async void LoadThermalHistory(StackPanel host, int token)
    {
        var folder = dir;
        var since = start;
        var until = end;
        int span = period;
        try
        {
            var points = await Task.Run(() => ReadThermalHistory(folder, since, until, span));
            if (closed || moving || version != token) return;
            if (points.Any(p => p.Cpu >= 0 || p.Gpu >= 0 || p.Disk >= 0))
            {
                host.Children.Add(SensorPlot("历史温度峰值", points, true, false));
                ToolTipService.SetToolTip(host,"磁盘温度取固定磁盘中的最高值。");
                return;
            }
            host.Children.Add(Text("历史温度峰值", 14, true));
            host.Children.Add(SensorNote(Opt("SensorHistory") == 0
                ? "开启「记录温度峰值」即可查看历史。"
                : "此时段暂无温度记录。"));
        }
        catch (Exception)
        {
            if (!closed && !moving && version == token) host.Children.Add(SensorNote("温度历史暂时无法读取，请稍后刷新。"));
        }
    }

    UIElement SensorPlot(string title, ThermalPoint[] points, bool degrees, bool live)
    {
        var panel = Col(7);
        if (live) title += "  ·  本段峰值";
        string[] inks = Dark ? ["79B7FF", "54D7C0", "FBB86A"] : ["2874D5", "00816D", "AA6000"];
        string[] names = ["CPU", "GPU", "磁盘"];
        int[][] values = [points.Select(x => x.Cpu).ToArray(), points.Select(x => x.Gpu).ToArray(),
                          points.Select(x => x.Disk).ToArray()];
        string unit = degrees ? "°C" : "%";
        int high = Math.Max(100, (values.Max(a => a.Max()) + 9) / 10 * 10);
        var keys = Row();
        for (int j = 0; j < values.Length; j++)
        {
            int peak = values[j].Max();
            if (peak >= 0) keys.Children.Add(Text($"● {names[j]} {peak}{unit}", 12, true, inks[j]));
        }
        if (tiny || live)
        {
            panel.Children.Add(Text(title, 14, true));
            panel.Children.Add(keys);
        }
        else panel.Children.Add(Pair(Text(title, 14, true), keys));

        var frame = new Grid { Height = live ? 92 : 132, ColumnSpacing = 10 };
        frame.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        frame.ColumnDefinitions.Add(new());
        var area = new Grid();
        var labels = new Grid();
        Grid.SetColumn(area, 1);
        frame.Children.Add(labels); frame.Children.Add(area);
        foreach (var align in new[] { VerticalAlignment.Top, VerticalAlignment.Center, VerticalAlignment.Bottom })
        {
            int y = align == VerticalAlignment.Top ? high : align == VerticalAlignment.Bottom ? 0 : high / 2;
            var label = Text(y + unit, 11, false, Sub);
            label.VerticalAlignment = align;
            label.HorizontalAlignment = HorizontalAlignment.Right;
            labels.Children.Add(label);
            area.Children.Add(new Border { Height = 1, VerticalAlignment = align, Margin = new Thickness(0, 7, 0, 7),
                                           Background = Brush(Dark ? "3C485E" : "E4EBF5") });
        }
        int count = points.Length;
        var drawing = new Canvas { IsHitTestVisible = false };
        area.Children.Add(drawing);
        drawing.SizeChanged += (sender, e) =>
        {
            var canvas = (Canvas)sender;
            canvas.Children.Clear();
            double width = e.NewSize.Width;
            double height = e.NewSize.Height;
            if (width <= 0 || height < 18) return;
            double step = live && count > 1 ? (width - 8) / (count - 1) : width / count;
            for (int k = 0; k < values.Length; ++k)
            {
                var ink = Brush(inks[k]);
                var line = new PathGeometry();
                PathFigure? run = null;
                for (int i = 0; i < count; i++)
                {
                    int value = values[k][i];
                    if (value < 0) { run = null; continue; }
                    double x = live && count > 1 ? 4 + i * step : (i + .5) * step;
                    var p = new Point(x, 7 + (height - 14) * (1 - value / (double)high));
                    if (run == null)
                    {
                        run = new PathFigure { StartPoint = p };
                        line.Figures.Add(run);
                    }
                    else run.Segments.Add(new LineSegment { Point = p });
                    if (!live || i == count - 1 || (run.Segments.Count == 0 && values[k][i + 1] < 0))
                    {
                        var dot = new Ellipse { Width = 6, Height = 6, Fill = ink };
                        Canvas.SetTop(dot, p.Y - 3); Canvas.SetLeft(dot, p.X - 3);
                        canvas.Children.Add(dot);
                    }
                }
                if (line.Figures.Count > 0)
                    canvas.Children.Add(new Microsoft.UI.Xaml.Shapes.Path { Stroke = ink, Data = line,
                        StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, StrokeEndLineCap = PenLineCap.Round });
            }
        };
        string Caption(DateTime d) => d.ToString(live ? "HH:mm:ss" : period switch { 0 => "HH:mm", 3 => "M 月", _ => "M/d" });
        var hits = new Grid();
        for (int i = 0; i < count; i++)
        {
            double fraction = live && count > 1 && (i == 0 || i == count - 1) ? .5 : 1;
            hits.ColumnDefinitions.Add(new() { Width = new GridLength(fraction, GridUnitType.Star) });
            var hit = new Border { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
            var parts = new List<string> { Caption(points[i].Time) };
            for (int j = 0; j < values.Length; ++j)
                if (values[j][i] >= 0) parts.Add($"{names[j]} {values[j][i]}{unit}");
            if (parts.Count == 1) parts.Add("无记录");
            ToolTipService.SetToolTip(hit, string.Join("  ·  ", parts));
            Grid.SetColumn(hit, i);
            hits.Children.Add(hit);
        }
        area.Children.Add(hits);
        panel.Children.Add(frame);
        panel.Children.Add(Pair(Text(Caption(points[0].Time), 11, false, Sub),
            Text(count == 1 ? "等待下次采样" : Caption(points[^1].Time), 11, false, Sub)));
        return panel;
    }
}
