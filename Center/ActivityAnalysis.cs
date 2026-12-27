using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;

namespace Xi;

public partial class App
{
    UIElement RatioStrip(string[] labels, long[] totals, string[] palette, Func<long, string> print, Action<int>? show = null)
    {
        long sum = totals.Sum();
        var body = Col(12);
        var ribbon = new Grid { Height = 10, CornerRadius = new CornerRadius(5),
            Background = Brush(Dark ? "3A4557" : "E7EEF8") };
        body.Children.Add(ribbon);
        var captions = new List<UIElement>();
        for (int i = 0; i < labels.Length; i++)
        {
            int index = i;
            double fraction = totals[i] / (double)Math.Max(1, sum);
            string ratio = sum == 0 ? "—" : fraction.ToString("P1");
            string detail = labels[i] + " · " + print(totals[i]) + " · " + ratio;
            var text = Col(3);
            var color = new Border { Background = Brush(palette[i]), Width = 8, Height = 8, CornerRadius = new CornerRadius(4) };
            text.Children.Add(Row(color, Text(labels[i] + "  " + ratio, 13, false, Sub)));
            text.Children.Add(Text(print(totals[i]), 14, true));
            if (show != null && totals[i] > 0)
                captions.Add(SoftwareButton(text, detail, () => show(index)));
            else captions.Add(text);
            if (fraction <= 0) continue;
            var segment = new Border { Background = Brush(palette[i]) };
            ToolTipService.SetToolTip(segment, detail);
            if (show != null) { segment.Tag="Xi.Action"; segment.Tapped += (_, _) => show(index); }
            ribbon.ColumnDefinitions.Add(new() { Width = new GridLength(fraction, GridUnitType.Star) });
            Grid.SetColumn(segment, ribbon.Children.Count);
            ribbon.Children.Add(segment);
        }
        body.Children.Add(Columns(captions.ToArray(), labels.Length, !tiny));
        return body;
    }

    UIElement MousePanel()
    {
        var a = ledger.Mouse;
        var strip = RatioStrip([Loc.T("左键"), Loc.T("右键"), Loc.T("中键")], [a[0], a[1], a[2]],
            [colors[0], colors[1], colors[2]], n => (Loc.English ? $"{n:N0}" : $"{n:N0} 次"));
        return Panel(Loc.T("鼠标活动"), strip,
            Columns([Kv(Loc.T("滚轮"), (Loc.English ? $"{a[3] / 120d:N1} ticks" : $"{a[3] / 120d:N1} 格")), Kv(Loc.T("位移估算"), $"{a[4]:N0} px")], 2, !tiny));
    }

    void Breakdown(string title, IEnumerable<SoftwareUse> selected, Func<SoftwareUse, long> amount)
    {
        var sorted = selected.Where(a => amount(a) > 0).OrderByDescending(amount).ToList();
        var body = AppDistribution(sorted,Loc.T("前台总时长"),amount,PreciseTime,LevelInk(0),false);
        Info(title, body, "\uE823");
    }

    UIElement PurposePanel()
    {
        string[] labels = [Loc.T("工作"), Loc.T("娱乐"), Loc.T("其他")];
        int[] kinds = [1, 2, 0];
        var totals = kinds.Select(k => apps.Where(a => a.Category.Kind == k).Sum(a => a.Ms)).ToArray();
        void Show(int i) => Breakdown(labels[i] + Loc.T(" · 应用明细"), apps.Where(a => a.Category.Kind == kinds[i]), a => a.Ms);
        var caption = Pair(Text(Loc.T("时间分配"), 16, true), Flat(Text(Loc.T("调整归属  ›"), 13, true, Accent), () => Go(3), Loc.T("展开应用后选择修改分类")));
        ToolTipService.SetToolTip(caption.Children[0],Loc.T("办公、开发、设计和学习默认计入工作。"));
        return Panel("", caption, RatioStrip(labels, totals, [colors[0], colors[1], Dark ? "8B9BB0" : "8FA6C3"], PreciseTime, Show));
    }

    UIElement ActivityHours()
    {
        var peak = ledger.Hours.Max();
        if (peak == 0) return Panel(Loc.T("24 小时活动"), Empty(Loc.T("此时段没有前台使用记录。")));
        var hours = new List<UIElement>(24);
        for (int i = 0; i < 24; i++)
        {
            int h = i;
            long amount = ledger.Hours[h];
            var first = amount > 0 ? apps.MaxBy(a => a.Hours[h]) : null;
            string slot = $"{h:00}:00 – {h + 1:00}:00";
            string detail = slot + "   ·   " + PreciseTime(amount);
            if (first != null) detail += $"\n{first.Product.Title}   ·   {PreciseTime(first.Hours[h])}";
            var label = Text(h.ToString("00"), 11, false, Sub);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var block = Col(5);
            var tile = new Border { Height = 28, Background = Brush(Accent), CornerRadius = new CornerRadius(5),
                Opacity = amount == 0 ? .09 : .22 + .78 * amount / peak };
            block.Children.Add(tile);
            block.Children.Add(label);
            ToolTipService.SetToolTip(block, detail);
            AutomationProperties.SetName(block, detail);
            block.Tag="Xi.Action"; block.Tapped += (_, _) =>
            {
                if (period == 0 && amount > 0) HourlySoftware(h);
                else Breakdown(slot, apps, a => a.Hours[h]);
            };
            hours.Add(block);
        }
        int peakAt = Array.IndexOf(ledger.Hours, peak);
        var track = Columns(hours.ToArray(), tiny ? 6 : narrow ? 12 : 24, true);
        track.ColumnSpacing = 4;
        var hint = period == 0 ? Loc.T("按本地时间统计") : Loc.T("按本地小时汇总本期各天");
        return Panel(Loc.T("24 小时活动"), track,
            HeatmapNote((Loc.English ? $"{hint}  ·  Busiest {peakAt:00}:00 – {peakAt + 1:00}:00  ·  {PreciseTime(peak)}" : $"{hint}  ·  最活跃 {peakAt:00}:00 – {peakAt + 1:00}:00  ·  {PreciseTime(peak)}"), Sub));
    }

