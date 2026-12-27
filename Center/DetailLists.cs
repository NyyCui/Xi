using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Xi;

public partial class App
{
    UIElement DetailMembers(SoftwareUse app, bool slim)
    {
        var panel = Col(0);
        Grid Line(FrameworkElement process, string keys, string clicks, string entries, string duration, long? ms = null)
        {
            var grid = new Grid { ColumnSpacing = 9, Padding = new Thickness(0, 0, 1, 0) };
            grid.ColumnDefinitions.Add(new());
            grid.Children.Add(process);
            void Value(string value, double width, bool time = false)
            {
                var field = Col(4);
                field.VerticalAlignment = VerticalAlignment.Center;
                var text = Text(value, ms == null ? 12 : 13, time && ms != null, ms == null ? Sub : null);
                text.HorizontalAlignment = HorizontalAlignment.Right;
                if (ms != null) ToolTipService.SetToolTip(text, value);
                field.Children.Add(text);
                if (time && ms != null && app.Ms > 0)
                {
                    var meter = Meter(ms.Value / (double)app.Ms, Dark ? "63B4FF" : "4994F6", 3);
                    field.Children.Add(meter);
                }
                Grid.SetColumn(field, grid.ColumnDefinitions.Count);
                grid.ColumnDefinitions.Add(new() { Width = new GridLength(width) });
                grid.Children.Add(field);
            }
            if (!slim)
            {
                Value(keys, 64);
                Value(clicks, 58);
                Value(entries, 53);
            }
            Value(duration, slim ? 97 : 113, true);
            return grid;
        }
        if (!slim)
        {
            var header = Line(Text(Loc.T("进程名称"), 12, false, Sub), Loc.T("按键"), Loc.T("点击"), Loc.T("切入"), Loc.T("使用时长"));
            header.Margin = new Thickness(0, 3, 0, 7);
            panel.Children.Add(header);
        }
        panel.Children.Add(Batch(app.Members, 12, (m, index) =>
        {
            var image = m.Image;
            var info = Col(3);
            var name = Text(string.IsNullOrEmpty(image.Exe) ? Loc.T("未记录进程") : image.Exe, 14, true);
            ToolTipService.SetToolTip(name, image.Software.Path ?? image.Label);
            info.Children.Add(name);
            string source = image.Pid > 0 ? $"PID {image.Pid}" : image.Exe == "" ? Loc.T("无进程信息") : Loc.T("历史汇总");
            if (image.Born > 0 && image.Born < 2650467743999999999L)
            {
                var started = DateTime.FromFileTime(image.Born);
                source += (Loc.English ? $"  ·  Started {started:MM-dd HH:mm:ss}" : $"  ·  {started:MM-dd HH:mm:ss} 启动");
                ToolTipService.SetToolTip(info, (Loc.English ? $"PID {image.Pid}  ·  Started {started:yyyy-MM-dd HH:mm:ss}" : $"PID {image.Pid}  ·  {started:yyyy-MM-dd HH:mm:ss} 启动"));
            }
            info.Children.Add(Text(source, 11, false, Sub));
            var row = Col(4);
            row.Children.Add(Line(info, $"{m.Keys:N0}", $"{m.Clicks:N0}", $"{m.Entries:N0}", PreciseTime(m.Ms), m.Ms));
            if (slim)
            {
                var sub = Text((Loc.English ? $"Keys {m.Keys:N0}    Clicks {m.Clicks:N0}    Switches {m.Entries:N0}" : $"按键 {m.Keys:N0}    点击 {m.Clicks:N0}    切入 {m.Entries:N0} 次"), 12, false, Sub);
                sub.TextWrapping = TextWrapping.Wrap;
                row.Children.Add(sub);
            }
            return new Border
            {
                Padding = new Thickness(0, 9, 0, 9), Child = row,
                BorderBrush = Brush(DetailLine), BorderThickness = new Thickness(0, index == 0 ? 0 : 1, 0, 0)
            };
        }));
        return panel;
    }

    UIElement DetailHistory(SoftwareUse app)
    {
        var recent = Recent(app, 12).ToList();
        if (recent.Count == 0) return Empty(Loc.T("这个时段还没有前台使用记录。"));
        long peak = Math.Max(1L, recent.Max(x => x.Ms));
        var panel = Col(13);
        panel.Children.Add(Text(Loc.T("最近的活跃时段  ·  按分钟采样"), 12, false, Sub));
        foreach (var point in recent)
        {
            var when = Text(Local(point.Stamp).ToString("MM-dd HH:mm"), 13);
            when.Width = 90;
            var bar = Meter(point.Ms / (double)peak, Dark ? "64B9FF" : "4490F1", 5);
            bar.VerticalAlignment = VerticalAlignment.Center;
            var value = Text(PreciseTime(point.Ms), 13, true);
            value.Width = 80;
            value.TextAlignment = TextAlignment.Right;
            panel.Children.Add(Pair(Leading(when, bar), value));
        }
        return panel;
    }

