using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    Task<PeriodTotals>? pendingComparison;
    string PreviousLabel => period switch { 1 => Loc.T("上周"), 2 => Loc.T("上月"), 3 => Loc.T("去年"), _ => Loc.T("昨日") };
    UIElement PreviousChange()
    {
        bool known = ledger.HasSamples && ledger.Prior.HasUsage;
        string label = PreviousLabel;
        if (end > DateTime.Today && !Loc.English) label += "同期";
        string delta = PeriodTotals.Delta(active, ledger.Prior.Ms, known);
        string details = ledger.PreviousDates.Caption + " · " + (ledger.Prior.HasUsage ? PreciseTime(ledger.Prior.Ms) : Loc.T("缺少记录"));
        string caption = !ledger.HasSamples ? Loc.T("本期暂无记录") : known ? (Loc.English ? $"{delta} vs. {label.ToLowerInvariant()}" : $"较{label}   {delta}") : (Loc.English ? $"No data for {label.ToLowerInvariant()}" : $"{label}暂无数据");
        var chip = Flat(Text(caption, 12, known, known ? Accent : Sub),
            () => Go(9), details + Loc.T(" · 查看数据回顾"));
        chip.Padding = new Thickness(0);
        chip.MinHeight = 22;
        return chip;
    }

    UIElement ComparisonTable(ComparisonRange range, PeriodTotals reference, string comparisonName)
    {
        var body = Col(10);
        body.Children.Add(HeatmapNote(Loc.T("对照时段    ") + range.Caption, Sub));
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
                if (tiny || Loc.English) cell.TextWrapping = TextWrapping.Wrap;
                if (i > 0) cell.TextAlignment = TextAlignment.Right;
                if (detail != null) ToolTipService.SetToolTip(cell, detail);
                Grid.SetRow(cell, row);
                Grid.SetColumn(cell, i);
                table.Children.Add(cell);
            }
        }
        Line(Loc.T("指标"), Loc.T("本期"), comparisonName, Loc.T("变化"), null);
        void Entry(string name, long value, long baseline, Func<long, string> format, bool network = false)
        {
            bool current = network ? ledger.HasTraffic : ledger.HasSamples;
            bool prior = network ? reference.HasTraffic : reference.HasUsage;
            string Full(long n) => network ? (Loc.English ? $"{n:N0} bytes" : $"{n:N0} 字节") : name == Loc.T("前台时长") ? PreciseTime(n) : (Loc.English ? $"{n:N0}" : $"{n:N0} 次");
            Line(name, current ? format(value) : "—", prior ? format(baseline) : "—",
                current && prior ? PeriodTotals.Delta(value, baseline, true) : "—",
                Loc.T("本期   ") + (current ? Full(value) : Loc.T("暂无记录")) + Loc.T("\n对照   ") + (prior ? Full(baseline) : Loc.T("暂无记录")));
        }
        Entry(Loc.T("前台时长"), active, reference.Ms, Time);
        Entry(Loc.T("键盘"), keys, reference.Keys, n => n.ToString("N0"));
        Entry(Loc.T("点击"), clicks, reference.Clicks, n => n.ToString("N0"));
        Entry(Loc.T("切入前台"), ledger.Entries, reference.Entries, n => n.ToString("N0"));
        Entry(Loc.T("网络流量"), downloaded + uploaded, reference.Traffic, n => Size(n), true);
        body.Children.Add(table);
        if (!reference.HasUsage || !ledger.HasSamples || !reference.HasTraffic || !ledger.HasTraffic)
            body.Children.Add(HeatmapNote(Loc.T("— 表示该时段没有记录，无法计算变化。"), Sub));
        return body;
    }

    UIElement ComparisonPanel()
    {
        var controls = Col(12);
        var display = new Border();
        var strip = new Border();
        var picker = new Border();
        string[] labels = period == 3 ? [Loc.T("去年"), Loc.T("自定义")] : [PreviousLabel, period == 1 ? Loc.T("52 周前") : Loc.T("去年同期"), Loc.T("自定义")];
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
                    using var snapshot = db.CreateCommand();
                    snapshot.CommandText = "BEGIN";
                    snapshot.ExecuteNonQuery();
                    var totals = PeriodTotals.Read(db, range, HistoryIndex.Ready(db));
                    snapshot.CommandText = "COMMIT";
                    snapshot.ExecuteNonQuery();
                    return totals;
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
                if (!Stale(request)) display.Child = Btn(Loc.T("对照读取失败，重试"), () => Compare(range, label));
            }
        }
        CalendarDatePicker DateInput(string header, DateTime value) => new()
        {
            Language = Loc.Culture.Name, Header = header, Date = new DateTimeOffset(value),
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
            var first = DateInput(Loc.T("开始日期"), ledger.PreviousDates.Start);
            var last = DateInput(Loc.T("结束日期"), ledger.PreviousDates.End > ledger.PreviousDates.Start
                ? ledger.PreviousDates.End.AddTicks(-1).Date : ledger.PreviousDates.Start);
            var apply = Btn(Loc.T("对比"), () =>
            {
                if (first.Date is not { } lo || last.Date is not { } hi || lo.Date > hi.Date)
                {
                    ++ticket;
                    display.Child = HeatmapNote(Loc.T("请选择有效的起止日期。"), Sub);
                    return;
                }
                Compare(new ComparisonRange(lo.Date, hi.Date.AddDays(1)), Loc.T("自定义"));
            }, true);
            apply.VerticalAlignment = VerticalAlignment.Bottom;
            var fields = Columns([first, last], 2, !tiny);
            picker.Child = tiny ? Columns([fields, apply], 1) : Pair(fields, apply);
            picker.Visibility = Visibility.Visible;
            display.Child = HeatmapNote(Loc.T("选择包含首尾两天的对照时段，按总量比较。"), Sub);
        }
        Select(0);
        if (tiny) { controls.Children.Add(Text(Loc.T("时段对比"), 16, true)); controls.Children.Add(strip); }
        else controls.Children.Add(Pair(Text(Loc.T("时段对比"), 16, true), strip));
        controls.Children.Add(picker);
        controls.Children.Add(display);
        return Panel("", controls);
    }

    void Report()
    {
        var through = end > DateTime.Today ? DateTime.Today.AddDays(1) : end;
        int days = Math.Max(1, (through - start).Days);
        string title = new[] { Loc.T("日报"), Loc.T("周报"), Loc.T("月报"), Loc.T("年报") }[period];
        var heading = Col(5);
        heading.Children.Add(Text($"{title}  ·  {new ComparisonRange(start, through).Caption}", 14, true, Sub));
        heading.Children.Add(Text(ledger.HasSamples ? PreciseTime(active) : Loc.T("暂无前台记录"), tiny ? 23 : 29, true));
        heading.Children.Add(Text((Loc.English ? $"Daily average {Time(active / days)}   ·   Est. focus {TimeValue(focus)}" : $"日均 {Time(active / days)}   ·   专注估算 {TimeValue(focus)}"), 13, false, Sub));
        var highlight = Col(8);
        highlight.Children.Add(MainSoftware());
        highlight.Children.Add(Kv(Loc.T("网络流量"), ledger.HasTraffic ? Size(downloaded + uploaded) : "—"));
        Add(Panel("", Split(heading, highlight)), ComparisonPanel(), Graph(Loc.T("活跃趋势"), 0), PurposePanel(), Categories(), Calendar(false));
    }
}
