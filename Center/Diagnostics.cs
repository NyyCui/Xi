using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Text.Json;

namespace Xi;

public partial class App
{
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQuery(string? s, nuint a, out nint q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounter(nint q, string path, nuint data, out nint c);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(nint q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArray(nint c, uint format, ref uint size, out uint items, nint buffer);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(nint q);
    [StructLayout(LayoutKind.Sequential)] struct Item { public nint name; public uint status; public double value; }
    static IEnumerable<(string key, double value)> PerfArray(nint c)
    {
        if (c == 0) yield break; uint bytes = 0;
        PdhGetFormattedCounterArray(c, 0x200, ref bytes, out _, 0);
        if (bytes == 0 || bytes > 16000000) yield break;
        nint ptr = Marshal.AllocHGlobal((int)bytes);
        try
        {
            if (PdhGetFormattedCounterArray(c, 0x200, ref bytes, out var count, ptr) != 0) yield break;
            for (int i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<Item>(ptr + Marshal.SizeOf<Item>() * i);
                if (row.status <= 1) yield return (Marshal.PtrToStringUni(row.name) ?? "", row.value);
            }
        }
        finally { Marshal.FreeHGlobal(ptr); }
    }
    readonly record struct Reading(string Label, string Value, double? Load = null, bool Core = false);
    static Reading[] PerfSample()
    {
        if (PdhOpenQuery(null, 0, out var q) != 0) return [new("性能计数器不可用", "")];
        try
        {
            var counters = new[] { @"\GPU Engine(*)\Utilization Percentage", @"\GPU Adapter Memory(*)\Dedicated Usage", @"\Processor(*)\% Processor Time", @"\PhysicalDisk(*)\Avg. Disk sec/Transfer" };
            var ids = counters.Select(k => PdhAddEnglishCounter(q, k, 0, out var c) == 0 ? c : 0).ToArray();
            PdhCollectQueryData(q); Thread.Sleep(700); PdhCollectQueryData(q);
            var rows = new List<Reading>();
            var gpu = PerfArray(ids[0]).Where(x => x.key.Contains("_engtype_")).GroupBy(x => x.key.Split("_engtype_").Last());
            foreach (var engine in gpu)
            {
                var high = engine.GroupBy(x => x.key.Split("_luid_").Last()).Max(g => g.Sum(x => x.value));
                double busy = Math.Clamp(high, 0, 100);
                rows.Add(new(engine.Key, $"{busy:F1}%", busy));
            }
            var dedicated = PerfArray(ids[1]).ToList(); if (dedicated.Count != 0) rows.Add(new("独立显存使用", Size((long)dedicated.Sum(x => x.value))));
            if (rows.Count == 0) rows.Add(new("GPU 计数器不可用", ""));
            foreach (var disk in PerfArray(ids[3]).Where(x => x.key == "_Total")) rows.Add(new("磁盘平均响应", $"{disk.value * 1000:F1} ms"));
            foreach (var core in PerfArray(ids[2]).Where(x => x.key != "_Total").OrderBy(x => int.TryParse(x.key, out int i) ? i : int.MaxValue))
                rows.Add(new("CPU " + core.key, $"{core.value:F1}%", Math.Clamp(core.value, 0, 100), true));
            return rows.ToArray();
        }
        finally { PdhCloseQuery(q); }
    }
    UIElement PerformanceReport(Reading[] rows)
    {
        var report = Col(16);
        var gpu = rows.Where(x => !x.Core && x.Load != null).OrderByDescending(x => x.Load).ToArray();
        var cores = rows.Where(x => x.Core).ToArray();
        var summary = rows.Where(x => x.Load == null && x.Value != "").ToList();
        if (gpu.Length > 0) summary.Insert(0, new("最忙图形引擎", gpu[0].Value));
        if (summary.Count > 0)
        {
            var values = summary.Select(x =>
            {
                var item = Col(4);
                item.Children.Add(Text(x.Label, 12, false, Sub));
                item.Children.Add(Text(x.Value, 17, true));
                return (UIElement)item;
            }).ToArray();
            report.Children.Add(new Border
            {
                Child = Columns(values, root.ActualWidth < 460 ? 1 : 3, true),
                Padding = new Thickness(15, 13, 15, 13), CornerRadius = new CornerRadius(10),
                Background = Dark ? DetailGradient("233651", "213049") : DetailGradient("EAF3FF", "F3F8FF")
            });
        }
        foreach (var warning in rows.Where(x => x.Value == "")) report.Children.Add(Empty(warning.Label));
        UIElement Metric(Reading item)
        {
            var block = Col(5);
            var name = Text(item.Label, 12, false, Sub);
            ToolTipService.SetToolTip(name, item.Label);
            var header = Pair(name, Text(item.Value, 12, true));
            header.ColumnSpacing = 4;
            block.Children.Add(header);
            block.Children.Add(Meter((item.Load ?? 0) / 100, item.Core ? colors[0] : colors[1], 4));
            return block;
        }
        void Section(string title, Reading[] readings, int columns)
        {
            if (readings.Length == 0) return;
            var section = Col(10);
            section.Children.Add(Text(title, 15, true));
            var grid = Columns(readings.Select(Metric).ToArray(), columns, true);
            grid.ColumnSpacing = columns > 2 ? 18 : 24;
            grid.RowSpacing = 10;
            section.Children.Add(grid);
            report.Children.Add(section);
        }
        Section("图形引擎", gpu, root.ActualWidth < 500 ? 1 : 2);
        Section("逻辑处理器", cores, root.ActualWidth < 370 ? 1 : root.ActualWidth < 575 ? 2 : 4);
        return report;
    }

    bool sampling;
    async void Gpu()
    {
        if (sampling || closed || moving) return;
        sampling = true;
        int token = version;
        Reading[] report;
        try { report = await Task.Run(PerfSample); }
        catch (Exception) { report = [new("当前驱动不支持性能计数器", "")]; }
        finally { sampling = false; }
        if (!closed && version == token) Info("当前负载", PerformanceReport(report), "\uE9D9");
    }
    void Snapshots()
    {
        var list = Query($"SELECT t,alert FROM snapshot WHERE {filter} GROUP BY t,alert ORDER BY t DESC LIMIT 12");
        var stack = Col();
        foreach (var a in list)
        {
            stack.Children.Add(Btn((L(a[1]) > 0 ? "内存告警 · " : "定时采样 · ") + Local(a[0]).ToString("MM-dd HH:mm:ss"), () =>
            {
                OpenSnapshot(a[0], a[1]);
            }));
        }
        if (list.Count > 0)
            Add(new Expander { Header = "工作集快照 · 累计 CPU 时间与读写", Content = stack,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch });
    }
    void Links()
    {
        var s = perf.Link;
        long interruptions = perf.Disconnects;
        var p = Col();
        if (s==null)
            p.Children.Add(HeatmapNote("此时段没有网卡采样。断开记录 " + interruptions + " 次。",Sub));
        else
        {
            p.Children.Add(Kv("网卡连接时长 / 断开", Time(s[0]) + " / " + interruptions + " 次"));
            p.Children.Add(Kv("Wi-Fi / 其他物理接口", Size(s[1]) + " / " + Size(s[2])));
            p.Children.Add(Kv("下行峰值 / 上行峰值", Size(s[3]) + "/s · " + Size(s[4]) + "/s"));
        }
        try
        {
            var profile = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
            if (profile?.GetSignalBars() is byte bars) p.Children.Add(Kv("当前信号", bars + " / 5"));
        }
        catch (Exception) { }
        p.Children.Add(Btn("查看应用流量", Attributed));
        Add(Panel("连接统计", p), Panel("即时诊断", NetworkTools(interruptions)));
    }
    void FolderReport(string path, Dictionary<string, long> rows)
    {
        var name = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path.ToUpperInvariant())));
        var file = System.IO.Path.Combine(dir, name + ".json");
        var last = new Dictionary<string, long>();
        if (File.Exists(file)) try { last = JsonSerializer.Deserialize(File.ReadAllText(file), ScanJsonContext.Default.Scan) ?? last; } catch (JsonException) { }
        var order = rows.Keys.Union(last.Keys).OrderByDescending(k => rows.GetValueOrDefault(k) - last.GetValueOrDefault(k)).Take(20);
        var items = order.Select(k => Kv(k, Size(rows.GetValueOrDefault(k)) + (last.Count == 0 ? "" : "　变化 " + Size(rows.GetValueOrDefault(k) - last.GetValueOrDefault(k))))).ToArray();
        File.WriteAllText(file, JsonSerializer.Serialize(rows, ScanJsonContext.Default.Scan));
        Add(Panel(last.Count == 0 ? "目录占用 · 已保存首次对照" : "目录增长 · 与上次手动扫描比较", items));
    }
}
