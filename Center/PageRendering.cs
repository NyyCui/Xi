using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Xi;
public partial class App
{
    ProgressBar loadingLine=null!;
    int shown=-1, busyStamp;
    (int Period,long Start) shownDate;
    bool waiting, renewing, switching, shownLive;
    int dateRows;
    (int Period, DateTime Day) visiblePicker;
    readonly HashSet<string> openGroups=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<(int Page,int Series,int Slot),double> previousBars=new();
    record SavedPanel(int Id, DateTime Day, StackPanel Panel, Border? Plot, ToggleButton? Toggle, double Offset);
    readonly List<SavedPanel> recentViews=new();
    (bool Tiny,bool Narrow,bool Short,bool Dense,bool Dark,string Accent) styleKey;

    StackPanel? asyncSection;
    StackPanel AsyncSection()
    {
        var host=asyncSection ??= Col(12);
        Add(host);
        return host;
    }
    void ClearViews() => recentViews.Clear();
    void RememberView()
    {
        if(waiting || shown is not (0 or 2 or 3 or 4) || shown==page ||
            lastPeriod!=(From,To,dir) || shownDate!=(period,From) || visiblePicker!=(period,day)) return;
        recentViews.RemoveAll(x=>x.Id==shown);
        if(recentViews.Count>=2) recentViews.RemoveAt(0);
        recentViews.Add(new(shown, day, content, shown==0 ? overviewPlot : null, sampleToggle, scroll.VerticalOffset));
    }
    bool RestoreView()
    {
        var hit=recentViews.Find(x=>x.Id==page && x.Day==day);
        if(hit==null || page==shown || reading!=null || flushPending) return false;
        recentViews.Remove(hit);
        RememberView();
        StopLoading();
        version++;
        content=hit.Panel;
        scroll.Content=content;
        content.IsHitTestVisible=true;
        overviewPlot=hit.Plot!;
        visiblePicker=(period,day);
        dateRows=tiny?2:1;
        shownLive=false;
        sampleToggle=hit.Toggle;
        shown=page;
        shownDate=(period,From);
        ScrollTo(hit.Offset);
        return true;
    }
    void ScrollTo(double offset)
    {
        var stamp=version;
        scroll.DispatcherQueue.TryEnqueue(()=>
        {
            if(closed || moving || version!=stamp) return;
            scroll.UpdateLayout();
            scroll.ChangeView(null,Math.Min(offset,scroll.ScrollableHeight),null,true);
        });
    }
    void StopLoading()
    {
        busyStamp++;
        waiting=false;
        content.IsHitTestVisible=true;
        loadingLine.IsIndeterminate=false;
        loadingLine.Visibility=Visibility.Collapsed;
    }
    async void StartLoading()
    {
        if(waiting) return;
        waiting=true;
        int stamp=++busyStamp;
        await Task.Delay(300);
        if(closed || moving || stamp!=busyStamp || !waiting) return;
        loadingLine.Visibility=Visibility.Visible;
        loadingLine.IsIndeterminate=motion;
        if(!motion) loadingLine.Value=45;
    }
    UIElement Skeleton()
    {
        var placeholder=Col(14);
        Border Line(double height,double fraction)
        {
            var block=new Border {Height=height,Background=Brush(Dark?"344154":"EAF0F9"),CornerRadius=new CornerRadius(6)};
            block.HorizontalAlignment=HorizontalAlignment.Left;
            block.Loaded+=(_,_)=>block.Width=Math.Max(20,((FrameworkElement)block.Parent).ActualWidth*fraction);
            return block;
        }
        placeholder.Children.Add(Columns(Enumerable.Range(0,4).Select(i=>Panel("",Line(12,.48),Line(24,.75))).ToArray(),4));
        placeholder.Children.Add(Panel("",Line(16,.23),Line(132,1)));
        return placeholder;
    }
    void NewPanel()
    {
        overviewPlot=null!;
        sampleToggle=null;
        dateRows=0;
        var old=content;
        content=Col(old.Spacing);
        content.Padding=old.Padding;
        scroll.Content=content;
    }
    void ShowReadError()
    {
        flushPending=false;
        if(shown==page && shownDate==(period,From)) Info(Loc.T("刷新失败"),Text(Loc.T("已保留上次的统计结果。请稍后再试。")));
        else
        {
            shown=-1;
            NewPanel();
            if(page==1) ResourceModes();
            if(page!=10) Dates();
            Add(Panel(Loc.T("暂时无法读取统计"),HeatmapNote(Loc.T("请检查存储位置或稍后重试。"),Sub),Btn(Loc.T("重试"),Refresh)));
        }
    }