    // Hourly input and foreground charts share the same day ledger. Aggregate
    // only records from this hour, including repeated flushes of a single PID.
    enum HourMetric { Keyboard, Clicks, Duration }

    static List<SoftwareUse> HourApps(IEnumerable<UsagePoint> points, int hour, HourMetric metric)
    {
        var list = new List<SoftwareUse>();
        long Amount(UseTotals a) => metric switch
        {
            HourMetric.Keyboard => a.Keys, HourMetric.Clicks => a.Clicks, _ => a.Ms
        };
        foreach (var group in points.Where(p => Local(p.Stamp).Hour == hour).GroupBy(p => p.Group))
        {
            var app = new SoftwareUse(group.Key.Product) { CustomCategory = group.Key.CustomCategory };
            foreach (var rows in group.GroupBy(p => p.Member))
            {
                var member = new ProcessUse(rows.Key.Image);
                foreach (var p in rows) member.Add(p.Ms, p.Keys, p.Clicks, p.Entries);
                if (Amount(member) == 0) continue;
                app.Members.Add(member);
                app.Add(member.Ms, member.Keys, member.Clicks, member.Entries);
            }
            if (app.Members.Count == 0) continue;
            app.Members.Sort((a,b) => Amount(b).CompareTo(Amount(a)));
            list.Add(app);
        }
        return list.OrderByDescending(a => Amount(a)).ThenBy(a => a.Product.Title).ToList();
    }

    FrameworkElement DistributionRow(SoftwareUse app, string value, double share, string ink, bool showCategory)
    {
        var name = Text(app.Product.Title, 14, true);
        var count = Text(value, 14, true);
        var labels = Col(5);
        labels.Children.Add(Pair(name, count));
        string subtitle = showCategory ? app.Category.Name + "  ·  " + app.Subtitle : app.Subtitle;
        var source = Text(subtitle, 12, false, Sub);
        ToolTipService.SetToolTip(source, subtitle);
        var track = Meter(share, ink, 4);
        track.Width = 86;
        track.VerticalAlignment = VerticalAlignment.Center;
        var percent = Text(share is > 0 and < .001 ? "<0.1%" : share.ToString("0.0%"), 12, false, Sub);
        percent.MinWidth = 45;
        percent.TextAlignment = TextAlignment.Right;
        var detail = Pair(source, Row(track, percent));
        detail.SizeChanged += (_,e) => track.Visibility =
            e.NewSize.Width < 300 ? Visibility.Collapsed : Visibility.Visible;
        labels.Children.Add(detail);
        var row = Leading(SoftwareIcon(app.Product.Path, app.Product.Title, 32, immediate: true), labels);
        AutomationProperties.SetName(row, (Loc.English ? $"{name.Text}, {value}, {percent.Text} of total" : $"{name.Text}，{value}，占比 {percent.Text}"));
        return row;
    }

    UIElement AppDistribution(IReadOnlyList<SoftwareUse> sorted, string caption, Func<SoftwareUse,long> amount,
        Func<long,string> print, string ink, bool processes)
    {
        if (sorted.Count == 0) return HeatmapNote(Loc.T("这个时段没有记录。"), Sub);
        long total = sorted.Sum(amount);
        var panel = Col(12);
        panel.Tag = "Xi.Distribution";
        int count = sorted.Count(a => a.Product != SoftwareCatalog.Unknown);
        string context = count == sorted.Count ? (Loc.English ? Loc.Count(count, "app", "apps") : $"{count} 款应用") : (Loc.English ? Loc.Count(count, "app", "apps") + " and uncategorized activity" : $"{count} 款应用与未分类记录");
        panel.Children.Add(DialogSummary(caption, print(total), context));
        panel.Children.Add(Batch(sorted, 10, (app, index) =>
        {
            long n = amount(app);
            string value = print(n);
            var row = DistributionRow(app, value, n / (double)Math.Max(total, 1), ink, !processes);
            UIElement body;
            if (processes)
            {
                body = Disclosure(row, app.Product.Title + " · " + value, () => MemberList(app.Members));
            }
            else
            {
                row.Margin = new Thickness(6, 7, 6, 7);
                body = row;
            }
            return DialogListRow(body,index,3);
        }));
        return panel;
    }

    UIElement HourDistribution(IEnumerable<UsagePoint> points, int hour, HourMetric metric)
    {
        var list = HourApps(points, hour, metric);
        if (metric == HourMetric.Duration)
            return AppDistribution(list,Loc.T("前台总时长"),a => a.Ms,PreciseTime,LevelInk(0),true);
        bool keyboard = metric == HourMetric.Keyboard;
        return AppDistribution(list, keyboard ? Loc.T("按键合计") : Loc.T("点击合计"), a => keyboard ? a.Keys : a.Clicks,
            n => (Loc.English ? $"{n:N0}" : $"{n:N0} 次"), keyboard ? LevelInk(1) : TrafficTeal,true);
    }

    void InputHour(int hour, bool keyboard)
    {
        var panel = HourDistribution(usage,hour,keyboard ? HourMetric.Keyboard : HourMetric.Clicks);
        Info($"{hour:00}:00 – {hour + 1:00}:00 · " + (keyboard ? Loc.T("键盘") : Loc.T("鼠标")), panel, keyboard ? "\uE765" : "\uE962");
    }
}
