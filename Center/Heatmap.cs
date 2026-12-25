using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Data.Sqlite;

namespace Xi;

public partial class App
{
    static TextBlock HeatmapNote(string value, string ink)
    {
        var text = Text(value, 12, false, ink);
        text.TextWrapping = TextWrapping.Wrap;
        text.TextTrimming = TextTrimming.None;
        return text;
    }

    UIElement HeatmapPanel()
    {
        bool keyboard = Opt("Keys", 1) != 0, enabled = Opt("Heat") != 0;
        var data = new HeatmapData();
        try
        {
            foreach (var row in Query(HeatmapData.Query, HeatmapData.Day(start), HeatmapData.Day(end)))
                data.Add((int)L(row[0]), L(row[1]));
        }
        catch (SqliteException)
        {
            return Panel("按键热力图", HeatmapNote("暂时无法读取键位统计。", Sub), Btn("重新读取", Refresh));
        }
        bool past = end <= DateTime.Today;
        var toggle = new ToggleSwitch
        {
            IsOn = enabled, IsEnabled = keyboard || enabled, OnContent = "开", OffContent = "关", MinWidth = 84
        };
        AutomationProperties.SetName(toggle, "按日记录键位频次");
        toggle.Toggled += (sender, _) =>
        {
            if (closed || moving) return;
            bool on = ((ToggleSwitch)sender).IsOn;
            Save("Heat", on ? 1 : 0);
            if ((Opt("Heat") != 0) != on) Info("按键热力图", Text("设置未保存，请检查数据目录的写入权限。"));
            Refresh();
        };

        var body = Col(10);
        body.Children.Add(Pair(Text("按键热力图", 16, true), toggle));
        var global = Col(10);
        var status = data.Status(keyboard, enabled, past);
        if (data.Total > 0)
        {
            var summary = keyboard && enabled ? status : $"{status} · {data.Total:N0} 次";
            global.Children.Add(HeatmapNote(summary, Sub));
            global.Children.Add(HeatmapGrid(data));
            string scale = Dark ? "颜色越亮" : "颜色越深";
            global.Children.Add(HeatmapNote(scale + "，频次越高。悬停或点击查看次数。左右修饰键与回车分别合并，其他键含扩展功能键。开启前的按键无法补算。", Sub));
        }
        else
        {
            var message = Col(7);
            var headline = Text(status, 14, true);
            headline.TextWrapping = TextWrapping.Wrap;
            message.Children.Add(headline);
            string note = !keyboard ? "请先在设置的「本机统计」中开启键盘次数。"
                : !enabled ? "键盘总数和键位分布分开记录。开启后仅在本机按天累计各键次数，不保存输入顺序。"
                : past ? "当前仅能查看已记录的日期。" : "输入后点击刷新即可查看。统计中心不会自动刷新。";
            message.Children.Add(HeatmapNote(note + "此前的按键总数无法还原键位分布。", Sub));
            global.Children.Add(new Border
            {
                Background = Brush(Dark ? "202C40" : "F2F7FF"), CornerRadius = new CornerRadius(9),
                Padding = new Thickness(14), Child = Leading(Icon("\uE765", 20, Accent), message)
            });
        }
        AddAppHeatPicker(body,global,keyboard,enabled);
        if (!keyboard) body.Children.Add(Btn("前往本机统计", () =>
        {
            settingsSection = 3;
            settingsQuery = "";
            Go(11);
            root.DispatcherQueue.TryEnqueue(() =>
            {
                if (closed || page != 11) return;
                scroll.UpdateLayout();
                scroll.ChangeView(null, scroll.ScrollableHeight, null, true);
            });
        }));
        else if (enabled && !past) body.Children.Add(Flat(Row(Icon("\uE72C", 13, Accent), Text("刷新统计", 13, true, Accent)), Refresh, "刷新统计"));
        else if (past && enabled && data.Total == 0) body.Children.Add(Btn("回到今天", () => { day = DateTime.Today; period = 0; Draw(); }));
        return Panel("", body);
    }

    UIElement HeatmapGrid(HeatmapData data)
    {
        var keyboard = Col(5);
        keyboard.MinWidth = 604;
        string[] shades = Dark ? ["303D54", "234A7D", "205BA1", "1666C8", "1475D8"]
                               : ["EDF2FA", "D4E6FF", "93C4FF", "3275CF", "0659BC"];
        var all = HeatmapData.Layout.Concat(HeatmapData.Auxiliary).SelectMany(row => row);
        string Detail(HeatmapData.Cap cap)
        {
            string label = cap.Code is >= 96 and <= 111 ? "小键盘 " + cap.Name.Replace("小 ", "") : cap.Name;
            long n = data[cap.Code];
            return $"{label}   ·   {n:N0} 次   ·   {n / (double)data.Total:P1}";
        }
        var peak = all.MaxBy(k => data[k.Code]);
        var selected = Text("最高频   " + Detail(peak), 13, true, Accent);
        Grid KeysRow(HeatmapData.Cap[] caps)
        {
            var row = new Grid { ColumnSpacing = 4 };
            foreach (var cap in caps)
            {
                long count = data[cap.Code];
                // Square-root scale keeps less frequent keys distinguishable.
                int level = (int)Math.Ceiling(4 * Math.Sqrt((double)count / data.MaxKey));
                var label = Text(cap.Name, 12, true, level == 0 ? Sub : Dark || level >= 3 ? "FFFFFF" : "14335C");
                label.HorizontalAlignment = HorizontalAlignment.Center;
                var key = new Border
                {
                    Height = 34, CornerRadius = new CornerRadius(6), Child = label, Background = Brush(shades[level])
                };
                string detail = Detail(cap);
                ToolTipService.SetToolTip(key, detail);
                AutomationProperties.SetName(key, detail);
                key.Tag="Xi.Action"; key.Tapped += (_, _) => selected.Text = detail;
                row.ColumnDefinitions.Add(new() { Width = new GridLength(cap.Units, GridUnitType.Star) });
                Grid.SetColumn(key, row.Children.Count);
                row.Children.Add(key);
            }
            return row;
        }
        foreach (var caps in HeatmapData.Layout) keyboard.Children.Add(KeysRow(caps));
        keyboard.Children.Add(new Border { Height = 3 });
        foreach (var caps in HeatmapData.Auxiliary) keyboard.Children.Add(KeysRow(caps));
        var result = Col(10);
        result.Children.Add(new ScrollViewer
        {
            Content = keyboard, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Enabled, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollMode = ScrollMode.Disabled,
            IsTabStop = false, Padding = new Thickness(0, 0, 0, narrow ? 12 : 0)
        });
        result.Children.Add(selected);
        return result;
    }
}