    void RenderPage()
    {
        FlushTaskbar();
        folderStop?.Cancel();
        StopLiveDashboard();
        readingHealth?.Cancel();
        reducedMotion=Opt("Low")!=0;
        ReadAppearance();
        var style=(tiny,narrow,shortWindow,dense,Dark,Accent);
        if(styleKey!=style) { ClearViews();styleKey=style; }
        updateDisplayModes=null;
        syncTask=null;
        if(page!=11) settingsQuery="";
        heading.Text=pages[page];
        start=period switch { 1=>day.AddDays(-((int)day.DayOfWeek+6)%7),2=>new DateTime(day.Year,day.Month,1),3=>new DateTime(day.Year,1,1),_=>day };
        end=period switch { 1=>start.AddDays(7),2=>start.AddMonths(1),3=>start.AddYears(1),_=>start.AddDays(1) };
        if(page==10){start=new DateTime(1971,1,1); end=DateTime.Today.AddDays(1);}
        bool isLive=page==1 && liveResources;
        bool same=page==shown && shownDate==(period,From) && shownLive==isLive;
        bool staticPage=page is 8 or 11 || isLive;
        if(staticPage) { CancelRead();flushPending=false; }
        if(!staticPage && !EnsureData())
        {
            if(shown!=page || shownLive!=isLive)
            {
                RememberView();
                version++;
                asyncSection=null;
                NewPanel();
                shown=-1;
                if(page==1) ResourceModes();
                if(page!=10) Dates();
                Add(Skeleton());
                scroll.ChangeView(null,0,null,true);
            }
            else if(!same)
            {
                // Keep the previous chart visible, but never let an old hit target
                // drill into the newly requested date range.
                if (page != 10 && visiblePicker != (period,day))
                {
                    int at = page == 1 ? 1 : 0;
                    for (int i=0; i<dateRows; i++) content.Children.RemoveAt(at);
                    Dates(at);
                }
                for(int i=dateRows+(page==1?1:0);i<content.Children.Count;i++) content.Children[i].IsHitTestVisible=false;
            }
            StartLoading();
            return;
        }
        if(RestoreView()) { switching=renewing=false; return; }
        RememberView();
        StopLoading();
        version++;
        int first=(tiny?2:1)+(page==1?1:0);
        double offset=shown==page?scroll.VerticalOffset:0;
        bool refresh=same && renewing && !switching;
        bool keepDates=refresh && !isLive && page<10 && content.Children.Count>=first &&
            dateRows==(tiny?2:1) && visiblePicker==(period,day);
        if(!keepDates || page!=8) asyncSection=null;
        if(keepDates)
        {
            while(content.Children.Count>first) content.Children.RemoveAt(content.Children.Count-1);
        }
        else NewPanel();
        shown=page;
        shownDate=(period,From);
        shownLive=isLive;
        if(!same) previousBars.Clear();
        if(page==11) Settings();
        else
        {
            if(page==1 && !keepDates) ResourceModes();
            if(page!=10 && !keepDates && !isLive) Dates();
            if (page is 0 or 9) (downloaded,uploaded,written)=(ledger.Received,ledger.Sent,ledger.Written);
            switch(page)
            {
                case 0: Overview();break;
                case 1: ResourcesPage();break;
                case 2: Keys();break;
                case 3: Apps();break;
                case 4: Timeline();break;
                case 5: Network();break;
                case 6: Disk();break;
                case 7: Power();break;
                case 8: Health();break;
                case 9: Report();break;
                case 10: Records();break;
            }
        }
        if(switching && !same) Reveal(content,true);
        switching=renewing=false;
        ScrollTo(offset);
    }

    void Refresh()
    {
        if(moving || closed) return;
        if(page==11){updateDisplayModes?.Invoke();syncTask?.Invoke();return;}
        renewing=true;
        flushPending=true;
        ResetLedger();
        Draw();
    }
}
