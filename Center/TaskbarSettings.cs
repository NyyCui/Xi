using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;

namespace Xi;
public partial class App
{
    Action? syncTask;
    static string TaskSequence(int order)
    {
        var digits = order.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return digits.Length == 6 && digits.Order().SequenceEqual("123456") ? digits : "123456";
    }

    UIElement TaskbarCard()
    {
        string[] styles = ["A  极简数字", "B  双行紧凑", "C  微型仪表"];
        string[] items = ["网速", "CPU", "GPU", "温度", "内存", "键鼠"];
        var enabled = new ToggleSwitch { IsOn = Opt("Taskbar") != 0, MinWidth = 82, OnContent = "开", OffContent = "关" };
        AutomationProperties.SetName(enabled,"显示任务栏监控");
        int style = Math.Clamp(Opt("TaskStyle",1), 0, 2);
        int mask = Opt("TaskItems",15) & 63;
        if (mask == 0) mask = 15;
        string order = TaskSequence(Opt("TaskOrder",123456));
        var title = SettingTitle("\uE7F4","任务栏监控");
        int backdrop=Math.Clamp(Opt("TaskBackground"),0,2);
        int opacity=Math.Clamp(Opt("TaskOpacity",92),40,100);
        var background=new ComboBox { ItemsSource=new[]{"原生透明","轻柔半透明","独立胶囊"}, SelectedIndex=backdrop, MinWidth=136 };
        var separators=new CheckBox { Content="显示分隔线", IsChecked=Opt("TaskSeparators")!=0 };
        var alpha=new Slider { Minimum=40, Maximum=100, StepFrequency=1, Value=opacity, MinWidth=100 };
        var percent=Text(opacity+"%",13,true);
        var opacityLine=Pair(Leading(Text("背景不透明度",13),alpha),percent);
        AutomationProperties.SetName(background,"任务栏背景");
        AutomationProperties.SetName(alpha,"任务栏背景不透明度");
        var selectors = new Button[3];
        var preview = new Border
        {
            CornerRadius = new CornerRadius(9), Background = Brush(Dark ? "182332" : "EDF3FC"),
            Padding = new Thickness(14,10,14,10), MinHeight = 80
        };
        var host = Col(3);
        var optionHost = Col(6);
        var hint = HeatmapNote("", Sub);
        void Paint(bool animate)
        {
            for (int i = 0; i < selectors.Length; i++)
            {
                selectors[i].Style = (Style)Resources[style == i ? "AccentButtonStyle" : "SubtleButtonStyle"];
                AutomationProperties.SetHelpText(selectors[i], i == style ? "已选中" : "选择此样式");
            }
            opacityLine.Visibility=backdrop==2?Visibility.Visible:Visibility.Collapsed;
            percent.Text=opacity+"%";
            var group = Col(6);
            group.Children.Add(Pair(Text("样式预览",11,true,Sub),Text("示例数据",11,false,Sub)));
            var metrics = Row();
            metrics.Spacing=0;
            metrics.HorizontalAlignment=HorizontalAlignment.Center;
            string[] ink=Dark ? ["74C6FF","C2B9E6","81CFCB","BDC8DB","8FC1EF","C2B9E6"] :
                ["0067C6","63529D","206E76","51637F","326596","63529D"];
            string[] names=["↓","CPU","GPU","温度","RAM","键"];
            string[] values=["8.6M","23%","16%","52°","46%","258"];
            UIElement Reading(string label,string value,int color,bool small=false)
            {
                var pair=Row(Text(label,11,true,ink[color]),Text(value,small?11:12,true));
                pair.Spacing=4;
                return pair;
            }
            void Cell(UIElement body)
            {
                if (separators.IsChecked==true && metrics.Children.Count>0)
                    metrics.Children.Add(new Border {Width=1,Height=14,Background=Brush(Sub),Opacity=.32});
                metrics.Children.Add(new Border {Child=body,Padding=new Thickness(8,0,8,0),VerticalAlignment=VerticalAlignment.Center});
            }
            StackPanel Stack(UIElement top, UIElement bottom)
            {
                var pair=Col(0);
                pair.Children.Add(top);
                pair.Children.Add(bottom);
                return pair;
            }
            int[] chosen=order.Select(k=>k-'1').Where(i=>(mask&(1<<i))!=0).ToArray();
            bool pairedLoad=false;
            for(int j=0;j<chosen.Length;j++)
            {
                int i=chosen[j];
                bool aligned=pairedLoad && i==3;
                pairedLoad=false;
                if (i==5 || (i==0 && style!=2))
                {
                    var a=i==0?Reading("↑",style==1?"1.2 MB/s":"1.2M",0,style==1):Reading("键","258",0);
                    var b=i==0?Reading("↓",style==1?"8.6 MB/s":"8.6M",2,style==1):Reading("鼠","78",2);
                    Cell(style==1?Stack(a,b):Row(a,b));
                }
                else if(style==1)
                {
                    if(aligned) Cell(Stack(Text("52°C",12,true,ink[3]),Text("45°C",12,true,ink[3])));
                    else if(i==3) Cell(Stack(Reading("CPU","52°C",3,true),Reading("GPU","45°C",3,true)));
                    else if(j+1<chosen.Length && chosen[j+1] is 1 or 2 or 4)
                    {
                        int next=chosen[++j];
                        pairedLoad=i==1 && next==2;
                        Cell(Stack(Reading(names[i],values[i],i),Reading(names[next],values[next],next)));
                    }
                    else
                    {
                        var one=Stack(Text(names[i],11,true,ink[i]),Text(values[i],12,true));
                        foreach(var e in one.Children.Cast<FrameworkElement>()) e.HorizontalAlignment=HorizontalAlignment.Center;
                        Cell(one);
                    }
                }
                else if(style==2)
                {
                    var cell=Col(3);
                    cell.Children.Add(Reading(names[i],values[i],i,true));
                    cell.Children.Add(Meter(new[]{.62,.23,.16,.52,.46,.33}[i],ink[i],3));
                    Cell(cell);
                }
                else Cell(Reading(names[i],values[i],i));
            }
            var fill=Brush(Card);
            fill.Opacity=backdrop==0?0:backdrop==1 ? .25 : opacity/100.0;
            var rail=new Border { Child=metrics, Background=fill, Padding=new Thickness(1,4,1,4),
                CornerRadius=new CornerRadius(backdrop==1?7:10) };
            group.Children.Add(new Viewbox {Child=rail,Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,Height=48});
            preview.Child = group;
            hint.Text = enabled.IsOn ? "在任务栏空位显示，空间不足时会精简或隐藏。悬停看详情，滚轮切换，单击进入统计。"
                : "关闭时不占用任务栏。开启后可单独使用，也能与桌面组件同时显示。";
            if (animate) Reveal(group,true);
        }
        bool syncing = false;
        void Options()
        {
            optionHost.Children.Clear();
            for (int j=0; j<order.Length; j++)
            {
                int position = j, i = order[j]-'1';
                var box = new CheckBox { Content = items[i], IsChecked = (mask & (1 << i)) != 0, MinWidth = 70 };
                box.Click += (_,_) =>
                {
                    int next = box.IsChecked == true ? mask | 1 << i : mask & ~(1 << i);
                    if (next == 0) { box.IsChecked = true; hint.Text = "至少保留一项指标。要全部隐藏，请关闭任务栏监控。"; return; }
                    mask = next;
                    Save("TaskItems",mask);
                    Paint(true);
                };
                Button Move(int offset)
                {
                    var b = Flat(Icon(offset < 0 ? "\uE74A" : "\uE74B",13), () =>
                    {
                        var a = order.ToCharArray();
                        int other = position + offset;
                        if (other < 0 || other >= a.Length) return;
                        (a[position],a[other]) = (a[other],a[position]);
                        order = new string(a);
                        Save("TaskOrder",int.Parse(order));
                        Options();
                        Paint(true);
                    },(offset < 0 ? "上移" : "下移") + items[i]);
                    b.IsEnabled = position + offset >= 0 && position + offset < order.Length;
                    return b;
                }
                optionHost.Children.Add(Pair(box,Row(Move(-1),Move(1))));
            }
        }
        var fullscreen = new ToggleSwitch { IsOn = Opt("TaskHideFullscreen",1) != 0, MinWidth = 90, OnContent = "开", OffContent = "关" };
        AutomationProperties.SetName(fullscreen,"全屏时隐藏任务栏监控");
        fullscreen.Toggled += (_,_) => { if (!syncing) Save("TaskHideFullscreen", fullscreen.IsOn ? 1 : 0); };
        syncTask = () =>
        {
            syncing = true;
            backdrop=Math.Clamp(Opt("TaskBackground"),0,2);
            background.SelectedIndex=backdrop;
            separators.IsChecked=Opt("TaskSeparators")!=0;
            opacity=Math.Clamp(Opt("TaskOpacity",92),40,100);
            alpha.Value=opacity;
            fullscreen.IsOn = Opt("TaskHideFullscreen",1) != 0;
            enabled.IsOn = Opt("Taskbar") != 0;
            style = Math.Clamp(Opt("TaskStyle",1),0,2);
            mask = Opt("TaskItems",15)&63;
            if (mask == 0) mask = 15;
            order = TaskSequence(Opt("TaskOrder",123456));
            Paint(false);
            Options();
            syncing = false;
        };
        background.SelectionChanged+=(_,_)=>{
            if(syncing || background.SelectedIndex<0 || backdrop==background.SelectedIndex)return;
            backdrop=background.SelectedIndex;
            Save("TaskBackground",backdrop);
            Paint(true);
        };
        separators.Click+=(_,_)=>{Save("TaskSeparators",separators.IsChecked==true?1:0);Paint(false);};
        // Preview the thumb locally. Only write after a brief pause in input.
        int change=0, panelVersion=version;
        alpha.ValueChanged+=async (_,_)=>{
            if(syncing || opacity==(int)alpha.Value)return;
            int ticket=++change;
            opacity=(int)alpha.Value;
            percent.Text=opacity+"%";
            if(preview.Child is StackPanel group && group.Children.Last() is Viewbox {Child:Border b} && backdrop==2)
                b.Background.Opacity=opacity/100.0;
            await Task.Delay(180);
            if(!moving && !closed && ticket==change && version==panelVersion) Save("TaskOpacity",opacity);
        };
        enabled.Toggled += (_,_) =>
        {
            if (syncing || moving) return;
            Save("Taskbar",enabled.IsOn ? 1 : 0);
            Paint(true);
        };
        for (int i=0;i<styles.Length;i++)
        {
            int index = i;
            selectors[i] = Btn(styles[i],() => { style = index; Save("TaskStyle",style); Paint(true); });
            selectors[i].HorizontalAlignment = HorizontalAlignment.Stretch;
            selectors[i].Padding = new Thickness(2,6,2,6);
        }
        Paint(false);
        Options();
        host.Children.Add(new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(3),
            Background = Brush(Dark ? "303B4E" : "E3EBF8"), Child = Columns(selectors,3,!tiny) });
        var details = Col(8);
        details.Children.Add(optionHost);
        var appearance=Leading(Text("背景",13),background);
        return Panel("",Pair(title,enabled),host,preview,
            tiny ? StackAppearance() : Pair(appearance,separators),opacityLine,
            Pair(Text("全屏时隐藏任务栏监控"),fullscreen),SettingsFold("显示项目与排列顺序",details),hint);
        StackPanel StackAppearance()
        {
            var row=Col(2);
            row.Children.Add(appearance);
            row.Children.Add(separators);
            return row;
        }
    }
}
