using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    static readonly string[] MetricNames =
        ["下载", "上传", "磁盘写入", "切入前台", "网络流量", "平均键速", "深夜使用", "最长连续", "活跃应用", "专注估算"];
    string TypingSpeed => ledger.TypingMinutes == 0 ? "—" : $"{keys / (double)ledger.TypingMinutes:N1} 次/分";

    UIElement OverviewCards()
    {
        var wrap = Col(9);
        wrap.Children.Add(Pair(Text("常用指标", 16, true), Flat(Row(Icon("\uE713", 14, Accent),
            Text("自定义", 13, true, Accent)), EditCards, "选择四个指标并调整顺序")));
        UIElement CardFor(int id)
        {
            (string value, int destination) = id switch
            {
                0 => (ledger.HasTraffic ? Size(downloaded) : "—", 5),
                1 => (ledger.HasTraffic ? Size(uploaded) : "—", 5),
                2 => (ledger.HasDisk ? Size(written) : "—", 6),
                3 => ($"{ledger.Entries:N0} 次", 3),
                4 => (ledger.HasTraffic ? Size(downloaded + uploaded) : "—", 5),
                5 => (TypingSpeed, 2),
                6 => (Time(ledger.Night), 4),
                7 => (Time(longest), 4),
                8 => (ledger.ActiveCount + " 款", 3),
                _ => (Time(focus), 4)
            };
            var labels = Col(8);
            labels.Children.Add(Pair(Text(MetricNames[id], 13, false, Sub), Icon("\uE76C", 10, Sub)));
            labels.Children.Add(Text(value, value.Length > 10 ? 17 : 20, true));
            var button = SoftwareButton(labels, MetricNames[id] + " · 查看" + pages[destination], () => Go(destination));
            button.Padding = new Thickness(14, 12, 14, 12);
            return new Border { Child = button, CornerRadius = new CornerRadius(10), Background = Brush(Card),
                BorderThickness = new Thickness(1), BorderBrush = Brush(DetailLine) };
        }
        wrap.Children.Add(Columns(AnalyticsPreferences.Cards(ini).Select(CardFor).ToArray(), 4));
        return wrap;
    }

    void EditCards()
    {
        var list = Col(12);
        list.Children.Add(HeatmapNote("按从左到右的顺序选择四个不同的指标。", Sub));
        var inputs = AnalyticsPreferences.Cards(ini).Select((id, i) =>
        {
            var input = new ComboBox { ItemsSource = MetricNames, SelectedIndex = id,
                HorizontalAlignment = HorizontalAlignment.Stretch, Header = $"位置 {i + 1}" };
            return input;
        }).ToArray();
        list.Children.Add(Columns(inputs, 2, !tiny));
        var message = HeatmapNote("", Dark ? "FFA8A8" : "BA2536");
        list.Children.Add(message);
        var reset = Btn("恢复默认", () =>
        {
            var defaults = AnalyticsPreferences.Defaults;
            for (int i = 0; i < inputs.Length; i++) inputs[i].SelectedIndex = defaults[i];
            message.Text = "";
        });
        var save = Btn("保存", () =>
        {
            var ids = inputs.Select(c => c.SelectedIndex).ToArray();
            if (ids.Distinct().Count() < 4) { message.Text = "有指标重复，请重新选择。"; return; }
            if (!AnalyticsPreferences.SetCards(ini, ids)) { message.Text = "保存失败，请检查目录写入权限。"; return; }
            openDialog?.Hide();
            ClearViews(); Draw();
        }, true);
        list.Children.Add(Pair(reset, save));
        Info("自定义总览", list, "\uECA5");
    }

    void EditCategory(SoftwareUse app)
    {
        var body = Col(14);
        body.Children.Add(SoftwareLine(app.Product, app.Subtitle, ""));
        var name = new TextBox { Header = "分类名称", MaxLength = 16, Text = app.Category.Name, PlaceholderText = "例如：学习、影音" };
        var purpose = new ComboBox { Header = "时间分析归属", ItemsSource = new string[] { "其他", "工作", "娱乐" },
            HorizontalAlignment = HorizontalAlignment.Stretch, SelectedIndex = app.Category.Kind };
        var choices = new[] { "工作", "娱乐", "学习", "沟通", "浏览", "其他" };
        body.Children.Add(name);
        body.Children.Add(Columns(choices.Select(label =>
        {
            var b = Btn(label, () =>
            {
                name.Text = label;
                purpose.SelectedIndex = AppCategory.Default(label).Kind;
            });
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            return (UIElement)b;
        }).ToArray(), tiny ? 2 : 3, true));
        body.Children.Add(purpose);
        body.Children.Add(HeatmapNote("对该软件的所有进程和历史统计生效。名称用于软件分类，归属用于工作和娱乐占比。", Sub));
        var message = HeatmapNote("", Dark ? "FFA8A8" : "BA2536");
        body.Children.Add(message);
        void Apply(AppCategory? category)
        {
            if (category is { } c && (c.Name.Length is < 1 or > 16 || c.Name.Any(char.IsControl) || c.Kind < 0))
            {
                message.Text = "请输入 1 至 16 个字符的分类名称，并选择归属。";
                return;
            }
            if (!AnalyticsPreferences.SetCategory(ini, app, category)) { message.Text = "保存失败，请检查目录写入权限。"; return; }
            openDialog?.Hide();
            ClearViews(); Draw();
        }
        body.Children.Add(Pair(Btn("恢复自动分类", () => Apply(null)),
            Btn("保存", () => Apply(new AppCategory(name.Text.Trim(), purpose.SelectedIndex)), true)));
        Info("软件分类", body, "\uE8EC");
    }

    string appFilter = "";
    UIElement SearchableRanking()
    {
        var results = new Border { Child = Ranking(appFilter) };
        var filter = new TextBox { PlaceholderText = "搜索软件、进程或分类", Text = appFilter, MaxLength = 120 };
        AutomationProperties.SetName(filter, "搜索软件、进程或分类");
        // Coalesce successive keystrokes without a timer or an extra database read.
        int request = 0;
        filter.TextChanged += (sender, _) =>
        {
            int ticket = ++request;
            var input = (TextBox)sender;
            var query = input.Text.Trim();
            input.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (ticket != request || !input.IsLoaded || closed || page != 3 || query == appFilter) return;
                appFilter = query;
                results.Child = Ranking(query);
            });
        };
        return Panel("前台使用排行", filter, results);
    }
}
