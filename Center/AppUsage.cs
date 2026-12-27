using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    string appFilter = "", usageCategory = "", usageSelection = "";
    int usageSort;
    static long RankValue(SoftwareUse app, int sort) => sort switch
    {
        1 => app.Keys, 2 => app.Clicks, 3 => app.Entries, 4 => app.Longest, _ => app.Ms
    };

    void SelectUsageApp(SoftwareUse app)
    {
        usageSelection = app.Product.Key;
        usageCategory = appFilter = "";
        recentViews.RemoveAll(x => x.Id == 3);
        Go(3);
    }

    List<SoftwareUse> UsageMatches()
    {
        bool Match(string s) => s.Contains(appFilter, StringComparison.OrdinalIgnoreCase);
        return apps.Where(a => (usageCategory == "" || a.Category.Name == usageCategory) &&
            (appFilter == "" || Match(a.Product.Title) || Match(a.Category.Name) || a.Members.Any(m => Match(m.Image.Exe))))
            .OrderByDescending(a => RankValue(a, usageSort)).ThenByDescending(a => a.Ms).ToList();
    }

    void ApplicationDashboard()
    {
        string[] sorts = Loc.English ? ["Time", "Keys", "Clicks", "Switches", "Longest session"] :
            ["时长", "按键", "点击", "切入前台", "最长连续"];
        var categories = apps.GroupBy(a => a.Category.Name).OrderByDescending(g => g.Sum(a => a.Ms))
            .Select(g => g.Key).ToList();
        int index = categories.IndexOf(usageCategory);
        if (index < 0) usageCategory = "";
        categories.Insert(0, Loc.English ? "All categories" : "全部分类");
        var filter = new TextBox { PlaceholderText = Loc.T("搜索软件、进程或分类"), Text = appFilter, MaxLength = 120 };
        AutomationProperties.SetName(filter, filter.PlaceholderText);
        AutomationProperties.SetAutomationId(filter, "UsageFilter");
        var category = new ComboBox { ItemsSource = categories.ToArray(), SelectedIndex = index + 1,
            HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(category, Loc.T("软件分类"));
        AutomationProperties.SetAutomationId(category, "UsageCategory");
        var sort = new ComboBox { ItemsSource = sorts, SelectedIndex = usageSort, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(sort, Loc.English ? "Rank by" : "排行指标");
        AutomationProperties.SetAutomationId(sort, "UsageSort");
        var controls = Columns([sort, category], 2, true);
        var filters = Split(filter, controls);
        if (!narrow) filters.ColumnDefinitions[1].Width = new GridLength(Loc.English ? 352 : 296);
        var result = new Border();
        void Update()
        {
            sampleToggle = null;
            var shown = UsageMatches();
            if (shown.Count == 0)
            {
                result.Child = Panel("", Empty(apps.Count == 0 ? Loc.T("使用应用后将在这里显示排名") :
                    Loc.English ? "No apps match these filters" : "没有符合当前条件的应用"));
                return;
            }
            var selected = shown.Find(a => a.Product.Key == usageSelection) ?? shown[0];
            usageSelection = selected.Product.Key;
            var inspector = new Border { VerticalAlignment = VerticalAlignment.Top };
            Border? highlight = null;
            Border? inline = null;
            var selectedColor = Brush(Dark ? "243750" : "EAF3FF");
            long total = usageSort == 4 ? shown[0].Longest : shown.Sum(a => RankValue(a, usageSort));
            string title = Loc.English ? "Rank by " + sorts[usageSort].ToLowerInvariant() : sorts[usageSort] + "排行";
            var header = Pair(Text(title, 16, true), Text(TT($"{shown.Count:N0} 款", Loc.Count(shown.Count, "app", "apps")), 12, false, Sub));
            int position = shown.IndexOf(selected);
            UIElement Item(SoftwareUse app, int i)
            {
                long value = RankValue(app, usageSort);
                var amount = usageSort == 4 && app.SessionCount == 0 ? "—" :
                    usageSort is 0 or 4 ? Time(value) : value.ToString("N0");
                double share = total == 0 ? 0 : value / (double)total;
                var body = Col(5);
                string subtitle = app.Category.Name + "  ·  " + UsageLabel(app);
                if (position >= 16 && i == 0) subtitle = TT($"第 {position+1} 名", $"#{position+1}") + "  ·  " + subtitle;
                var line = SoftwareLine(app.Product, subtitle, amount, 28);
                body.Children.Add(line);
                var meter = Meter(share, TimeInk(app.Category.Kind), 4);
                meter.Margin = new Thickness(39, 0, 0, 0);
                meter.VerticalAlignment = VerticalAlignment.Center;
                if (usageSort == 4 || total == 0) body.Children.Add(meter);
                else
                {
                    var percent = Text($"{share:P1}", 11, false, Sub);
                    percent.Width = 49;
                    percent.TextAlignment = TextAlignment.Right;
                    ToolTipService.SetToolTip(percent, TT("占当前列表的比例", "Share of this list"));
                    body.Children.Add(Pair(meter, percent));
                }
                var row = new Border { CornerRadius = new CornerRadius(8) };
                var below = narrow ? new Border() : null;
                void Select()
                {
                    if (highlight == row)
                    {
                        if (inline == null) return;
                        inline.Child = null;
                        row.Background = null;
                        highlight = inline = null;
                        sampleToggle = null;
                        return;
                    }
                    if (highlight != null) highlight.Background = null;
                    if (inline != null) inline.Child = null;
                    highlight = row;
                    row.Background = selectedColor;
                    usageSelection = app.Product.Key;
                    sampleToggle = null;
                    var detail = UsageInspector(app);
                    if (below != null)
                    {
                        inline = below;
                        inline.Child = detail;
                    }
                    else inspector.Child = detail;
                    if (row.IsLoaded)
                    {
                        Reveal(detail, true);
                        if (narrow) row.StartBringIntoView();
                        else if (inspector.TransformToVisual(scroll).TransformPoint(default).Y < -20)
                            inspector.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0 });
                    }
                }
                var button = SoftwareButton(body, $"{app.Product.Title} · {sorts[usageSort]} · {amount}", Select);
                AutomationProperties.SetAutomationId(button, "UsageRow" + i);
                row.Child = button;
                if (app == selected) Select();
                if (below == null) return row;
                var host = Col(0);
                host.Children.Add(row);
                host.Children.Add(below);
                return host;
            }
            // A link from the timeline can point past the first batch. Pin
            // that row once without inflating a long list to reach it.
            if (position >= 16)
            {
                shown.RemoveAt(position);
                shown.Insert(0, selected);
            }
            var list = Batch(shown, 16, Item);
            var ranking = Panel("", header, list);
            result.Child = narrow ? ranking : Split(ranking, inspector);
        }
        Update();
        int request = 0;
        filter.TextChanged += (sender, _) =>
        {
            int ticket = ++request;
            var input = (TextBox)sender;
            input.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (ticket != request || !input.IsLoaded || closed || page != 3 || appFilter == input.Text.Trim()) return;
                appFilter = input.Text.Trim();
                Update();
            });
        };
        sort.SelectionChanged += (sender, _) =>
        {
            int value = ((ComboBox)sender).SelectedIndex;
            if (value < 0 || value == usageSort || page != 3 || closed) return;
            usageSort = value;
            usageSelection = "";
            Update();
        };
        category.SelectionChanged += (sender, _) =>
        {
            int value = ((ComboBox)sender).SelectedIndex;
            if (value < 0 || page != 3 || closed) return;
            usageCategory = value == 0 ? "" : categories[value];
            Update();
        };
        Add(Tiles((Loc.T("活跃应用"), ledger.ActiveCount.ToString("N0")), (Loc.T("前台使用时长"), Time(active)),
            (Loc.T("切入前台"), ledger.Entries.ToString("N0")), (Loc.T("最长连续"), Time(longest))),
            filters, result, Categories());
    }
}
