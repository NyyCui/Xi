using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    Task<PeriodTotals>? pendingComparison;
    string PreviousLabel => period switch { 1 => "上周", 2 => "上月", 3 => "去年", _ => "昨日" };
    UIElement PreviousChange()
    {
        bool known = ledger.HasSamples && ledger.Prior.HasUsage;
        string label = PreviousLabel + (end > DateTime.Today ? "同期" : "");
        string delta = PeriodTotals.Delta(active, ledger.Prior.Ms, known);
        string details = ledger.PreviousDates.Caption + " · " + (ledger.Prior.HasUsage ? PreciseTime(ledger.Prior.Ms) : "缺少记录");
        string caption = !ledger.HasSamples ? "本期暂无记录" : known ? $"较{label}   {delta}" : $"{label}暂无数据";
        var chip = Flat(Text(caption, 12, known, known ? Accent : Sub),
            () => Go(9), details + " · 查看数据回顾");
        chip.Padding = new Thickness(0);
        chip.MinHeight = 22;
        return chip;
    }

    UIElement ComparisonTable(ComparisonRange range, PeriodTotals reference, string comparisonName)
    {
        var body = Col(10);
        body.Children.Add(HeatmapNote("对照时段    " + range.Caption, Sub));
        var table = new Grid { RowSpacing = 13, ColumnSpacing = tiny ? 6 : 15 };
        for (int i = 0; i < 4; i++)
            table.ColumnDefinitions.Add(new() { Width = new GridLength(i == 0 ? .75 : 1, GridUnitType.Star) });
        void Line(string label, string actual, string previous, string change, string? detail)
        {
            var row = table.RowDefinitions.Count;
            table.RowDefinitions.Add(new() { Height = GridLength.Auto });
            string[] values = [label, actual, previous, change];
            for (int i = 0; i < 4; i++)
            {
                var cell = Text(values[i], tiny ? 12 : 14, row > 0 && i == 1, row == 0 || i == 2 ? Sub : null);
                if (tiny) cell.TextWrapping = TextWrapping.Wrap;
                if (i > 0) cell.TextAlignment = TextAlignment.Right;
                if (detail != null) ToolTipService.SetToolTip(cell, detail);
                Grid.SetRow(cell, row);
                Grid.SetColumn(cell, i);
                table.Children.Add(cell);
            }
        }
        Line("指标", "本期", comparisonName, "变化", null);
        void Entry(string name, long value, long baseline, Func<long, string> format, bool network = false)
        {
            bool current = network ? ledger.HasTraffic : ledger.HasSamples;
            bool prior = network ? reference.HasTraffic : reference.HasUsage;
            string Full(long n) => network ? $"{n:N0} 字节" : name == "前台时长" ? PreciseTime(n) : $"{n:N0} 次";
            Line(name, current ? format(value) : "—", prior ? format(baseline) : "—",
                current && prior ? PeriodTotals.Delta(value, baseline, true) : "—",
                "本期   " + (current ? Full(value) : "暂无记录") + "\n对照   " + (prior ? Full(baseline) : "暂无记录"));
        }
        Entry("前台时长", active, reference.Ms, Time);
        Entry("键盘", keys, reference.Keys, n => n.ToString("N0"));
        Entry("点击", clicks, reference.Clicks, n => n.ToString("N0"));
        Entry("切入前台", ledger.Entries, reference.Entries, n => n.ToString("N0"));
        Entry("网络流量", downloaded + uploaded, reference.Traffic, n => Size(n), true);
        body.Children.Add(table);
        if (!reference.HasUsage || !ledger.HasSamples || !reference.HasTraffic || !ledger.HasTraffic)
            body.Children.Add(HeatmapNote("— 表示该时段没有记录，无法计算变化。", Sub));
        return body;
    }

    UIElement ComparisonPanel()
    {
        var controls = Col(12);
        var display = new Border();
        var strip = new Border();
        var picker = new Border();
        string[] labels = period == 3 ? ["去年", "自定义"] : [PreviousLabel, period == 1 ? "52 周前" : "去年同期", "自定义"];
        int ticket = 0;
        int initialVersion = version;
        bool Stale(int request) => closed || moving || version != initialVersion || request != ticket;

        async void Compare(ComparisonRange range, string label)
        {
            int request = ++ticket;
            display.Child ??= new ProgressBar { IsIndeterminate=motion, Height=3 };
            // Serialize user-initiated reads. Only the newest choice may update
            // this table. Migration can await the currently open reader.
            try
            {
                if (pendingComparison is { } pending)
                {
                    try { await pending; } catch (Exception) { /* Superseded. */ }
                    if (Stale(request)) return;
                }
                string folder = dir;
                var read = Task.Run(() =>
                {
                    using var db = OpenReader(folder);
                    return PeriodTotals.Read(db, range,HistoryIndex.Ready(db));
                });
                pendingComparison = read;
                PeriodTotals result;
                try { result = await read; }
                finally { if (pendingComparison == read) pendingComparison = null; }
                if (Stale(request)) return;
                display.Child = ComparisonTable(range, result, label);
                Reveal(display.Child, true);
            }
            catch (Exception)
            {
                if (!Stale(request)) display.Child = Btn("对照读取失败，重试", () => Compare(range, label));
            }
        }
        CalendarDatePicker DateInput(string header, DateTime value) => new()
        {
            Header = header, Date = new DateTimeOffset(value),
            MaxDate = DateTimeOffset.Now, MinDate = new DateTimeOffset(new DateTime(1999, 1, 1)),
            DateFormat = "{year.full}-{month.integer(2)}-{day.integer(2)}",
            HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 135
        };

        void Select(int index)
        {
            ++ticket;
            strip.Child = Segments(labels, index, Select);
            picker.Child = null;
            picker.Visibility = Visibility.Collapsed;
            if (index == 0)
            {
                display.Child = ComparisonTable(ledger.PreviousDates, ledger.Prior, PreviousLabel);
                return;
            }
            if (index < labels.Length - 1)
            {
                Compare(ComparisonRange.Prior(start, end, period, DateTime.Now, true), labels[index]);
                return;
            }
            var first = DateInput("开始日期", ledger.PreviousDates.Start);
            var last = DateInput("结束日期", ledger.PreviousDates.End > ledger.PreviousDates.Start
                ? ledger.PreviousDates.End.AddTicks(-1).Date : ledger.PreviousDates.Start);
            var apply = Btn("对比", () =>
            {
                if (first.Date is not { } lo || last.Date is not { } hi || lo.Date > hi.Date)
                {
                    ++ticket;
                    display.Child = HeatmapNote("请选择有效的起止日期。", Sub);
                    return;
                }
                Compare(new ComparisonRange(lo.Date, hi.Date.AddDays(1)), "自定义");
            }, true);
            apply.VerticalAlignment = VerticalAlignment.Bottom;
            var fields = Columns([first, last], 2, !tiny);
            picker.Child = tiny ? Columns([fields, apply], 1) : Pair(fields, apply);
            picker.Visibility = Visibility.Visible;
            display.Child = HeatmapNote("选择包含首尾两天的对照时段，按总量比较。", Sub);
        }
        Select(0);
        if (tiny) { controls.Children.Add(Text("时段对比", 16, true)); controls.Children.Add(strip); }
        else controls.Children.Add(Pair(Text("时段对比", 16, true), strip));
        controls.Children.Add(picker);
        controls.Children.Add(display);
        return Panel("", controls);
    }

    void Report()
    {
        var through = end > DateTime.Today ? DateTime.Today.AddDays(1) : end;
        int days = Math.Max(1, (through - start).Days);
        string title = new[] { "日报", "周报", "月报", "年报" }[period];
        var heading = Col(5);
        heading.Children.Add(Text($"{title}  ·  {new ComparisonRange(start, through).Caption}", 14, true, Sub));
        heading.Children.Add(Text(ledger.HasSamples ? PreciseTime(active) : "暂无前台记录", tiny ? 23 : 29, true));
        heading.Children.Add(Text($"日均 {Time(active / days)}   ·   专注估算 {Time(focus)}", 13, false, Sub));
        var highlight = Col(8);
        highlight.Children.Add(MainSoftware());
        highlight.Children.Add(Kv("网络流量", ledger.HasTraffic ? Size(downloaded + uploaded) : "—"));
        Add(Panel("", Split(heading, highlight)), ComparisonPanel(), Graph("活跃趋势", 0), PurposePanel(), Categories(), Calendar(false));
    }
}