    UIElement RunningRows(ResourceGroup group, bool slim)
    {
        Grid RowOf(FrameworkElement name, string cpu, string read, string write, string memory, bool heading)
        {
            var line = new Grid { ColumnSpacing = 10, Padding = new Thickness(0, 5, 0, 5) };
            line.ColumnDefinitions.Add(new());
            line.Children.Add(name);
            void Number(string value, double width, bool bold = false)
            {
                var cell = Text(value, heading ? 12 : 13, bold && !heading, heading ? Sub : null);
                cell.TextAlignment = TextAlignment.Right;
                Grid.SetColumn(cell, line.ColumnDefinitions.Count);
                line.ColumnDefinitions.Add(new() { Width = new GridLength(width) });
                line.Children.Add(cell);
                ToolTipService.SetToolTip(cell, value);
            }
            if (!slim)
            {
                Number(cpu, 70);
                Number(read, 78);
                Number(write, 78);
            }
            Number(memory, 87, true);
            return line;
        }
        var table = Col(0);
        if (!slim)
            table.Children.Add(RowOf(Text(Loc.T("进程名称"), 12, false, Sub), Loc.T("CPU 时间"), Loc.T("累计读取"), Loc.T("累计写入"), Loc.T("工作集"), true));
        table.Children.Add(Batch(group.Members, 12, (r, index) =>
        {
            var label = Col(1);
            label.Children.Add(Text(r.Image.Exe, 13, true));
            label.Children.Add(Text($"PID {r.Image.Pid}", 11, false, Sub));
            ToolTipService.SetToolTip(label, r.Image.Software.Path ?? r.Image.Label);
            var entry = Col(1);
            entry.Children.Add(RowOf(label, Time(r.Cpu), Size(r.Read), Size(r.Written), Size(r.Ram), false));
            if (slim)
            {
                var details = Text((Loc.English ? $"CPU {Time(r.Cpu)}   ·   Read {Size(r.Read)}   ·   Write {Size(r.Written)}" : $"CPU {Time(r.Cpu)}   ·   读 {Size(r.Read)}   ·   写 {Size(r.Written)}"), 12, false, Sub);
                details.TextWrapping = TextWrapping.Wrap;
                entry.Children.Add(details);
            }
            return new Border { Child = entry, BorderBrush = Brush(DetailLine), BorderThickness = new Thickness(0, index == 0 ? 0 : 1, 0, 0) };
        }));
        return table;
    }

    async Task CurrentProcesses(Software product, StackPanel host, bool slim)
    {
        host.Children.Clear();
        host.Children.Add(Empty(Loc.T("正在读取本机进程…")));
        try
        {
            var sample = await CurrentMachine();
            if (closed) return;
            if (!host.IsLoaded) { host.Children.Clear(); return; }
            var group = sample.Groups.FirstOrDefault(g => g.Product.Key.Equals(product.Key, StringComparison.OrdinalIgnoreCase));
            var refresh = Flat(Icon("\uE72C", 13), () => _ = CurrentProcesses(product, host, slim), Loc.T("刷新当前进程"));
            host.Children.Clear();
            string status = group == null ? Loc.T("当前运行进程") : (Loc.English ? Loc.Count(group.Members.Length,"process","processes") + $"   ·   Working set {Size(group.Ram)}" : $"{group.Members.Length} 个进程   ·   工作集 {Size(group.Ram)}");
            if (group != null && !slim) status += $"   ·   CPU {Time(group.Cpu)}";
            var heading = Text(status, 13, true);
            host.Children.Add(Pair(heading, refresh));
            if (group != null) ToolTipService.SetToolTip(heading, (Loc.English ? $"Read {Size(group.Read)}   ·   Written {Size(group.Written)}" : $"累计读取 {Size(group.Read)}   ·   累计写入 {Size(group.Written)}"));
            host.Children.Add(group == null ? Empty(Loc.T("当前未发现可访问的对应进程。")) : RunningRows(group, slim));
        }
        catch (Exception)
        {
            if (closed) return;
            host.Children.Clear();
            if (!host.IsLoaded) return;
            host.Children.Add(Btn(Loc.T("读取失败，点击重试"), () => _ = CurrentProcesses(product, host, slim)));
        }
    }
}
