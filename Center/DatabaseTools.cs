using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Data.Sqlite;

namespace Xi;
public partial class App
{
    Task? databaseTask;
    sealed record DbInfo(long Bytes,long Wal,long First,long Reusable,List<(string Name,long Count,long Bytes)> Items);
    static DbInfo InspectDatabase(string folder)
    {
        using var reader=OpenReader(folder);
        using var q=reader.CreateCommand();
        long Number(string sql)
        {
            q.CommandText=sql;
            var value=q.ExecuteScalar();
            return value==null || value is DBNull ? 0 : Convert.ToInt64(value);
        }
        var names=new (string Table,string Label)[]{
            ("usage",Loc.T("前台与键鼠")),("metrics",Loc.T("资源采样")),("process_image",Loc.T("进程信息")),("replay",Loc.T("性能回溯")),
            ("link",Loc.T("网络连接")),("thermal",Loc.T("硬件温度")),("events",Loc.T("事件记录")),("keys",Loc.T("键位统计")),
            ("app_key_source",Loc.T("键位来源")),("app_keys",Loc.T("应用键位统计")),
            ("xi_hour",Loc.T("小时汇总")),("xi_day",Loc.T("每日汇总"))};
        var sizes=new Dictionary<string,long>();
        try
        {
            q.CommandText="SELECT coalesce(s.tbl_name,d.name),sum(d.pgsize) FROM dbstat d LEFT JOIN sqlite_master s ON s.name=d.name GROUP BY 1";
            using var cursor=q.ExecuteReader();
            while(cursor.Read()) sizes[cursor.GetString(0)]=cursor.GetInt64(1);
        }
        catch(SqliteException) { /* dbstat is optional in the system SQLite. */ }
        var stats=new List<(string,long,long)>();
        foreach(var (table,label) in names)
        {
            if(Number($"SELECT count(*) FROM sqlite_master WHERE type='table' AND name='{table}'")==0)continue;
            long n=Number($"SELECT count(*) FROM {table}");
            long size=sizes.GetValueOrDefault(table,-1);
            stats.Add((label,n,size));
        }
        long first=Number("SELECT min(stamp) FROM (SELECT min(t) stamp FROM usage UNION ALL SELECT min(t) FROM metrics)");
        var path=System.IO.Path.Combine(folder,"activity.db");
        long Length(string file){try{return new FileInfo(file).Length;}catch(IOException){return 0;}}
        return new(Length(path),Length(path+"-wal"),first,Number("PRAGMA freelist_count")*Number("PRAGMA page_size"),stats);
    }
    StackPanel DatabaseOverview(DbInfo info,bool expanded)
    {
        var body=Col(12);
        UIElement Summary(string label,string value,string hue)
        {
            var stack=Col(5);
            var line=Row(new Border {Width=7,Height=7,CornerRadius=new CornerRadius(4),Background=Brush(hue)},Text(label,12,false,Sub));
            line.Spacing=6;
            stack.Children.Add(line);
            stack.Children.Add(Text(value,tiny?15:17,true));
            return new Border {Child=stack,Padding=new Thickness(12,10,12,10),CornerRadius=new CornerRadius(8),
                Background=Brush(Dark?"202B3A":"F4F7FC")};
        }
        body.Children.Add(Columns([
            Summary(Loc.T("数据库"),Size(info.Bytes),Accent),
            Summary(Loc.T("写入日志"),Size(info.Wal),"9771E8"),
            Summary(Loc.T("可复用空间"),Size(info.Reusable),"1EAF9C"),
            Summary(Loc.T("最早记录"),info.First>0?Local(info.First).ToString("yyyy-MM-dd"):Loc.T("暂无记录"),"DA9247")
        ],4));
        bool sizes=info.Items.Count>0 && info.Items.All(x=>x.Bytes>=0);
        var details=Col(9);
        long total=Math.Max(1,info.Items.Sum(x=>sizes?x.Bytes:x.Count));
        Grid Line(string name,string count,string bytes,double fraction=-1)
        {
            var grid=new Grid {ColumnSpacing=tiny?6:15};
            bool bars=!tiny;
            void Cell(FrameworkElement item,double width)
            {
                Grid.SetColumn(item,grid.ColumnDefinitions.Count);
                grid.ColumnDefinitions.Add(new ColumnDefinition {Width=width>0?new GridLength(width):new GridLength(1,GridUnitType.Star)});
                grid.Children.Add(item);
            }
            TextBlock Label(string text,bool right=false)
            {
                var t=Text(text,fraction<0?12:13,false,fraction<0?Sub:null);
                if(right)t.TextAlignment=TextAlignment.Right;
                ToolTipService.SetToolTip(t,text);
                return t;
            }
            Cell(Label(name),bars?108:0);
            if(bars)
            {
                var metric=fraction<0 ? (FrameworkElement)Label(sizes?Loc.T("空间占比"):Loc.T("记录占比"))
                    : Pair(Meter(fraction,Accent,4),Label(fraction.ToString("0.#%"),true));
                metric.VerticalAlignment=VerticalAlignment.Center;
                Cell(metric,0);
            }
            Cell(Label(count,true),tiny?82:98);
            if(sizes)Cell(Label(bytes,true),tiny?76:100);
            return grid;
        }
        details.Children.Add(Line(Loc.T("数据类别"),Loc.T("记录数"),Loc.T("空间")));
        details.Children.Add(new Border {Height=1,Background=Brush(DetailLine)});
        foreach(var x in info.Items.OrderByDescending(x=>sizes?x.Bytes:x.Count))
            details.Children.Add(Line(x.Name,x.Count.ToString("N0"),sizes?Size(x.Bytes):"", (sizes?x.Bytes:x.Count)/(double)total));
        details.Children.Add(HeatmapNote(sizes?Loc.T("占比包含索引空间。"):Loc.T("当前系统未提供分表大小，按记录数排列。"),Sub));
        var list=SettingsFold((Loc.English ? $"Storage  ·  {info.Items.Count} data types" : $"存储明细   ·   {info.Items.Count} 类数据"),details);
        list.IsExpanded=expanded;
        body.Children.Add(list);
        return body;
    }
    UIElement DatabasePanel()
    {
        var status=HeatmapNote(Loc.T("本地存储用量"),Sub);
        var check=new Button{Content=Loc.T("查看用量")};
        var refresh=new Button{Content=Loc.T("重建汇总")};
        check.Style=(Style)Resources["AccentButtonStyle"];
        var results=new Border {Visibility=Visibility.Collapsed};
        Expander? breakdown=null;
        int stamp=version;
        async Task Inspect(bool rebuild)
        {
            if(closed || moving || databaseTask is { IsCompleted:false })return;
            string folder=dir;
            check.IsEnabled=refresh.IsEnabled=false;
            status.Text=rebuild?Loc.T("正在重建汇总，原始记录保持不变…"):Loc.T("正在统计数据库占用…");
            try
            {
                var job=Task.Run(async ()=>
                {
                    await workQueue.WaitAsync();
                    try
                    {
                        if(rebuild)
                        {
                            using var writable=new SqliteConnection(new SqliteConnectionStringBuilder {
                                DataSource=System.IO.Path.Combine(folder,"activity.db"),Mode=SqliteOpenMode.ReadWrite,
                                Pooling=false,DefaultTimeout=2 }.ToString());
                            writable.Open();
                            using var clear=writable.CreateCommand();
                            clear.CommandText="DROP TABLE IF EXISTS xi_checkpoint; DROP TABLE IF EXISTS xi_hour; DROP TABLE IF EXISTS xi_day;";
                            using(var tx=writable.BeginTransaction()){clear.Transaction=tx;clear.ExecuteNonQuery();tx.Commit();}
                            HistoryIndex.Build(writable,default);
                        }
                        return InspectDatabase(folder);
                    }
                    finally {workQueue.Release();}
                });
                databaseTask=job;
                var info=await job;
                if(closed || moving || version!=stamp)return;
                if(rebuild)ResetLedger();
                var view=DatabaseOverview(info,breakdown?.IsExpanded==true);
                breakdown=(Expander)view.Children[1];
                results.Child=view;
                results.Visibility=Visibility.Visible;
                check.Content=Loc.T("刷新用量");
                status.Text=(rebuild?Loc.T("汇总已重建。"):"")+(Loc.English ? $"Updated at {DateTime.Now:HH:mm}" : $"更新于 {DateTime.Now:HH:mm}");
            }
            catch(Exception){if(!closed && version==stamp)status.Text=Loc.T("读取或维护未完成。可稍后重试，原始记录仍保留。");}
            finally
            {
                databaseTask=null;
                if(!closed && version==stamp)check.IsEnabled=refresh.IsEnabled=true;
            }
        }
        check.Click+=async (_,_)=>await Inspect(false);
        refresh.Click+=async (_,_)=>await Inspect(true);
        var note=HeatmapNote(Loc.T("重新计算小时和每日统计。"),Sub);
        refresh.Style=(Style)Resources["SubtleButtonStyle"];
        var body = Col(10);
        body.Children.Add(Pair(status,check));
        body.Children.Add(results);
        body.Children.Add(new Border {Height=1,Background=Brush(DetailLine)});
        body.Children.Add(Pair(note,refresh));
        return body;
    }
}
