using Microsoft.Data.Sqlite;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Xi;

public partial class App
{
    readonly record struct TransferSlot(long Down, long Up, bool Recorded)
    {
        public decimal Total => Down + (decimal)Up;
    }

    static TransferSlot[] NetworkSlots(MetricSummary source, int count)
    {
        var result = new TransferSlot[count];
        for (int i = 0; i < count; ++i)
            result[i] = new((long)source.Chart[i,5], (long)source.Chart[i,6], source.Samples[i] > 0);
        return result;
    }

    static int BusiestTransfer(TransferSlot[] slots)
    {
        int best = -1;
        for (int i = 0; i < slots.Length; ++i)
            if (slots[i].Recorded && (best < 0 || slots[i].Total > slots[best].Total)) best = i;
        return best;
    }

    // The chart shares ReadMetrics' local-day boundaries, including DST days.
    static (DateTime From, DateTime Until) NetworkSpan(DateTime first, int range, int index) => range switch
    {
        0 => (first.AddHours(index),first.AddHours(index+1)),
        3 => (first.AddMonths(index),first.AddMonths(index+1)),
        _ => (first.AddDays(index),first.AddDays(index+1))
    };

    UIElement NetworkTrend()
    {
        var slots = NetworkSlots(perf,BinCount);
        int best = BusiestTransfer(slots);
        var section = Col(14);
        var chart = Col(14);
        var detail = new Border();
        section.Children.Add(Panel("",chart));

        var top = Text(Loc.English ? "Physical adapters" : "物理网卡",13,false,Sub);
        string unit = period switch
        {
            0 => Loc.English ? "Hourly traffic" : "每小时流量",
            3 => Loc.English ? "Monthly traffic" : "每月流量",
            _ => Loc.English ? "Daily traffic" : "每日流量"
        };
        UIElement Metric(string title, decimal value,string? color = null)
        {
            var group = Col(4);
            group.Children.Add(Text(title,13,false,color ?? Sub));
            var label = Text(best < 0 ? "—" : BytesLabel(value),tiny ? 14 : narrow ? 19 : 23,true);
            ToolTipService.SetToolTip(label,best < 0 ? "—" : $"{value:N0} B");
            group.Children.Add(label);
            return group;
        }
        chart.Children.Add(Columns([
            Metric(Loc.T("总流量"),Total(3) + (decimal)Total(4)),
            Metric(Loc.T("下载"),Total(3),TrafficBlue),
            Metric(Loc.T("上传"),Total(4),TrafficTeal)],3,true));
        if (best < 0)
        {
            chart.Children.Add(Empty(Loc.English ? "No network samples in this period." : "所选时段没有网卡采样。"));
            return section;
        }
        var downMark = new Border { Width=9, Height=9, CornerRadius=new CornerRadius(2), Background=Brush(TrafficBlue) };
        var upMark = new Border { Width=9, Height=9, CornerRadius=new CornerRadius(2), Background=Brush(TrafficTeal) };
        var legend = Row(downMark,Text(Loc.T("下载"),12,false,Sub),upMark,Text(Loc.T("上传"),12,false,Sub));
        legend.Spacing = 6;
        chart.Children.Add(Pair(Text(unit,16,true),legend));

        int selected = selectedNetworkSlot is { } saved && saved.From == From && saved.Period == period &&
            saved.Index >= 0 && saved.Index < slots.Length && slots[saved.Index].Recorded ? saved.Index : best;
        double height = shortWindow ? 124 : 167;
        double limit = Math.Max(1,slots.Max(s => Math.Max(s.Down,s.Up)));
        var grid = new Grid { Height = height };
        var axes = new Canvas { Width = tiny ? 39 : 64, Height = height };
        for (int i = 0; i <= 4; ++i)
        {
            var rule = new Border { Height=1, Background=Brush(DetailLine),
                VerticalAlignment=VerticalAlignment.Top, Margin=new Thickness(0,height*i/4,0,0) };
            grid.Children.Add(rule);
            if (limit == 1 && i != 4 && slots[best].Total == 0) continue;
            var title = Text(i == 4 ? "0" : BytesLabel((decimal)limit*(4-i)/4m).Replace(" ",""),tiny?10:11,false,Sub);
            title.Width = axes.Width;
            title.TextAlignment = TextAlignment.Right;
            Place(axes,title,0,height*i/4-8);
        }

        var hits = new Grid();
        var labels = new Grid { Height=19, IsHitTestVisible=false, VerticalAlignment=VerticalAlignment.Bottom };
        var buttons = new Button[slots.Length];
        int step = slots.Length switch
        {
            24 => tiny ? 4 : 3,
            12 => tiny ? 3 : 1,
            7 => tiny && Loc.English ? 2 : 1,
            _ => tiny ? 5 : 3
        };
        void Select(int index)
        {
            if (index == selected && detail.Child != null) return;
            selected = index;
            selectedNetworkSlot = (From,period,index);
            for (int j = 0; j < buttons.Length; ++j)
            {
                buttons[j].Background = j == index ? Brush(Dark ? "263D5A" : "EAF3FF") :
                    new SolidColorBrush(Microsoft.UI.Colors.Transparent);
                buttons[j].BorderThickness = new Thickness(0,0,0,j==index?2:0);
                buttons[j].BorderBrush = Brush(Accent);
            }
            detail.Child = NetworkSlotDetail(index,slots[index]);
        }

        for (int i=0; i<slots.Length; ++i)
        {
            int j = i;
            var slot = slots[i];
            string tip = SlotLabel(period,start,i) + "\n" + (slot.Recorded
                ? $"{Loc.T("下载")}   {BytesLabel(slot.Down)}    {Loc.T("上传")}   {BytesLabel(slot.Up)}\n{Loc.T("总流量")}   {BytesLabel(slot.Total)}"
                : Loc.T("暂无记录"));
            hits.ColumnDefinitions.Add(new());
            labels.ColumnDefinitions.Add(new());
            var bars = new Grid { Height=height-2, ColumnSpacing=tiny ? 1 : 2, MaxWidth=60,
                Margin=new Thickness(slots.Length > 14 ? 1 : 3,0,slots.Length > 14 ? 1 : 3,0) };
            bars.ColumnDefinitions.Add(new());
            bars.ColumnDefinitions.Add(new());
            void Bar(int column,long value,string color)
            {
                if (value <= 0) return;
                var strip = new Border { VerticalAlignment=VerticalAlignment.Bottom, Height=(height-2)*value/limit,
                    Background=Brush(color), CornerRadius=new CornerRadius(2,2,0,0) };
                Grid.SetColumn(strip,column);
                bars.Children.Add(strip);
            }
            Bar(0,slot.Down,TrafficBlue);
            Bar(1,slot.Up,TrafficTeal);
            if (slot.Recorded && slot.Total == 0)
            {
                var baseline = new Border { VerticalAlignment=VerticalAlignment.Bottom, Height=2, Background=Brush(Sub) };
                Grid.SetColumnSpan(baseline,2);
                bars.Children.Add(baseline);
            }
            var button = Flat(bars,()=> Select(j),tip);
            button.HorizontalAlignment=HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            button.CornerRadius=new CornerRadius(4);
            button.MinWidth=0;
            button.Padding=new Thickness(0);
            button.IsEnabled=slot.Recorded;
            buttons[i]=button;
            Grid.SetColumn(button,i);
            hits.Children.Add(button);
            if (i%step==0 && (step==1 || i+1<slots.Length))
            {
                var tick=Text(AxisLabel(period,start,i),11,false,Sub);
                bool span = step>1 && i>0 && i+1<slots.Length;
                Grid.SetColumn(tick,span?i-1:i);
                Grid.SetColumnSpan(tick,span?3:i==0 && step>1 ? 2 : 1);
                tick.HorizontalAlignment = i==0 && step>1 ? HorizontalAlignment.Left : HorizontalAlignment.Center;
                labels.Children.Add(tick);
            }
        }
        grid.Children.Add(hits);
        var field = Col(5);
        field.Children.Add(grid);
        field.Children.Add(labels);
        axes.VerticalAlignment=VerticalAlignment.Top;
        var plot = Leading(axes,field);
        plot.ColumnSpacing = 6;
        plot.Margin = new Thickness(0,6,0,0);
        chart.Children.Add(plot);
        string peak = slots[best].Total == 0 ? "" : (Loc.English ? "Busiest" : "流量最多") +
            $"   {SlotLabel(period,start,best)}  ·  {BytesLabel(slots[best].Total)}";
        if (tiny) chart.Children.Add(HeatmapNote(peak.Length > 0 ? peak : top.Text,Sub));
        else chart.Children.Add(Pair(top,Text(peak,12,false,Sub)));
        section.Children.Add(detail);
        Select(selected);
        return section;
    }

