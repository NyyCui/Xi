using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace Xi;

public partial class App
{
    // View preferences are local to the center. Switching lines performs no I/O.
    readonly int[] levelModes=new int[3];
    string LevelInk(int series)=>series switch {
        0=>Dark?"70B2FF":"236FDE",1=>Dark?"BA9AFF":"8051D6",_=>Dark?"55DCC5":"008574"
    };
    static string SlotLabel(int range,DateTime from,int i)=>range switch {
        0=>$"{i:00}:00 – {i+1:00}:00",3=>from.AddMonths(i).ToString(Loc.T("yyyy 年 M 月"),Loc.Culture),
        _=>from.AddDays(i).ToString(Loc.T("M 月 d 日 ddd"),Loc.Culture)
    };
    static string AxisLabel(int range,DateTime from,int i)=>range switch {
        0=>i.ToString("00"),1=>from.AddDays(i).ToString("ddd",Loc.Culture),2=>(i+1).ToString(),_=>Loc.English?from.AddMonths(i).ToString("MMM",Loc.Culture):(i+1)+"月"
    };
    static void Place(Canvas canvas,FrameworkElement element,double x,double y)
    {
        Canvas.SetLeft(element,x);
        Canvas.SetTop(element,y);
        canvas.Children.Add(element);
    }
    static LinearGradientBrush Wash(string ink)
    {
        var c=Brush(ink).Color;
        var wash=new LinearGradientBrush {StartPoint=new(0,0),EndPoint=new(0,1)};
        wash.GradientStops.Add(new GradientStop{Offset=0,Color=Color.FromArgb(72,c.R,c.G,c.B)});
        wash.GradientStops.Add(new GradientStop{Offset=1,Color=Color.FromArgb(7,c.R,c.G,c.B)});
        return wash;
    }
    static void Dot(Canvas canvas,Point p,string ink,string rim,double size)
    {
        Place(canvas,new Ellipse{Width=size,Height=size,Fill=Brush(ink),Stroke=Brush(rim),StrokeThickness=1.5},
            p.X-size/2,p.Y-size/2);
    }
    // A missing sample splits the path. Do not interpolate through gaps or
    // make an isolated reading look like a sustained load.
    static void DrawLevels(Canvas canvas,Level[] data,bool peak,string ink,string rim,
        Func<int,double> x,Func<double,double> y,bool small=false)
    {
        int i=0;
        var brush=Brush(ink);
        var fill=Wash(ink);
        while(i<data.Length)
        {
            if(data[i].Count==0){i++;continue;}
            int first=i;
            var points=new PointCollection();
            while(i<data.Length && data[i].Count>0)
            {
                points.Add(new Point(x(i),y(peak?data[i].Peak:data[i].Mean)));
                i++;
            }
            if(points.Count>1)
            {
                if(!peak)
                {
                    var area=new Polygon{Fill=fill,Points=new PointCollection()};
                    area.Points.Add(new Point(x(first),y(0)));
                    foreach(var p in points)area.Points.Add(p);
                    area.Points.Add(new Point(x(i-1),y(0)));
                    canvas.Children.Add(area);
                }
                var line=new Polyline{Points=points,Stroke=brush,StrokeThickness=small?1.6:peak?1.8:2.6,
                    StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
                if(peak)line.StrokeDashArray=new DoubleCollection{3,3};
                canvas.Children.Add(line);
            }
            if((!small && data.Length<=31) || points.Count==1)
                foreach(var p in points)Dot(canvas,p,peak?rim:ink,peak?ink:rim,small?4:peak?6:7);
        }
    }
    UIElement LevelTile(int series,bool peak)
    {
        var data=perf.Overall[series];
        string name=series==0?"CPU":Loc.T("内存");
        string ink=LevelInk(series);
        string value=data.Count==0?"—":$"{(peak?data.Peak:data.Mean):F1}%";
        string labelText = Loc.English ? (peak ? "Peak " : "Avg ") + name : name + (peak ? " 峰值" : " 均值");
        var label=Text(labelText,13,false,Sub);
        var marker=new Border {Width=8,Height=8,CornerRadius=new CornerRadius(4),
            BorderBrush=Brush(ink),BorderThickness=new Thickness(2),Background=Brush(peak?Card:ink)};
        var stack=Col(5);
        var heading = Row(marker,label);
        if (Loc.English) heading.Spacing=6;
        stack.Children.Add(heading);
        var number=Text(value,23,true);
        if(peak || data.Count==0)
        {
            stack.Children.Add(number);
            stack.Children.Add(Text(data.Count==0?Loc.T("暂无采样"):Loc.T("首次达到  ")+Local(data.At).ToString(period==0?"HH:mm:ss":"MM-dd HH:mm"),12,false,Sub));
        }
        else
        {
            var samples=Enumerable.Range(0,BinCount).Select(i=>perf.Levels[series,i]).ToArray();
            var spark=new Canvas {Height=26,Width=tiny?38:55,VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false};
            int first=Array.FindIndex(samples,s=>s.Count>0), last=Array.FindLastIndex(samples,s=>s.Count>0);
            DrawLevels(spark,samples,false,ink,Card,
                i=>first==last?spark.Width/2:2+(i-first)*(spark.Width-4)/(last-first),v=>24-v*.22,true);
            var reading=Pair(number,spark);
            // Keep the numeric reading visible as the pane changes width.
            reading.SizeChanged += (_,e) =>
            {
                number.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                spark.Visibility=e.NewSize.Width >= number.DesiredSize.Width + spark.Width + reading.ColumnSpacing
                    ? Visibility.Visible : Visibility.Collapsed;
            };
            stack.Children.Add(reading);
            stack.Children.Add(Text((Loc.English ? $"Samples  ·  {data.Count:N0}" : $"{data.Count:N0} 次有效采样"),12,false,Sub));
        }
        return Panel("",stack);
    }
    UIElement LevelChart(int series)
    {
        var snapshot=perf;
        bool fine=series==2 && period==0 && snapshot.Quarters.Length>0;
        int count=fine?snapshot.Quarters.Length:BinCount, range=period;
        DateTime from=start;
        long first=From;
        string Slot(int i)=>fine ? $"{Local(first+i*900):HH:mm} – {Local(first+(i+1)*900):HH:mm}" : SlotLabel(range,from,i);
        var data=fine?snapshot.Quarters:Enumerable.Range(0,count).Select(i=>snapshot.Levels[series,i]).ToArray();
        var total=snapshot.Overall[series];
        string title=series switch {0=>Loc.T("CPU 占用"),1=>Loc.T("内存占用"),_=>Loc.T("电池电量")};
        if(total.Count==0) return Panel(title,Empty(Loc.T("此时段没有有效采样。")));
        int selected=levelModes[series];
        string ink=LevelInk(series), rim=Card;
        string peakInk=series switch{0=>Dark?"B7D7FF":"264A93",1=>Dark?"E2D0FF":"573590",_=>Dark?"B0F7DE":"175F58"};
        var top=Row(Text(title,16,true));
        double bestMean=data.Max(z=>z.Mean);
        var metricLabel=Text("",12,true,peakInk);
        if(!tiny)top.Children.Add(metricLabel);
        var meanKey=Text(Loc.T("━━  均值"),12,true,ink);
        var peakKey=Text(Loc.T("┄┄  峰值"),12,true,peakInk);
        var modes=Row();
        modes.Spacing=2;
        var selector=new Border{Child=modes,Background=Brush(Dark?"303B4E":"EDF2FA"),CornerRadius=new CornerRadius(8),
            Padding=new Thickness(3),HorizontalAlignment=HorizontalAlignment.Left};
        var header=Col(6);
        if(tiny || (Loc.English && narrow)){header.Children.Add(top);header.Children.Add(selector);}
        else header.Children.Add(Pair(top,selector));
        var plot=new Canvas{Height=shortWindow?165:202,Background=Brush("000000"),Tag="Xi.Action"};
        plot.Background.Opacity=0;
        var surface=new Canvas{IsHitTestVisible=false};
        plot.Children.Add(surface);
        var guide=new Border{Width=1,Background=Brush(ink),Opacity=.65,IsHitTestVisible=false,Visibility=Visibility.Collapsed};
        var tip=new Border {Background=Brush(Dark?"182333":"F8FAFF"),BorderBrush=Brush(DetailLine),BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(8),Padding=new Thickness(12,9,12,9),IsHitTestVisible=false,Visibility=Visibility.Collapsed};
        plot.Children.Add(guide);
        plot.Children.Add(tip);
        double left=42, width=1, bottom=plot.Height-26, span=bottom-21;
        double X(int index)=>left+(index+.5)*width/count;
        double Y(double percent)=>bottom-Math.Clamp(percent,0,100)*span/100;
        int Bin(double x)=>Math.Clamp((int)((x-left)*count/width),0,count-1);
        int focus=-1;
        void Clear()
        {
            focus=-1;
            tip.Visibility=guide.Visibility=Visibility.Collapsed;
        }
        void Render()
        {
            Clear();
            surface.Children.Clear();
            width=plot.ActualWidth-left-6;
            if(width<20)return;
            for(int v=0;v<=100;v+=25)
            {
                var label=Text(v+"%",11,false,Sub);
                label.TextAlignment=TextAlignment.Right;
                label.Width=34;
                Place(surface,label,0,Y(v)-8);
                Place(surface,new Border{Background=Brush(DetailLine),Width=width,Height=1},left,Y(v));
            }
            int step=Math.Max(1,(int)Math.Ceiling((range is 1 or 3?42:30)*count/width));
            if(fine)step=step<=8?8:step<=12?12:step<=16?16:24;
            else if(range==0)step=step<=2?2:step<=3?3:step<=4?4:6;
            for(int j=0;j<count;j+=step)
            {
                var label=Text(fine?Local(first+j*900).ToString("HH"):AxisLabel(range,from,j),11,false,Sub);
                label.Width=44;
                label.TextAlignment=TextAlignment.Center;
                Place(surface,label,Math.Min(plot.ActualWidth-44,X(j)-22),bottom+8);
            }
            if(selected!=2)DrawLevels(surface,data,false,ink,rim,X,Y);
            if(selected!=1)DrawLevels(surface,data,true,peakInk,rim,X,Y);
            int best=selected==1 ? Array.FindIndex(data,v=>v.Count>0 && v.Mean==bestMean)
                : Array.FindIndex(data,v=>v.Key==total.Key);
            if(best<0)return;
            double value=selected==1?data[best].Mean:data[best].Peak;
            string color=selected==1?ink:peakInk;
            double x=X(best),y=Y(value);
            Dot(surface,new Point(x,y),color,rim,10);
            var annotation=Text($"{value:F1}%",11,true,color);
            annotation.Measure(new Size(double.PositiveInfinity,24));
            Place(surface,annotation,Math.Clamp(x-annotation.DesiredSize.Width/2,left,Math.Max(left,plot.ActualWidth-annotation.DesiredSize.Width)),y-21);
        }
        string PowerNote(int i)
        {
            var supply=fine?snapshot.QuarterPower[i]:snapshot.Power[i];
            return supply.Plugged>0 ? supply.Battery>0?Loc.T("混合供电"):Loc.T("外接电源") : supply.Battery>0?Loc.T("电池供电"):Loc.T("供电未知");
        }
        void Hover(int i)
        {
            if(focus==i || width<20)return;
            focus=i;
            var item=data[i];
            var lines=Col(3);
            lines.Children.Add(Text(Slot(i),13,true));
            if(item.Count==0) lines.Children.Add(Text(Loc.T("无有效采样"),12,false,Sub));
            else
            {
                lines.Children.Add(Text((Loc.English ? $"Average   {item.Mean:F1}%" : $"平均   {item.Mean:F1}%"),12,true,ink));
                string at=Local(item.At).ToString(range==3?"MM-dd HH:mm":"HH:mm:ss");
                lines.Children.Add(Text((Loc.English ? $"Peak   {item.Peak}%   ·   {at}" : $"最高   {item.Peak}%   ·   {at}"),12,true,peakInk));
                lines.Children.Add(Text((Loc.English ? $"Low   {item.Low}%   ·   Samples {item.Count:N0}" : $"最低   {item.Low}%   ·   {item.Count:N0} 次采样"),12,false,Sub));
                if(series==2)lines.Children.Add(Text(PowerNote(i),12,false,Sub));
            }
            tip.Child=lines;
            guide.Height=span;
            guide.Visibility=tip.Visibility=Visibility.Visible;
            tip.Measure(new Size(plot.ActualWidth,plot.Height));
            double w=tip.DesiredSize.Width, x=X(i);
            Canvas.SetTop(guide,21);
            Canvas.SetLeft(guide,x);
            Canvas.SetTop(tip,Math.Max(0,(bottom-tip.DesiredSize.Height)/2));
            Canvas.SetLeft(tip,Math.Clamp(x+14+w<=plot.ActualWidth?x+14:x-w-14,0,Math.Max(0,plot.ActualWidth-w)));
        }
        void Select(int choice)
        {
            selected=levelModes[series]=choice;
            metricLabel.Text=choice==1?(Loc.English ? $"Top average {bestMean:F1}%" : $"最高时段均值 {bestMean:F1}%"):(Loc.English ? $"Peak {total.Peak:F1}%" : $"峰值 {total.Peak:F1}%");
            metricLabel.Foreground=Brush(choice==1?ink:peakInk);
            meanKey.Visibility=choice==2?Visibility.Collapsed:Visibility.Visible;
            peakKey.Visibility=choice==1?Visibility.Collapsed:Visibility.Visible;
            for(int k=0;k<3;k++)
            {
                var b=(Button)modes.Children[k];
                b.Style=(Style)Resources[k==choice?"AccentButtonStyle":"SubtleButtonStyle"];
                AutomationProperties.SetHelpText(b,k==choice?Loc.T("已选中"):Loc.T("切换曲线"));
            }
            Render();
            if(plot.IsLoaded)Reveal(surface,true);
        }
        foreach(string name in new[]{Loc.T("全部"),Loc.T("均值"),Loc.T("峰值")})
        {
            int index=modes.Children.Count;
            var b=Btn(name,()=>Select(index));
            b.Padding=new Thickness(11,4,11,4);
            modes.Children.Add(b);
        }
        Select(selected);
        plot.SizeChanged+=(_,_)=>Render();
        plot.PointerMoved+=(_,e)=>{
            if(openDialog!=null)return;
            double x=e.GetCurrentPoint(plot).Position.X;
            if(x<left||x>left+width)Clear(); else Hover(Bin(x));
        };
        plot.PointerExited+=(_,_)=>Clear();
        plot.Tapped+=(_,e)=>{
            Clear();
            double x=e.GetPosition(plot).X;
            if(x<left || x>left+width || range!=period || from!=start)return;
            int i=Bin(x);
            var reading=data[i];
            if(range==0)
            {
                MetricHour(title,series==2?9:series+3,i,Slot(i),
                    (Loc.English ? $"Average {reading.Mean:F1}%  ·  Peak {reading.Peak}%" : $"均值 {reading.Mean:F1}%  ·  峰值 {reading.Peak}%"),reading.Count==0,fine?first+i*900:null);
                return;
            }
            var d=range==3?from.AddMonths(i):from.AddDays(i);
            if(d>DateTime.Today)return;
            day=d;
            period=range==3?2:0;
            Draw();
        };
        var legend=Row(meanKey,peakKey);
        string note = Loc.T("空白时段没有有效采样。均值按采样次数加权，峰值取单次最高值。");
        ToolTipService.SetToolTip(legend,note);
        AutomationProperties.SetHelpText(plot,note);
        AutomationProperties.SetName(plot,(Loc.English ? $"{title}, average {total.Mean:F1}%, peak {total.Peak}%, low {total.Low}%" : $"{title}，平均 {total.Mean:F1}%，最高 {total.Peak}%，最低 {total.Low}%"));
        return Panel("",header,plot,legend);
    }
}
