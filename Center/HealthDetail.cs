using Microsoft.Data.Sqlite;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    static ReplayPoint[] HealthPoints(SqliteConnection db, long time) =>
        ReplayStore.Points(db,time - 300,time + 301).OrderBy(p => Math.Abs(p.Stamp - time))
            .ThenBy(p => p.Stamp).ToArray();

    async void HealthDetail(HealthIncident row)
    {
        if (healthOpening || closed || moving || openDialog != null) return;
        healthOpening = true;
        int stamp = version;
        try
        {
            ReplayPoint[]? points;
            try { points = await DetailQuery(reader => HealthPoints(reader,row.Main.Time)); }
            catch (Exception) { points = null; }
            if (closed || moving || stamp != version || openDialog != null) return;
            Info(row.Main.Label,HealthBody(row,points),HealthGlyph(row.Main.Kind));
        }
        finally { healthOpening = false; }
    }

    StackPanel HealthBody(HealthIncident row, ReplayPoint[]? points)
    {
        var item = row.Main;
        var panel = Col(12);
        var stamp = Local(item.Time);
        var time = Text(stamp.ToString("yyyy-MM-dd  HH:mm:ss"),13,true,Sub);
        if (item.Product is { } product)
        {
            var title = Text(product.Title,16,true);
            ToolTipService.SetToolTip(title,item.Detail.Length > 0 ? item.Detail : product.Title);
            if (root.ActualWidth < 500) { panel.Children.Add(title); panel.Children.Add(time); }
            else panel.Children.Add(Pair(title,time));
        }
        else panel.Children.Add(Pair(Text(Loc.T("记录时间"),14,true),time));

        if (item.Failure)
            panel.Children.Add(HeatmapNote(Loc.T("Windows 在重启后记录此事件，故障可能更早发生。"),Sub));
        if (item.Kind == HealthKind.Cpu)
            panel.Children.Add(HeatmapNote(Loc.English ? Loc.Event(item.Detail) : item.Detail.Replace("持续高负载 · ",""),Sub));

        var reports = Col(6);
        string hint = item.Kind switch
        {
            HealthKind.Crash or HealthKind.Hang => Loc.T("可在事件查看器的「应用程序」日志中按时间和事件 ID 查找详情。"),
            HealthKind.BugCheck => Loc.T("可在事件查看器中核对错误检查代码。"),
            HealthKind.Resume => Loc.T("在事件查看器中查看 Power-Troubleshooter 记录的唤醒源。"),
            HealthKind.UpdateFailed => Loc.T("在 Windows 更新历史记录中查看失败项和错误代码。"),
            HealthKind.ShutdownRequest => Loc.T("查看 User32 事件 1074，确认发起请求的进程。"),
            HealthKind.Cpu or HealthKind.Ram => Loc.T("汐在本机记录的负载提醒。"),
            _ => Loc.T("可在事件查看器的「系统」日志中按来源和事件 ID 查找详情。")
        };
        ToolTipService.SetToolTip(reports,hint);
        if (item.Evidence.Length > 0)
            reports.Children.Add(HeatmapNote(item.Evidence,Accent));
        if (row.Reports.Count > 1)
            reports.Children.Add(Text((Loc.English ? $"{row.Reports.Count} related entries" : $"已合并 {row.Reports.Count} 条关联日志"),13,true));
        foreach (var report in row.Reports)
            reports.Children.Add(Pair(HeatmapNote(report.Origin,Sub),Text(Local(report.Time).ToString("HH:mm:ss"),12,false,Sub)));
        panel.Children.Add(new Border
        {
            Child = reports, Padding = new Thickness(12,10,12,10),
            Background = Brush(Dark ? "222C39" : "F2F6FB"), CornerRadius = new CornerRadius(7)
        });
        panel.Children.Add(Pair(Text(Loc.T("性能快照"),15,true),Text(Loc.T("前后 5 分钟"),12,false,Sub)));
        if (points is {Length: > 0})
        {
            panel.Tag = "Xi.Replay";
            panel.Children.Add(ReplayView(points,item.Kind == HealthKind.Ram,true));
        }
        else
        {
            string message = points == null ? Loc.T("快照读取失败，请稍后重试。") :
                Opt("Replay") == 0 ? Loc.T("暂无快照。可在「资源监控」开启性能回溯。") :
                Loc.T("此时段无快照");
            panel.Children.Add(HeatmapNote(message,Sub));
        }
        return panel;
    }
}