    UIElement NetworkSlotDetail(int i, TransferSlot slot)
    {
        var (lo,hi) = NetworkSpan(start,period,i);
        var summary = Col(5);
        summary.Children.Add(Text(SlotLabel(period,start,i),16,true));
        summary.Children.Add(HeatmapNote($"{Loc.T("下载")}  {BytesLabel(slot.Down)}      {Loc.T("上传")}  {BytesLabel(slot.Up)}",Sub));
        string total = $"{Loc.T("总流量")}   {BytesLabel(slot.Total)}";
        var here = Btn(period==0 ? (Loc.English ? "By minute" : "分钟明细") :
            period==3 ? (Loc.English ? "View month" : "查看当月") : (Loc.English ? "View day" : "查看当天"),() =>
        {
            if (period==0) NetworkMinutes(lo,hi,slot);
            else { day=lo; period=period==3 ? 2 : 0; Draw(); ScrollTo(0); }
        });
        var check = Btn(Loc.T("查看应用流量"),()=>Attributed(lo,hi));
        var tools = Row(here,check);
        summary.Children.Add(Text(total,14,true,Accent));
        return narrow ? Panel("",summary,tools) : Panel("",Pair(summary,tools));
    }

    void NetworkMinutes(DateTime lo, DateTime hi, TransferSlot total)
    {
        if (closed || moving || openDialog != null) return;
        try
        {
            var samples=Query("SELECT min(t),sum(rx),sum(tx) FROM metrics WHERE t>=$p0 AND t<$p1 AND rowid<=$p2 "+
                "AND rx IS NOT NULL GROUP BY t/60 ORDER BY min(t) DESC",
                HistoryIndex.Boundary(lo),HistoryIndex.Boundary(hi),perf.LastRow);
            var body=Col(10);
            body.Tag="Xi.Distribution";
            body.Children.Add(DialogSummary(Loc.T("总流量"),BytesLabel(total.Total),
                Loc.English ? $"{samples.Count} minute samples" : $"{samples.Count} 个采样分钟"));
            UIElement Line(string a,string b,string c,bool label)
            {
                var grid = new Grid { ColumnSpacing=5 };
                grid.ColumnDefinitions.Add(new() { Width=new GridLength(1.1,GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new());
                grid.ColumnDefinitions.Add(new());
                var clock=Text(a,13,!label,Sub);
                var down=Text(b,13,!label,TrafficBlue);
                var up=Text(c,13,!label,TrafficTeal);
                down.HorizontalAlignment=up.HorizontalAlignment=HorizontalAlignment.Right;
                Grid.SetColumn(down,1); Grid.SetColumn(up,2);
                grid.Children.Add(clock);grid.Children.Add(down);grid.Children.Add(up);
                return grid;
            }
            body.Children.Add(Line(Loc.English?"Time":"时间",Loc.T("下载"),Loc.T("上传"),true));
            body.Children.Add(Batch(samples,12,(row,index)=>
            {
                var when=Local(row[0]);
                var clock=when.ToString(TimeZoneInfo.Local.IsAmbiguousTime(when) ? "HH:mm zzz":"HH:mm");
                var item=Line(clock,BytesLabel(L(row[1])),BytesLabel(L(row[2])),false);
                ToolTipService.SetToolTip(item,$"{L(row[1]):N0} B  /  {L(row[2]):N0} B");
                return DialogListRow(item,index,7);
            }));
            Info(SlotLabel(0,lo.Date,lo.Hour),body,icons[5]);
        }
        catch (SqliteException) { Info(Loc.T("网络流量"),Text(Loc.T("暂时无法读取此时段的分钟采样，请稍后刷新。"))); }
    }
}
