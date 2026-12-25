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
        int RelativePower, int CpuFan, DriveReading[] Disks);
    sealed record ThermalPoint(DateTime Time, int Cpu, int Gpu, int Disk);
    Task<HardwareReading>? sensorProbe;
    long lastProbeStart;
    bool lastProbeHasDisks;

    // Numeric protocol only. No device identifiers, executable names or
    // intermediate files. The native helper exits before starting the monitor.
    static async Task<HardwareReading> ReadHardware(bool includeDisks)
    {
        var info = new ProcessStartInfo(System.IO.Path.Combine(InstallDir, "Xi.exe"), includeDisks ? "--sensor-query" : "--sensor-live")
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true,
            WorkingDirectory = InstallDir
        };
        using var child = Process.Start(info) ?? throw new InvalidOperationException();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            var output = child.StandardOutput.ReadToEndAsync(timeout.Token);
            await child.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            string[] lines = (await output.ConfigureAwait(false)).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (child.ExitCode != 0 || lines.Length == 0 || !lines[0].StartsWith("XI2 ", StringComparison.Ordinal))
                throw new InvalidDataException();
            static int[] Fields(string s, int count)
            {
                var parts = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != count) throw new InvalidDataException();
                return Array.ConvertAll(parts, x => int.Parse(x, CultureInfo.InvariantCulture));
            }
            var v = Fields(lines[0][4..], 14);
            if (v[13] is < 0 or > 16 || lines.Length != v[13] + 1) throw new InvalidDataException();
            var disks = new DriveReading[v[13]];
            for (int i = 0; i < disks.Length; i++)
            {
                var d = Fields(lines[i + 1], 5);
                disks[i] = new(d[0], d[1] == 1, d[2], d[3], d[4]);
            }
            return new(DateTime.Now, v[0], v[1], v[2], v[3], v[4], v[5], v[6],
                v[7], v[8], v[9], v[10], v[11], v[12], disks);
        }
        catch (OperationCanceledException)
        {
            try { if (!child.HasExited) child.Kill(); }
            catch (Exception) { }
            throw;
        }
    }

    Task<HardwareReading> ProbeHardware(bool refresh, bool disk)
    {
        long now = Environment.TickCount64;
        if (sensorProbe == null || (disk && !lastProbeHasDisks) || (sensorProbe.IsCompleted &&
            (refresh || !sensorProbe.IsCompletedSuccessfully || now - lastProbeStart >= 15000)))
        {
            lastProbeStart = now;
            lastProbeHasDisks = disk;
            sensorProbe = Task.Run(() => ReadHardware(disk));
        }
        return sensorProbe;
    }

    UIElement SensorSettings() => Panel("硬件温度",
        Switch("记录温度峰值", "SensorHistory"), Switch("高温提醒", "ThermalAlert"),
        Select("提醒阈值", "ThermalLimit", 85, ["65°C", "70°C", "75°C", "80°C", "85°C", "90°C", "95°C"], [65, 70, 75, 80, 85, 90, 95]),
        SensorNote("只记录设备实际报告的 CPU、GPU 和磁盘温度。达到阈值时提醒，15 分钟内不重复。省电模式和电池供电会降低采样频率。"));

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
        var play = new Button { Content = "开始实时", Padding = once.Padding };
        actions.Children.Add(once);
        if (!disk) actions.Children.Add(play);
        var title = Row(Icon(disk ? "\uEDA2" : "\uE9D9", 17, Accent), Text(disk ? "磁盘传感器" : "硬件传感器", 16, true));
        if (tiny) { shell.Children.Add(title); shell.Children.Add(actions); }
        else shell.Children.Add(Pair(title, actions));
        var status = SensorNote(disk ? "按需读取本机固定磁盘的温度与健康信息。" : "单次采样或开始实时查看，离开页面后停止实时采样。");
        shell.Children.Add(status);
        var body = Col(12);
        shell.Children.Add(body);
        var history = Col(10);
        if (!disk) shell.Children.Add(history);

        var samples = new List<HardwareReading>(36);
        bool live = false, loading = false, removed = false;
        int session = 0;
        var timer = new DispatcherTimer();
        bool Current() => !removed && !closed && !moving && token == version;
        void Stop()
        {
            timer.Stop();
            ++session;
            live = false;
            play.IsEnabled = !loading;
            play.Content = "开始实时";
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
                var value = await ProbeHardware(refresh, disk);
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
                if (Current()) { once.IsEnabled = !live; play.IsEnabled = true; }
            }
        }
        async void RefreshOnce(object sender, RoutedEventArgs args) => await Read(true);
        async void ToggleLive(object sender, RoutedEventArgs args)
        {
            if (live)
            {
                Stop();
                status.Text = samples.Count > 0 ? $"已暂停  ·  最后更新于 {samples[^1].Time:HH:mm:ss}" : "已停止实时采样";
                return;
            }
            samples.Clear();
            live = true;
            play.Content = "停止实时";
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
            if (!Current()) { timer.Stop(); return; }
            if (!win.AppWindow.IsVisible ||
                win.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized }) return;
            await Read(true);
        }
        void Unload(object sender, RoutedEventArgs args)
        {
            removed = true;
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
        if (!disk) LoadThermalHistory(history, token);
        if ((!disk || lastProbeHasDisks) && sensorProbe?.IsCompletedSuccessfully == true && Environment.TickCount64 - lastProbeStart < 15000)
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
        var note = "GPU 负载取主显卡最忙的引擎，功耗比例由驱动报告。";
        if (h.CpuTemp < 0 || h.CpuWatts < 0 || h.GpuWatts < 0 || h.CpuFan < 0 || h.GpuFan < 0)
            note += "未提供的项目显示“—”。若已使用 HWiNFO，可开启共享内存补充读数。";
        body.Children.Add(SensorNote(note));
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
        host.Children.Add(SensorNote("额定寿命用量来自 NVMe SMART，可超过 100%。无严重警告不代表磁盘不会故障。未提供读数时，请检查设备及存储驱动是否支持。"));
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
                host.Children.Add(SensorNote("各时段显示记录到的最高温度。磁盘取本机固定磁盘中的最高值，缺失读数留空。"));
                return;
            }
            host.Children.Add(Text("历史温度峰值", 14, true));
            host.Children.Add(SensorNote(Opt("SensorHistory") == 0
                ? "在设置中开启“记录温度峰值”后，可按日、周、月或年回看变化。"
                : "此时段暂无可用温度。后台按分钟保存，稍后刷新即可查看。"));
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
