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
        var strip = RatioStrip(["左键", "右键", "中键"], [a[0], a[1], a[2]],
            [colors[0], colors[1], colors[2]], n => $"{n:N0} 次");
        return Panel("鼠标活动", strip,
            Columns([Kv("滚轮", $"{a[3] / 120d:N1} 格"), Kv("位移估算", $"{a[4]:N0} px")], 2, !tiny));
    }

    void Breakdown(string title, IEnumerable<SoftwareUse> selected, Func<SoftwareUse, long> amount)
    {
        var sorted = selected.Where(a => amount(a) > 0).OrderByDescending(amount).ToList();
        var body = Col(12);
        if (sorted.Count == 0) body.Children.Add(Empty("此时段没有前台使用记录。"));
        else
        {
            body.Children.Add(Kv("前台总时长", PreciseTime(sorted.Sum(amount))));
            body.Children.Add(Batch(sorted, 12, (app, _) =>
                SoftwareLine(app.Product, app.Category.Name + "  ·  " + app.Subtitle, PreciseTime(amount(app)))));
        }
        Info(title, body, "\uE823");
    }

    UIElement PurposePanel()
    {
        string[] labels = ["工作", "娱乐", "其他"];
        int[] kinds = [1, 2, 0];
        var totals = kinds.Select(k => apps.Where(a => a.Category.Kind == k).Sum(a => a.Ms)).ToArray();
        void Show(int i) => Breakdown(labels[i] + " · 应用明细", apps.Where(a => a.Category.Kind == kinds[i]), a => a.Ms);
        var caption = Pair(Text("时间分配", 16, true), Flat(Text("调整归属  ›", 13, true, Accent), () => Go(3), "展开应用后选择修改分类"));
        return Panel("", caption, RatioStrip(labels, totals, [colors[0], colors[1], Dark ? "8B9BB0" : "8FA6C3"], PreciseTime, Show),
            HeatmapNote("办公、开发、设计和学习默认计入工作。浏览和沟通等默认计入其他，可在应用排行中修改。", Sub));
    }

    UIElement ActivityHours()
    {
        var peak = ledger.Hours.Max();
        if (peak == 0) return Panel("24 小时活动", Empty("此时段没有前台使用记录。"));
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
        var hint = period == 0 ? "按本地时间统计" : "按本地小时汇总本期各天";
        return Panel("24 小时活动", track,
            HeatmapNote($"{hint}，点击查看应用。最活跃时段为 {peakAt:00}:00 – {peakAt + 1:00}:00，累计 {PreciseTime(peak)}。", Sub));
    }

    void InputHour(int hour, bool keyboard)
    {
        var list = usage.Where(x => Local(x.Stamp).Hour == hour)
            .GroupBy(x => x.Group)
            .Select(g => (App: g.Key, Value: g.Sum(x => keyboard ? x.Keys : x.Clicks)))
            .Where(x => x.Value > 0).OrderByDescending(x => x.Value).ToList();
        var panel = Col(12);
        if (list.Count == 0) panel.Children.Add(Empty("此时段没有输入记录。"));
        else
        {
            panel.Children.Add(Kv(keyboard ? "按键合计" : "点击合计", $"{list.Sum(g => g.Value):N0} 次"));
            panel.Children.Add(Batch(list, 12, (row, _) => SoftwareLine(row.App.Product, row.App.Subtitle, $"{row.Value:N0} 次")));
        }
        Info($"{hour:00}:00 – {hour + 1:00}:00 · " + (keyboard ? "键盘" : "鼠标"), panel, keyboard ? "\uE765" : "\uE962");
    }
}
