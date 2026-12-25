using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Xi;

public partial class App
{
    static Grid Leading(UIElement icon, FrameworkElement body)
    {
        var grid = new Grid { ColumnSpacing = 11 };
        grid.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new());
        grid.Children.Add(icon);
        Grid.SetColumn(body, 1);
        grid.Children.Add(body);
        return grid;
    }
    static string PreciseTime(long ms) => ms switch
    {
        0 => "0 秒",
        < 1000 => "< 1 秒",
        < 60000 => $"{ms / 1000} 秒",
        < 3600000 => $"{ms / 60000} 分 {ms / 1000 % 60} 秒",
        _ => $"{ms / 3600000} 时 {ms / 60000 % 60} 分 {ms / 1000 % 60} 秒"
    };

    Grid SoftwareLine(Software product, string subtitle, string value, int size = 28)
    {
        var labels = Col(1);
        labels.Children.Add(Text(product.Title, 14, true));
        if (subtitle != "") labels.Children.Add(Text(subtitle, 12, false, Sub));
        var row = Leading(SoftwareIcon(product.Path, product.Title, size), Pair(labels, Text(value, 13, true)));
        ToolTipService.SetToolTip(row, product.Title + "  ·  " + subtitle + "  " + value);
        return row;
    }
    Button SoftwareButton(UIElement row, string name, Action action)
    {
        var b = Flat(row, action, name);
        b.HorizontalAlignment = b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        b.Padding = new Thickness(5, 5, 5, 5);
        b.CornerRadius = new CornerRadius(7);
        return b;
    }

    // Build member rows on the first click, and release them when folded.
    StackPanel Disclosure(UIElement header, string name, Func<UIElement> details, string? key=null)
    {
        var outer = Col(3);
        var arrow = Icon("\uE70D", 12, Sub);
        var toggle = new Microsoft.UI.Xaml.Controls.Primitives.ToggleButton
        {
            Content = Pair(header, arrow),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
            Padding = new Thickness(6, 7, 6, 7), CornerRadius = new CornerRadius(7)
        };
        foreach (string state in new[] { "Checked", "CheckedPointerOver", "CheckedPressed" })
        {
            toggle.Resources["ToggleButtonBackground" + state] = Brush(Dark ? "2E405B" : "E7F0FE");
            toggle.Resources["ToggleButtonForeground" + state] = Brush(Dark ? "F1F5FF" : "182B45");
        }
        AutomationProperties.SetName(toggle, name + "，进程明细");
        ToolTipService.SetToolTip(toggle, name + " · 展开或收起明细");
        if (test && page == 3 && sampleToggle == null) sampleToggle = toggle;
        toggle.Checked += (sender, _) =>
        {
            if (sender is not FrameworkElement { Parent: StackPanel container } || container.Children.Count > 1) return;
            if(key!=null) openGroups.Add(key);
            arrow.Glyph = "\uE70E";
            var view = new Border
            {
                Child = details(), CornerRadius = new CornerRadius(8),
                Background = Brush(Dark ? "1D2636" : "F2F6FC"), Padding = new Thickness(12, 10, 12, 10)
            };
            container.Children.Add(view);
            Reveal(view, true);
        };
        toggle.Unchecked += (sender, _) =>
        {
            if(key!=null) openGroups.Remove(key);
            arrow.Glyph = "\uE70D";
            if (sender is FrameworkElement { Parent: StackPanel container } && container.Children.Count > 1) container.Children.RemoveAt(1);
        };
        outer.Children.Add(toggle);
        if(key!=null && openGroups.Contains(key)) toggle.IsChecked=true;
        return outer;
    }
    Microsoft.UI.Xaml.Controls.Primitives.ToggleButton? sampleToggle;
    static string UsageLabel(SoftwareUse a)
    {
        if (!a.Product.Title.Equals(a.Members[0].Image.Exe, StringComparison.OrdinalIgnoreCase)) return a.Subtitle;
        var directory = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(a.Product.Path));
        var source = string.IsNullOrEmpty(directory) ? "未识别软件" : "所在目录 · " + directory;
        return a.Members.Count > 1 ? source + "  ·  " + a.Members.Count + " 项明细" : source;
    }

    UIElement Batch<T>(IReadOnlyList<T> values, int limit, Func<T, int, UIElement> render)
    {
        var list = Col(4);
        int next = 0;
        void More(StackPanel target)
        {
            if (next > 0) target.Children.RemoveAt(target.Children.Count - 1);
            int end = Math.Min(values.Count, next + limit);
            for (; next < end; next++) target.Children.Add(render(values[next], next));
            if (next >= values.Count) return;
            var more = new Button { Content = Text($"加载更多  ·  还有 {values.Count - next} 项", 13, false, Accent),
                Style = (Style)Resources["SubtleButtonStyle"] };
            more.Click += (sender, _) =>
            {
                if (sender is FrameworkElement { Parent: StackPanel parent } && next < values.Count) More(parent);
            };
            target.Children.Add(more);
        }
        More(list);
        return list;
    }

    UIElement Ranking(string filter = "")
    {
        sampleToggle = null;
        bool compactList = page == 0;
        var shown = compactList ? apps.Where(a => a.Ms > 0).Take(4).ToList() : apps;
        if (filter.Length > 0)
        {
            bool Match(string s) => s.Contains(filter, StringComparison.OrdinalIgnoreCase);
            shown = shown.Where(a => Match(a.Product.Title) || Match(a.Category.Name)
                || a.Members.Any(m => Match(m.Image.Exe))).ToList();
            if (shown.Count == 0) return Empty("没有匹配的软件，请尝试其他关键词。");
        }
        if (shown.Count == 0) return Empty("使用应用后将在这里显示排名");
        return Batch(shown, 24, (a, i) =>
        {
            var body = Col(5);
            var subtitle = compactList ? UsageLabel(a) : a.Category.Name + "  ·  " + UsageLabel(a);
            var summary = SoftwareLine(a.Product, subtitle, Time(a.Ms), compactList ? 25 : 30);
            body.Children.Add(summary);
            var meter = Meter(a.Ms * 1d / Math.Max(1, apps[0].Ms), colors[i % colors.Length], 4);
            meter.Margin = new Thickness(compactList ? 36 : 41, 0, 0, 0);
            body.Children.Add(meter);
            string label = a.Product.Title + " · " + PreciseTime(a.Ms);
            if (compactList) return SoftwareButton(body, label, () => AppInfo(a));
            return Disclosure(body, label, () =>
            {
                var detail = Col(10);
                detail.Children.Add(Kv("键盘 / 点击", $"{a.Keys:N0} / {a.Clicks:N0}"));
                detail.Children.Add(Kv("切入前台", $"{a.Entries:N0} 次"));
                if (a.Product != SoftwareCatalog.Unknown)
                {
                    var edit = Btn(Row(Icon("\uE8EC", 14, Sub), Text("修改分类", 13)), () => EditCategory(a));
                    var limit = UsageLimitButton(a);
                    edit.HorizontalAlignment = limit.HorizontalAlignment = HorizontalAlignment.Stretch;
                    edit.HorizontalContentAlignment = limit.HorizontalContentAlignment = HorizontalAlignment.Center;
                    detail.Children.Add(Columns([edit, limit], 2, !tiny));
                }
                detail.Children.Add(MemberList(a.Members));
                detail.Children.Add(Flat(Text("完整使用详情  ›", 13, true, Accent), () => AppInfo(a), "查看完整使用详情"));
                return detail;
            },a.Product.Key);
        });
    }
    UIElement MemberList(IReadOnlyList<ProcessUse> members)
    {
        return Batch(members, 8, (m, _) =>
        {
            var block = Col(4);
            var title = Text(m.Image.Label, 13, true);
            title.TextWrapping = TextWrapping.Wrap;
            if (m.Image.Software.Path is { } path) ToolTipService.SetToolTip(title, path);
            var line = Pair(title, Text(PreciseTime(m.Ms), 12, true));
            block.Children.Add(line);
            var sub = Text($"按键 {m.Keys:N0}   ·   点击 {m.Clicks:N0}   ·   切入 {m.Entries:N0} 次", 12, false, Sub);
            sub.TextWrapping = TextWrapping.Wrap;
            block.Children.Add(sub);
            if (m.Image.Born > 0 && m.Image.Born < 2650467743999999999L)
                block.Children.Add(Text("启动于 " + DateTime.FromFileTime(m.Image.Born).ToString("yyyy-MM-dd HH:mm:ss"), 11, false, Sub));
            block.Padding = new Thickness(0, 5, 0, 5);
            return block;
        });
    }

    // A manual refresh can flush the same minute multiple times. Group by
    // displayed minute and software, consistent with the usage sparkline.
    IEnumerable<(long Stamp, SoftwareUse App, long Ms, string Detail)> Recent(SoftwareUse? only, int limit)
    {
        IEnumerable<SoftwareUse> products = only == null ? apps : [only];
        var recent = products.SelectMany(app => app.RecentMinutes.Select(x => (app, x)))
            .OrderByDescending(row => row.x.Stamp).Take(limit);
        foreach (var (app, sample) in recent)
            yield return (sample.Stamp, app, sample.Ms, sample.Source?.Image.Exe ?? "多个进程");
    }
    UIElement RecentSoftware()
    {
        var list = Col(3);
        foreach (var sample in Recent(null, 30))
        {
            string when = Local(sample.Stamp).ToString("MM-dd HH:mm");
            var line = SoftwareLine(sample.App.Product, when + "  ·  " + sample.Detail, Time(sample.Ms), 24);
            list.Children.Add(SoftwareButton(line, sample.App.Product.Title + " · " + when, () => AppInfo(sample.App)));
        }
        if (list.Children.Count == 0) list.Children.Add(Empty());
        return Panel("最近前台记录", list);
    }
    void HourlySoftware(int hour)
    {
        var rows = usage.Where(x => x.Ms > 0 && Local(x.Stamp).Hour == hour).GroupBy(x => x.Group)
            .OrderByDescending(g => g.Sum(x => x.Ms)).ToList();
        var panel = Col(10);
        panel.Children.Add(Kv("前台总时长", PreciseTime(rows.Sum(g => g.Sum(x => x.Ms)))));
        panel.Children.Add(Batch(rows, 12, (group, _) =>
        {
            var app = group.Key;
            var members = group.GroupBy(x => x.Member).Select(items =>
            {
                var m = new ProcessUse(items.Key.Image);
                foreach (var x in items) m.Add(x.Ms, x.Keys, x.Clicks, x.Entries);
                return m;
            }).OrderByDescending(x => x.Ms).ToList();
            string sub = members.Count == 1 ? members[0].Image.Exe : members.Count + " 项进程记录";
            return Disclosure(SoftwareLine(app.Product, sub, PreciseTime(group.Sum(x => x.Ms))), app.Product.Title, () => MemberList(members));
        }));
        Info($"{hour:00}:00 · 应用使用", panel);
    }

    UIElement MainSoftware()
    {
        var a = apps.FirstOrDefault(x => x.Ms > 0 && x.Product != SoftwareCatalog.Unknown);
        if (a == null) return Kv("使用最多", "—");
        var item = SoftwareButton(SoftwareLine(a.Product, UsageLabel(a), Time(a.Ms)), a.Product.Title, () => AppInfo(a));
        return Leading(Text("使用最多", 14, false, Sub), item);
    }
}
