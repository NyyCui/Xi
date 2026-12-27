using System.Diagnostics;
using System.Globalization;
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
        int RelativePower, int CpuFan, DriveReading[] Disks, int CpuSource, int SensorStatus, int GpuSource, int GpuVendor);
    sealed record ThermalPoint(DateTime Time, int Cpu, int Gpu, int Disk);
    Task<HardwareReading>? sensorProbe;
    long lastProbeStart;
    bool lastProbeHasDisks, lastProbeWasStream;

    int lastProbeMode;
    // Keep preferences, pipe requests and returned source IDs distinct.
    // The old panel stored its opt-out separately from the source selection.
    int CpuPreference
    {
        get
        {
            int source = Opt("CpuTempSource", -1);
            if (source >= 0) return source;
            source = Opt("TempSource");
            return (source is 0 or 2) && Opt("EnhancedTemp", 1) == 0 ? 7 : source;
        }
    }
    static int ProbeMode(int source, bool amd) => source switch
    {
        1 => 0, 2 when amd => 2, >= 3 and <= 7 => source, _ => 1
    };
    int CpuProbeMode => ProbeMode(CpuPreference, ProcessorVendor() == "AMD");
    static bool ValidSensors(int[] values, int mode)
    {
        if (values.Length != 18 || values[13] is < 0 or > 16 || values[15] is < 0 or > 5 ||
            values[16] is < 0 or > 4 || values[17] is < 0 or > 65535 ||
            (values[16] == 0 ? values[5] != -1 : values[5] is < 1 or > 135)) return false;
        int source = values[14];
        if (source == 0) return values[2] == -1 && values[15] != 1;
        if (values[2] is < 1 or > 135 || values[15] != 1 || source is < 1 or > 8) return false;
        return mode switch
        {
            0 => source == 1, 1 => true, 7 => source is 1 or (>= 3 and <= 6),
            >= 2 and <= 6 => source == mode, _ => false
        };
    }

    // A single outstanding request per pipe. Live sessions reuse the worker.
    // Closing the input ends its blocking read, including on a parent crash.
    sealed class SensorSession : IDisposable
    {
        Process? child;
        readonly CancellationTokenSource lifetime = new();
        int disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            // Mark cancellation immediately, but never wait for process launch,
            // pipe callbacks or shutdown on the window thread.
            var canceled = lifetime.CancelAsync();
            _ = Task.Run(async () =>
            {
                await canceled;
                Process? p;
                lock (lifetime)
                {
                    p = child;
                    child = null;
                }
                lifetime.Dispose();
                if (p == null) return;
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
        public async Task<HardwareReading> Read(bool disk, int mode, bool manual = false, bool temperaturesOnly = false)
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
            if (mode is < 0 or > 7) throw new ArgumentOutOfRangeException(nameof(mode));
            int command = disk ? 'D' : (temperaturesOnly ? 'k' : manual ? 'P' : '0') + mode;
            await p.StandardInput.BaseStream.WriteAsync(new byte[] { (byte)command }, token);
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
            var v = await Fields(18, "XI4 ");
            if (!ValidSensors(v, disk ? 8 : mode)) throw new InvalidDataException();
            var disks = new DriveReading[v[13]];
            for (int i = 0; i < disks.Length; i++)
            {
                var d = await Fields(5);
                disks[i] = new(d[0], d[1] == 1, d[2], d[3], d[4]);
            }
            return new(DateTime.Now, v[0], v[1], v[2], v[3], v[4], v[5], v[6],
                v[7], v[8], v[9], v[10], v[11], v[12], disks, v[14], v[15], v[16], v[17]);
        }
    }

    static async Task<HardwareReading> ReadOnce(bool disk, int mode, bool temperaturesOnly = false)
    {
        using var session = new SensorSession();
        return await session.Read(disk, mode, manual: !disk && !temperaturesOnly, temperaturesOnly: temperaturesOnly);
    }
    Task<HardwareReading> ProbeHardware(bool refresh, bool disk, SensorSession? stream = null)
    {
        int mode = disk ? 0 : CpuProbeMode;
        long now = Environment.TickCount64;
        if (sensorProbe == null || stream != null || lastProbeMode != mode || disk != lastProbeHasDisks ||
            (lastProbeWasStream && !sensorProbe.IsCompleted) ||
            (sensorProbe.IsCompleted && (refresh || !sensorProbe.IsCompletedSuccessfully || now - lastProbeStart >= 15000)))
        {
            lastProbeStart = now;
            lastProbeMode = mode;
            lastProbeHasDisks = disk;
            lastProbeWasStream = stream != null;
            sensorProbe = Task.Run(() => stream == null ? ReadOnce(disk, mode) : stream.Read(disk, mode));
        }
        return sensorProbe;
    }

    UIElement SensorSettings()
    {
        var alert = WithOption(Loc.T("高温提醒"),"ThermalAlert",()=>Select(Loc.T("提醒阈值"), "ThermalLimit", 85,
            ["65°C", "70°C", "75°C", "80°C", "85°C", "90°C", "95°C"], [65, 70, 75, 80, 85, 90, 95]));
        ToolTipService.SetToolTip(alert,Loc.T("CPU、GPU 或磁盘达到阈值时提醒，间隔 15 分钟。"));
        return Panel("",SettingTitle("\uEA8F",Loc.T("温度记录与提醒")),Switch(Loc.T("记录温度峰值"), "SensorHistory"), alert);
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
        var once = new Button { Content = Loc.T("读取一次"), Padding = new Thickness(12, 6, 12, 6) };
        var play = new Button { Content = Loc.T("连续采样"), Padding = once.Padding };
        actions.Children.Add(once);
        if (!disk) actions.Children.Add(play);
        var title = Row(Icon(disk ? "\uEDA2" : "\uE9D9", 17, Accent), Text(disk ? Loc.T("磁盘传感器") : Loc.T("硬件传感器"), 16, true));
        if (tiny) { shell.Children.Add(title); shell.Children.Add(actions); }
        else shell.Children.Add(Pair(title, actions));
        var status = SensorNote(disk ? Loc.T("温度与健康状态") : Loc.T("温度、频率与功耗"));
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
            play.Content = Loc.T("连续采样");
            once.IsEnabled = !loading;
        }
        async Task Read(bool refresh)
        {
            if (!Current() || loading) return;
            int request = session;
            loading = true;
            play.IsEnabled = live;
            once.IsEnabled = false;
            if (body.Children.Count == 0) status.Text = Loc.T("正在读取硬件传感器…");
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
                status.Text = (Loc.English ? $"Updated {value.Time:HH:mm:ss}  ·  " : $"更新于 {value.Time:HH:mm:ss}  ·  ") +
                    (live ? (Loc.English ? $"Every {timer.Interval.TotalSeconds:0} s while this page is open" : $"每 {timer.Interval.TotalSeconds:0} 秒采样，离开页面后停止") : Loc.T("单次快照"));
            }
            catch (Exception)
            {
                if (!Current() || request != session) return;
                Stop();
                status.Text = body.Children.Count == 0 ? Loc.T("读取失败。请确认汐的程序文件完整，稍后重试。") :
                    Loc.T("本次读取失败，仍显示上次结果。");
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
                status.Text = samples.Count > 0 ? (Loc.English ? $"Paused  ·  Last updated {samples[^1].Time:HH:mm:ss}" : $"已暂停  ·  最后更新于 {samples[^1].Time:HH:mm:ss}") : Loc.T("已停止采样");
                return;
            }
            samples.Clear();
            live = true;
            play.Content = Loc.T("停止采样");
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
            if (!Current() || chartPaused || !live)
            {
                timer.Stop();
                stream?.Dispose();
                stream = null;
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
                    if (Current()) status.Text = Loc.T("连续采样已随实时监控暂停");
                }
                else
                {
                    timer.Start();
                    _ = Read(true);
                }
            }
            if (Current()) play.IsEnabled = live || (!pause && !loading);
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
        column.Children.Add(Pair(Text(title, 14, true), Text(Loc.T("温度  ") + Temp(temp), 14, true, temp < 0 ? Sub : color)));
        column.Children.Add(Pair(Text(SensorValueText(load, "%"), 25, true), Text(Loc.T("当前负载"), 12, false, Sub)));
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
            Kv(Loc.T("当前频率"), SensorValueText(h.Frequency, " MHz")), Kv(Loc.T("封装功耗"), SensorValueText(h.CpuWatts, " W")), Kv(Loc.T("风扇"), SensorValueText(h.CpuFan, " RPM")),
            SensorNote(Loc.T("温度来源") + "  ·  " + CpuOrigin(h.CpuSource)));
        string vram = MemorySize(h.Dedicated);
        if (h.Dedicated >= 0 && h.Capacity > 0) vram += " / " + MemorySize(h.Capacity);
        var gpu = HardwareCard("GPU", h.Gpu, h.GpuTemp, Dark ? "55DAC5" : "088274",
            Kv(Loc.T("专用显存"), vram), Kv(Loc.T("共享显存"), MemorySize(h.Shared)),
            h.GpuWatts < 0 && h.RelativePower >= 0 ? Kv(Loc.T("功耗比例"), $"{h.RelativePower / 10d:F1}%") : Kv(Loc.T("功耗"), SensorValueText(h.GpuWatts, " W")),
            Kv(Loc.T("风扇"), SensorValueText(h.GpuFan, " RPM")),
            SensorNote(Loc.T("温度来源") + "  ·  " + GpuOrigin(h.GpuSource, h.GpuVendor)));
        body.Children.Add(Columns([cpu, gpu], 2));
        if (live || samples.Count > 1)
        {
            var load = samples.Select(x => new ThermalPoint(x.Time, x.Cpu, x.Gpu, -1)).ToArray();
            var temperature = samples.Select(x => new ThermalPoint(x.Time, x.CpuTemp, x.GpuTemp, -1)).ToArray();
            var plots = new List<UIElement> { SensorPlot(Loc.T("实时负载"), load, false, true) };
            if (temperature.Any(p => p.Cpu >= 0 || p.Gpu >= 0)) plots.Add(SensorPlot(Loc.T("实时温度"), temperature, true, true));
            body.Children.Add(Columns(plots.ToArray(), 2));
        }
        ToolTipService.SetToolTip(gpu,Loc.T("GPU 负载取当前采样显卡最忙的引擎。"));
        string origin = CpuOrigin(h.CpuSource);
        ToolTipService.SetToolTip(cpu,Loc.T("CPU 温度来源  ·  ") + origin);
    }
    void DisplayDiskHealth(StackPanel host, HardwareReading h)
    {
        if (h.Disks.Length == 0) { host.Children.Add(SensorNote(Loc.T("当前驱动未提供可读取的本机固定磁盘。"))); return; }
        var cards = h.Disks.Select(d =>
        {
            var box = Col(8);
            string title = (Loc.English ? $"Disk {d.Number}" : $"磁盘 {d.Number}") + (d.Nvme ? "  ·  NVMe" : "");
            box.Children.Add(Pair(Text(title, 14, true), Text(Temp(d.Temperature), 19, true, Accent)));
            box.Children.Add(Kv(Loc.T("SMART 状态"), d.Warning < 0 ? Loc.T("未提供") : d.Warning == 0 ? Loc.T("无严重警告") : Loc.T("有严重警告")));
            if (d.Used >= 0)
            {
                box.Children.Add(Kv(Loc.T("额定寿命用量"), SensorValueText(d.Used, "%")));
                box.Children.Add(Meter(Math.Min(1, d.Used / 100d), d.Used < 90 ? colors[2] : colors[3], 5));
            }
            return (UIElement)box;
        }).ToArray();
        host.Children.Add(Columns(cards, 2));
        ToolTipService.SetToolTip(host,Loc.T("额定寿命用量来自 NVMe SMART，可超过 100%。"));
    }

    static ThermalPoint[] ReadThermalHistory(Microsoft.Data.Sqlite.SqliteConnection reader,
        DateTime since, DateTime until, int span, CancellationToken cancel)
    {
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
            cancel.ThrowIfCancellationRequested();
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
        using var lifetime = new CancellationTokenSource();
        var cancel = lifetime.Token;
        void Leave(object sender, RoutedEventArgs args) => lifetime.Cancel();
        host.Unloaded += Leave;
        var since = start;
        var until = end;
        int span = period;
        try
        {
            var points = await DetailQuery(reader => ReadThermalHistory(reader, since, until, span, cancel), cancel);
            if (closed || moving || version != token || cancel.IsCancellationRequested) return;
            if (points.Any(p => p.Cpu >= 0 || p.Gpu >= 0 || p.Disk >= 0))
            {
                host.Children.Add(SensorPlot(Loc.T("历史温度峰值"), points, true, false));
                ToolTipService.SetToolTip(host,Loc.T("磁盘温度取固定磁盘中的最高值。"));
                return;
            }
            host.Children.Add(Text(Loc.T("历史温度峰值"), 14, true));
            host.Children.Add(SensorNote(Opt("SensorHistory") == 0
                ? Loc.T("开启「记录温度峰值」即可查看历史。")
                : Loc.T("此时段暂无温度记录。")));
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!closed && !moving && version == token) host.Children.Add(SensorNote(Loc.T("温度历史暂时无法读取，请稍后刷新。")));
        }
        finally { host.Unloaded -= Leave; }
    }

    UIElement SensorPlot(string title, ThermalPoint[] points, bool degrees, bool live)
    {
        var panel = Col(7);
        if (live) title += Loc.T("  ·  本段峰值");
        string[] inks = Dark ? ["79B7FF", "54D7C0", "FBB86A"] : ["2874D5", "00816D", "AA6000"];
        string[] names = ["CPU", "GPU", Loc.T("磁盘")];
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
        string Caption(DateTime d) => d.ToString(live ? "HH:mm:ss" : period switch { 0 => "HH:mm", 3 => Loc.T("M 月"), _ => "M/d" }, Loc.Culture);
        var hits = new Grid();
        for (int i = 0; i < count; i++)
        {
            double fraction = live && count > 1 && (i == 0 || i == count - 1) ? .5 : 1;
            hits.ColumnDefinitions.Add(new() { Width = new GridLength(fraction, GridUnitType.Star) });
            var hit = new Border { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
            var parts = new List<string> { Caption(points[i].Time) };
            for (int j = 0; j < values.Length; ++j)
                if (values[j][i] >= 0) parts.Add($"{names[j]} {values[j][i]}{unit}");
            if (parts.Count == 1) parts.Add(Loc.T("无记录"));
            ToolTipService.SetToolTip(hit, string.Join("  ·  ", parts));
            Grid.SetColumn(hit, i);
            hits.Children.Add(hit);
        }
        area.Children.Add(hits);
        panel.Children.Add(frame);
        panel.Children.Add(Pair(Text(Caption(points[0].Time), 11, false, Sub),
            Text(count == 1 ? Loc.T("等待下次采样") : Caption(points[^1].Time), 11, false, Sub)));
        return panel;
    }
}
