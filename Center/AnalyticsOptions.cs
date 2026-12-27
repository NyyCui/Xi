using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    static string[] MetricNames =>
        [Loc.T("下载"), Loc.T("上传"), Loc.T("磁盘写入"), Loc.T("切入前台"), Loc.T("网络流量"), Loc.T("平均键速"), Loc.T("深夜使用"), Loc.T("最长连续"), Loc.T("活跃应用"), Loc.T("专注估算")];
    string TypingSpeed => ledger.TypingMinutes == 0 ? "—" : (Loc.English ? $"{keys / (double)ledger.TypingMinutes:N1}/min" : $"{keys / (double)ledger.TypingMinutes:N1} 次/分");

    UIElement OverviewCards()
    {
        var names = MetricNames;
        var wrap = Col(9);
        wrap.Children.Add(Pair(Text(Loc.T("常用指标"), 16, true), Flat(Row(Icon("\uE713", 14, Accent),
            Text(Loc.T("自定义"), 13, true, Accent)), EditCards, Loc.T("选择四个指标并调整顺序"))));
        UIElement CardFor(int id)
        {
            (string value, int destination) = id switch
            {
                0 => (ledger.HasTraffic ? Size(downloaded) : "—", 5),
                1 => (ledger.HasTraffic ? Size(uploaded) : "—", 5),
                2 => (ledger.HasDisk ? Size(written) : "—", 6),
                3 => ((Loc.English ? $"{ledger.Entries:N0}" : $"{ledger.Entries:N0} 次"), 3),
                4 => (ledger.HasTraffic ? Size(downloaded + uploaded) : "—", 5),
                5 => (TypingSpeed, 2),
                6 => (Time(ledger.Night), 4),
                7 => (Time(longest), 4),
                8 => (ledger.ActiveCount + Loc.T(" 款"), 3),
                _ => (TimeValue(focus), 4)
            };
            var labels = Col(8);
            labels.Children.Add(Pair(Text(names[id], 13, false, Sub), Icon("\uE76C", 10, Sub)));
            labels.Children.Add(Text(value, value.Length > 10 ? 17 : 20, true));
            var button = SoftwareButton(labels, names[id] + Loc.T(" · 查看") + pages[destination], () =>
            {
                if (id == 9) ShowFocus();
                else if (id is 6 or 7) OpenTime(false);
                else Go(destination);
            });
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
        list.Children.Add(HeatmapNote(Loc.T("按从左到右的顺序选择四个不同的指标。"), Sub));
        var names = MetricNames;
        var inputs = AnalyticsPreferences.Cards(ini).Select((id, i) =>
        {
            var input = new ComboBox { ItemsSource = names, SelectedIndex = id,
                HorizontalAlignment = HorizontalAlignment.Stretch, Header = (Loc.English ? $"Slot {i + 1}" : $"位置 {i + 1}") };
            return input;
        }).ToArray();
        list.Children.Add(Columns(inputs, 2, !tiny));
        var message = HeatmapNote("", Dark ? "FFA8A8" : "BA2536");
        list.Children.Add(message);
        var reset = Btn(Loc.T("恢复默认"), () =>
        {
            var defaults = AnalyticsPreferences.Defaults;
            for (int i = 0; i < inputs.Length; i++) inputs[i].SelectedIndex = defaults[i];
            message.Text = "";
        });
        var save = Btn(Loc.T("保存"), () =>
        {
            var ids = inputs.Select(c => c.SelectedIndex).ToArray();
            if (ids.Distinct().Count() < 4) { message.Text = Loc.T("有指标重复，请重新选择。"); return; }
            if (!AnalyticsPreferences.SetCards(ini, ids)) { message.Text = Loc.T("保存失败，请检查目录写入权限。"); return; }
            DismissDialogThen(() => { ClearViews(); Draw(); });
        }, true);
        list.Children.Add(Pair(reset, save));
        Info(Loc.T("自定义总览"), list, "\uECA5");
    }

    void EditCategory(SoftwareUse app)
    {
        var body = Col(14);
        body.Children.Add(SoftwareLine(app.Product, app.Subtitle, ""));
        var name = new TextBox { Header = Loc.T("分类名称"), MaxLength = 16, Text = app.Category.Name, PlaceholderText = Loc.T("例如：学习、影音") };
        var purpose = new ComboBox { Header = Loc.T("时间分析归属"), ItemsSource = new string[] { Loc.T("其他"), Loc.T("工作"), Loc.T("娱乐") },
            HorizontalAlignment = HorizontalAlignment.Stretch, SelectedIndex = app.Category.Kind };
        var choices = new[] { "工作", "娱乐", "学习", "沟通", "浏览", "其他" };
        body.Children.Add(name);
        body.Children.Add(Columns(choices.Select(label =>
        {
            var b = Btn(Loc.T(label), () =>
            {
                name.Text = Loc.T(label);
                purpose.SelectedIndex = AppCategory.Default(label).Kind;
            });
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            return (UIElement)b;
        }).ToArray(), tiny ? 2 : 3, true));
        body.Children.Add(purpose);
        body.Children.Add(HeatmapNote(Loc.T("更改会同步到该应用的历史记录。"), Sub));
        var message = HeatmapNote("", Dark ? "FFA8A8" : "BA2536");
        body.Children.Add(message);
        void Apply(AppCategory? category)
        {
            if (category is { } c && (c.Name.Length is < 1 or > 16 || c.Name.Any(char.IsControl) || c.Kind < 0))
            {
                message.Text = Loc.T("请输入 1 至 16 个字符的分类名称，并选择归属。");
                return;
            }
            if (!AnalyticsPreferences.SetCategory(ini, app, category)) { message.Text = Loc.T("保存失败，请检查目录写入权限。"); return; }
            DismissDialogThen(() =>
            {
                // Keep the edited app visible if it no longer matches its old category.
                if (page == 3)
                {
                    usageSelection = app.Product.Key;
                    usageCategory = "";
                    if (!app.Product.Title.Contains(appFilter, StringComparison.OrdinalIgnoreCase) &&
                        !app.Members.Any(m => m.Image.Exe.Contains(appFilter, StringComparison.OrdinalIgnoreCase)))
                        appFilter = "";
                }
                ResetLedger();
                Draw();
            });
        }
        body.Children.Add(Pair(Btn(Loc.T("恢复自动分类"), () => Apply(null)),
            Btn(Loc.T("保存"), () => Apply(new AppCategory(name.Text.Trim(), purpose.SelectedIndex)), true)));
        Info(Loc.T("软件分类"), body, "\uE8EC");
    }
}
