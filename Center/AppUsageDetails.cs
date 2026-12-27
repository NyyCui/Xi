using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    UIElement UsageInspector(SoftwareUse app)
    {
        var body = Col(dense ? 9 : 12);
        string purpose = TimeKind(app.Category.Kind);
        string subtitle = purpose == app.Category.Name ? purpose : app.Category.Name + "  ·  " + purpose;
        var heading = SoftwareLine(app.Product, subtitle, "", 34);
        var open = Flat(Text(TT("完整详情 ›", "Details ›"), 13, true, Accent), () => AppInfo(app), Loc.T("查看完整使用详情"));
        body.Children.Add(Pair(heading, open));
        string share = active > 0 ? (app.Ms / (double)active).ToString("P1") : "—";
        var hero = Pair(Text(Time(app.Ms), 24, true), Text(TT("前台占比 ", "Share of time ") + share, 13, false, Sub));
        ToolTipService.SetToolTip(hero, PreciseTime(app.Ms));
        body.Children.Add(hero);
        bool prior = ledger.Prior.HasUsage;
        string change = !prior ? Loc.T("暂无对照") : app.PriorMs == 0 ? TT("无使用时长", "No usage") :
            Time(app.PriorMs) + "   ·   " + PeriodTotals.Delta(app.Ms, app.PriorMs, true);
        var previous = Pair(Text(PreviousLabel + (!Loc.English && end > DateTime.Today ? "同期" : ""), 13, false, Sub),
            Text(change, 13, prior, prior ? Accent : Sub));
        ToolTipService.SetToolTip(previous, ledger.PreviousDates.Caption + (prior ? " · " + PreciseTime(app.PriorMs) : ""));
        body.Children.Add(previous);

        UIElement Stat(string label, string value)
        {
            var p = Col(2);
            p.Children.Add(Text(label, 12, false, Sub));
            var number = Text(value, 15, true);
            number.TextWrapping = TextWrapping.Wrap;
            p.Children.Add(number);
            return p;
        }
        string point(long stamp) => stamp == 0 ? "—" : Local(stamp).ToString(period == 0 ? "HH:mm" : "MM-dd HH:mm");
        long avg = app.SessionCount == 0 ? 0 : app.Ms / app.SessionCount;
        var stats = Columns([
            Stat(TT("按键 / 点击", "Keys / clicks"), $"{app.Keys:N0} / {app.Clicks:N0}"),
            Stat(Loc.T("切入前台"), $"{app.Entries:N0}"),
            Stat(TT("平均每次", "Avg. session"), app.SessionCount == 0 ? "—" : PreciseTime(avg)),
            Stat(Loc.T("最长连续"), app.SessionCount == 0 ? "—" : Time(app.Longest)),
            Stat(TT("首次使用", "First active"), point(app.First)),
            Stat(TT("末次使用", "Last active"), point(app.Last))], 2, true);
        body.Children.Add(new Border { Child = stats, Background = Brush(Dark ? "1D2636" : "F2F6FC"),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(12) });
        var timeline = Flat(Text(TT("在时间轴查看 ›", "View timeline ›"), 13, true, Accent),
            () => ShowUsageTime(app), TT("在时间轴查看", "View timeline"));
        AutomationProperties.SetAutomationId(timeline, "UsageTimeline");
        timeline.IsEnabled = app.Ms > 0;
        body.Children.Add(Pair(Text(TT("主要时段", "Top periods"), 15, true), timeline));
        if (app.Ms > 0)
        {
            body.Children.Add(UsageTrend(app));
            if (period == 0)
            {
                foreach (var row in DailySpans(app).OrderByDescending(x => x.Total).Take(3).OrderBy(x => x.Start))
                    body.Children.Add(Pair(Text(SpanCaption(row), 13, false, Sub), Text(PreciseTime(row.Total), 13, true)));
            }
            else
            {
                foreach (var i in Enumerable.Range(0, BinCount).Where(i => app.DurationByBin[i] > 0)
                    .OrderByDescending(i => app.DurationByBin[i]).Take(3).Order())
                    body.Children.Add(Pair(Text(SlotLabel(period, start, i), 13, false, Sub), Text(Time(app.DurationByBin[i]), 13, true)));
            }
        }
        else body.Children.Add(Text(TT("暂无前台时长", "No screen time"), 13, false, Sub));
        if (app.Product != SoftwareCatalog.Unknown)
        {
            var edit = Btn(Loc.T("修改分类"), () => EditCategory(app));
            var limit = UsageLimitButton(app);
            edit.HorizontalAlignment = limit.HorizontalAlignment = HorizontalAlignment.Stretch;
            body.Children.Add(Columns([edit, limit], 2, true));
        }
        var details = Disclosure(Text(TT($"进程明细  ·  {app.Members.Count}", $"Processes  ·  {app.Members.Count}"), 14, true),
            app.Product.Title, () => MemberList(app.Members), app.Product.Key);
        body.Children.Add(details);
        var card = Panel("", body);
        AutomationProperties.SetAutomationId(card, "UsageInspector");
        return card;
    }

    UIElement UsageTrend(SoftwareUse app)
    {
        var graph = new Grid { ColumnSpacing = 3 };
        int n = BinCount;
        long max = Math.Max(1, app.DurationByBin.Max());
        var paint = Brush(TimeInk(app.Category.Kind));
        var empty = Brush(Dark ? "364459" : "E1E9F5");
        var background = Brush(Dark ? "1D2636" : "F2F6FC");
        for (int i = 0; i < n; i++)
        {
            graph.ColumnDefinitions.Add(new());
            long value = app.DurationByBin[i];
            var column = new Border { Height = 52, Background = background, CornerRadius = new CornerRadius(3) };
            column.Child = new Border { Background = value > 0 ? paint : empty,
                Height = Math.Max(2, 52d * value / max), VerticalAlignment = VerticalAlignment.Bottom, CornerRadius = new CornerRadius(3) };
            string tip = SlotLabel(period, start, i) + "  ·  " + PreciseTime(value);
            ToolTipService.SetToolTip(column, tip);
            AutomationProperties.SetName(column, tip);
            Grid.SetColumn(column, i);
            graph.Children.Add(column);
        }
        var trend = Col(3);
        trend.Children.Add(graph);
        trend.Children.Add(Pair(Text(AxisLabel(period, start, 0), 11, false, Sub),
            Text(AxisLabel(period, start, n - 1), 11, false, Sub)));
        return trend;
    }
}
