using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Runtime.InteropServices;
using System.Diagnostics;

namespace Xi;

public partial class App
{
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQuery(string? s, nuint a, out nint q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounter(nint q, string path, nuint data, out nint c);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(nint q);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArray(nint c, uint format, ref uint size, out uint items, nint buffer);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(nint q);
    [StructLayout(LayoutKind.Sequential)] struct Item { public nint name; public uint status; public double value; }
    // A query reads its arrays sequentially. Copy each name before reusing the
    // scratch space, so a busy GPU or a new process needs only an occasional grow.
    sealed class CounterBuffer : IDisposable
    {
        const uint MoreData = 0x800007D2;
        const int Limit = 16_000_000;
        int capacity;
        nint buffer;

        public void Dispose()
        {
            if (buffer != 0) Marshal.FreeHGlobal(buffer);
            buffer = 0;
            capacity = 0;
        }

        public IEnumerable<(string key, double value)> Read(nint counter, bool uncapped = false)
        {
            if (counter == 0) yield break;
            // PDH_FMT_DOUBLE and, for multi-core processes, PDH_FMT_NOCAP100.
            uint format = uncapped ? 0x8200u : 0x200u;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                uint bytes = (uint)capacity;
                uint status = PdhGetFormattedCounterArray(counter, format, ref bytes, out uint count, buffer);
                if (status == 0)
                {
                    int size = Marshal.SizeOf<Item>();
                    if (count > capacity / size) yield break;
                    for (int i = 0; i < count; i++)
                    {
                        var row = Marshal.PtrToStructure<Item>(buffer + size * i);
                        if (row.name != 0 && row.status <= 1 && row.value >= 0 && double.IsFinite(row.value))
                            yield return (Marshal.PtrToStringUni(row.name)!, row.value);
                    }
                    yield break;
                }
                if (status != MoreData || attempt == 2) yield break;
                // Only a zero-length query reliably returns the required size.
                if (capacity != 0)
                {
                    bytes = 0;
                    if (PdhGetFormattedCounterArray(counter, format, ref bytes, out _, 0) != MoreData) yield break;
                }
                if (bytes <= capacity || bytes > Limit) yield break;
                int next = Math.Min(Limit, (int)bytes + 16384);
                var replacement = Marshal.AllocHGlobal(next);
                Dispose();
                (capacity, buffer) = (next, replacement);
            }
        }
    }
    readonly record struct Reading(string Label, string Value, double? Load = null, bool Core = false);
    static Reading[] PerfSample()
    {
        if (PdhOpenQuery(null, 0, out var q) != 0) return [new(Loc.T("性能计数器不可用"), "")];
        try
        {
            var counters = new[] { @"\GPU Engine(*)\Utilization Percentage", @"\GPU Adapter Memory(*)\Dedicated Usage", @"\Processor(*)\% Processor Time", @"\PhysicalDisk(*)\Avg. Disk sec/Transfer" };
            var ids = counters.Select(k => PdhAddEnglishCounter(q, k, 0, out var c) == 0 ? c : 0).ToArray();
            if (PdhCollectQueryData(q) != 0) return [new(Loc.T("性能计数器不可用"), "")];
            Thread.Sleep(700);
            if (PdhCollectQueryData(q) != 0) return [new(Loc.T("性能计数器不可用"), "")];
            using var countersBuffer = new CounterBuffer();
            var rows = new List<Reading>();
            var gpu = countersBuffer.Read(ids[0]).Where(x => x.key.Contains("_engtype_")).GroupBy(x => x.key.Split("_engtype_").Last());
            foreach (var engine in gpu)
            {
                var high = engine.GroupBy(x => x.key.Split("_luid_").Last()).Max(g => g.Sum(x => x.value));
                double busy = Math.Clamp(high, 0, 100);
                rows.Add(new(engine.Key, $"{busy:F1}%", busy));
            }
            var dedicated = countersBuffer.Read(ids[1]).ToList(); if (dedicated.Count != 0) rows.Add(new(Loc.T("独立显存使用"), Size((long)dedicated.Sum(x => x.value))));
            if (rows.Count == 0) rows.Add(new(Loc.T("GPU 计数器不可用"), ""));
            foreach (var disk in countersBuffer.Read(ids[3]).Where(x => x.key == "_Total")) rows.Add(new(Loc.T("磁盘平均响应"), $"{disk.value * 1000:F1} ms"));
            foreach (var core in countersBuffer.Read(ids[2]).Where(x => x.key != "_Total").OrderBy(x => int.TryParse(x.key, out int i) ? i : int.MaxValue))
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
        if (gpu.Length > 0) summary.Insert(0, new(Loc.T("最忙图形引擎"), gpu[0].Value));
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
        Section(Loc.T("图形引擎"), gpu, root.ActualWidth < 500 ? 1 : 2);
        Section(Loc.T("逻辑处理器"), cores, root.ActualWidth < 370 ? 1 : root.ActualWidth < 575 ? 2 : 4);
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
        catch (Exception) { report = [new(Loc.T("当前驱动不支持性能计数器"), "")]; }
        finally { sampling = false; }
        if (!closed && version == token) Info(Loc.T("当前负载"), PerformanceReport(report), "\uE9D9");
    }
}
