using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;

namespace Xi;
public partial class App
{
    Action? syncTask, flushTaskbar;
    void FlushTaskbar()
    {
        var pending = flushTaskbar;
        flushTaskbar = null;
        pending?.Invoke();
    }
    static string TaskSequence(int order)
    {
        var digits = order.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return digits.Length == 6 && digits.Order().SequenceEqual("123456") ? digits : "123456";
    }

    UIElement TaskbarCard()
    {
        var enabled = new ToggleSwitch { IsOn = Opt("Taskbar") != 0, MinWidth = 82, OnContent = Loc.T("开"), OffContent = Loc.T("关") };
        AutomationProperties.SetName(enabled, Loc.T("显示任务栏监控"));
        var body = Col(dense ? 8 : 12);
        body.Children.Add(Pair(SettingTitle("\uE9D9", Loc.T("任务栏监控")), enabled));

        // Don't construct previews or the advanced controls while off.
        bool syncing = false;
        Action? refresh = null, flush = null;
        void Display()
        {
            if (!enabled.IsOn)
            {
                flush?.Invoke();
                flush = null;
                if (body.Children.Count > 1) body.Children.RemoveAt(1);
                refresh = null;
                return;
            }
            if (refresh == null) body.Children.Add(TaskbarOptions(out refresh, out flush));
            else refresh();
        }
        flushTaskbar = () => flush?.Invoke();
        syncTask = () =>
        {
            syncing = true;
            try { enabled.IsOn = Opt("Taskbar") != 0; Display(); }
            finally { syncing = false; }
        };
        enabled.Toggled += (_, _) =>
        {
            if (syncing || moving) return;
            Save("Taskbar", enabled.IsOn ? 1 : 0);
            if (enabled.IsOn != (Opt("Taskbar") != 0)) syncTask?.Invoke();
            else Display();
        };
        Display();
        return Panel("", body);
    }

    UIElement TaskbarOptions(out Action refresh, out Action flush)
    {
        string[] styles = [Loc.T("A  极简数字"), Loc.T("B  双行紧凑"), Loc.T("C  微型仪表")];
        string[] items = [Loc.T("网速"), "CPU", "GPU", Loc.T("温度"), Loc.T("内存"), Loc.T("键鼠")];
        int style = Math.Clamp(Opt("TaskStyle",1), 0, 2);
        int mask = Opt("TaskItems",15) & 63;
        if (mask == 0) mask = 15;
        string order = TaskSequence(Opt("TaskOrder",123456));
        int backdrop=Math.Clamp(Opt("TaskBackground"),0,2);
        int opacity=Math.Clamp(Opt("TaskOpacity",92),40,100);
        var background=new ComboBox { ItemsSource=new[]{Loc.T("原生透明"),Loc.T("轻柔半透明"),Loc.T("独立胶囊")}, SelectedIndex=backdrop, MinWidth=136 };
        var temperature = new ComboBox
        {
            ItemsSource = new[] { Loc.T("CPU 与 GPU"), Loc.T("仅 CPU"), Loc.T("仅 GPU") },
            SelectedIndex = Math.Clamp(Opt("TaskTemperature"), 0, 2),
            MinWidth = 136
        };
        AutomationProperties.SetName(temperature, Loc.T("任务栏温度显示"));
        var separators=new CheckBox { Content=Loc.T("显示分隔线"), IsChecked=Opt("TaskSeparators")!=0 };
        var alpha=new Slider { Minimum=40, Maximum=100, StepFrequency=1, Value=opacity, MinWidth=100 };
        var percent=Text(opacity+"%",13,true);
        var opacityLine=Pair(Leading(Text(Loc.T("背景不透明度"),13),alpha),percent);
        AutomationProperties.SetName(background,Loc.T("任务栏背景"));
        AutomationProperties.SetName(alpha,Loc.T("任务栏背景不透明度"));
        var selectors = new Button[3];
        var preview = new Border
        {
            CornerRadius = new CornerRadius(9), Background = Brush(Dark ? "182332" : "EDF3FC"),
            Padding = new Thickness(14,10,14,10), MinHeight = 80
        };
        var host = Col(dense ? 8 : 12);
        var optionHost = Col(3);
        var checks = new CheckBox[items.Length];
        var temperatureRow = Pair(Text(Loc.T("显示温度"), 13), temperature);
        var hint = HeatmapNote("", Sub);
        void Paint(bool animate)
        {
            for (int i = 0; i < selectors.Length; i++)
            {
                selectors[i].Style = (Style)Resources[style == i ? "AccentButtonStyle" : "SubtleButtonStyle"];
                AutomationProperties.SetHelpText(selectors[i], i == style ? Loc.T("已选中") : Loc.T("选择此样式"));
            }
            opacityLine.Visibility=backdrop==2?Visibility.Visible:Visibility.Collapsed;
            temperatureRow.Visibility = (mask & 8) != 0 ? Visibility.Visible : Visibility.Collapsed;
            percent.Text=opacity+"%";
            var group = Col(6);
            group.Children.Add(Pair(Text(Loc.T("预览"),12,true,Sub),Text(Loc.T("示例数据"),12,false,Sub)));
            var metrics = Row();
            metrics.Spacing=0;
            metrics.HorizontalAlignment=HorizontalAlignment.Center;
            string[] ink=Dark ? ["74C6FF","C2B9E6","81CFCB","FFCA77","8FC1EF","C2B9E6"] :
                ["0067C6","63529D","206E76","A45900","326596","63529D"];
            string[] names=["↓","CPU","GPU","","RAM",Loc.T("键")];
            string[] values=["8.6M","23%","16%","","46%","258"];
            UIElement Reading(string label,string value,int color,bool small=false)
            {
                var pair=Row(Text(label,11,true,ink[color]),Text(value,small?11:12,true,color==3 ? ink[3] : null));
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
                    var a=i==0?Reading("↑",style==1?"1.2 MB/s":"1.2M",0,style==1):Reading(Loc.T("键"),"258",0);
                    var b=i==0?Reading("↓",style==1?"8.6 MB/s":"8.6M",2,style==1):Reading(Loc.T("鼠"),"78",2);
                    Cell(style==1?Stack(a,b):Row(a,b));
                }
                else if (i == 3)
                {
                    int selection = temperature.SelectedIndex;
                    var symbol = Icon("\uE9CA",14,ink[3]);
                    AutomationProperties.SetName(symbol,Loc.T("温度"));
                    var thermal = Row(symbol);
                    thermal.Spacing = 5;
                    if (selection == 0 && style == 1)
                        thermal.Children.Add(aligned
                            ? Stack(Text("52°C",12,true,ink[3]),Text("45°C",12,true,ink[3]))
                            : Stack(Reading("CPU","52°C",3,true),Reading("GPU","45°C",3,true)));
                    else
                    {
                        var readings = Row();
                        readings.Spacing = 12;
                        void TemperatureCell(string label, int degrees)
                        {
                            if (style == 1)
                            {
                                var one = Stack(Text(label,11,true,ink[3]),Text($"{degrees}°C",12,true,ink[3]));
                                foreach (var e in one.Children.Cast<FrameworkElement>()) e.HorizontalAlignment = HorizontalAlignment.Center;
                                readings.Children.Add(one);
                                return;
                            }
                            var reading = Reading(label, $"{degrees}°C", 3, style == 2);
                            readings.Children.Add(style == 0 ? reading : Stack(reading, Meter(degrees / 100d, ink[3], 3)));
                        }
                        if (selection != 2) TemperatureCell("CPU", 52);
                        if (selection != 1) TemperatureCell("GPU", 45);
                        thermal.Children.Add(readings);
                    }
                    Cell(thermal);
                }
                else if(style==1)
                {
                    if(j+1<chosen.Length && chosen[j+1] is 1 or 2 or 4)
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
            hint.Text = Loc.T("悬停看详情，单击打开统计，右键调整显示。");
            if (animate) Reveal(group,true);
        }
        bool syncing = false;
        for (int index = 0; index < items.Length; index++)
        {
            int bit = 1 << index;
            var box = checks[index] = new CheckBox
            {
                Content = items[index], IsChecked = (mask & bit) != 0,
                MinWidth = 0, Padding = new Thickness(6, 0, 0, 0)
            };
            box.Click += (_, _) =>
            {
                int next = box.IsChecked == true ? mask | bit : mask & ~bit;
                if (next == 0)
                {
                    box.IsChecked = true;
                    hint.Text = Loc.T("至少保留一项。");
                    return;
                }
                mask = next;
                Save("TaskItems", mask);
                Paint(true);
            };
        }
        void Arrange()
        {
            optionHost.Children.Clear();
            for (int j=0; j<order.Length; j++)
            {
                int position = j, i = order[j]-'1';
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
                        Arrange();
                        Paint(true);
                    },(offset < 0 ? Loc.T("上移") : Loc.T("下移")) + items[i]);
                    b.IsEnabled = position + offset >= 0 && position + offset < order.Length;
                    return b;
                }
                optionHost.Children.Add(Pair(Leading(Text($"{position+1}",12,true,Sub), Text(items[i],13)),Row(Move(-1),Move(1))));
            }
        }
        var fullscreen = new ToggleSwitch { IsOn = Opt("TaskHideFullscreen",1) != 0, MinWidth = 90, OnContent = Loc.T("开"), OffContent = Loc.T("关") };
        AutomationProperties.SetName(fullscreen,Loc.T("全屏时隐藏任务栏监控"));
        fullscreen.Toggled += (_,_) => { if (!syncing) Save("TaskHideFullscreen", fullscreen.IsOn ? 1 : 0); };
        int panelVersion = version;
        Microsoft.UI.Dispatching.DispatcherQueueTimer? delay = null;
        bool pending = false;
        void CommitOpacity()
        {
            if (!pending || moving || closed || panelVersion != version) return;
            pending = false;
            delay?.Stop();
            Save("TaskOpacity", opacity);
        }
        flush = CommitOpacity;
        refresh = () =>
        {
            syncing = true;
            try
            {
                var old = (style, mask, order, backdrop, temperature.SelectedIndex, separators.IsChecked, opacity);
                backdrop = Math.Clamp(Opt("TaskBackground"), 0, 2);
                background.SelectedIndex = backdrop;
                temperature.SelectedIndex = Math.Clamp(Opt("TaskTemperature"), 0, 2);
                separators.IsChecked = Opt("TaskSeparators") != 0;
                if (!pending) opacity = Math.Clamp(Opt("TaskOpacity", 92), 40, 100);
                alpha.Value = opacity;
                fullscreen.IsOn = Opt("TaskHideFullscreen", 1) != 0;
                style = Math.Clamp(Opt("TaskStyle", 1), 0, 2);
                mask = Opt("TaskItems", 15) & 63;
                if (mask == 0) mask = 15;
                for (int i = 0; i < checks.Length; i++) checks[i].IsChecked = (mask & (1 << i)) != 0;
                string updated = TaskSequence(Opt("TaskOrder", 123456));
                if (updated != order)
                {
                    order = updated;
                    if (optionHost.Children.Count != 0) Arrange();
                }
                if (old != (style, mask, order, backdrop, temperature.SelectedIndex, separators.IsChecked, opacity)) Paint(false);
            }
            finally { syncing = false; }
        };
        background.SelectionChanged+=(_,_)=>{
            if(syncing || background.SelectedIndex<0 || backdrop==background.SelectedIndex)return;
            backdrop=background.SelectedIndex;
            Save("TaskBackground",backdrop);
            Paint(true);
        };
        temperature.SelectionChanged += (_,_) =>
        {
            if (syncing || moving || temperature.SelectedIndex < 0) return;
            Save("TaskTemperature", temperature.SelectedIndex);
            Paint(true);
        };
        separators.Click+=(_,_)=>{Save("TaskSeparators",separators.IsChecked==true?1:0);Paint(false);};
        // Preview the thumb locally. Only write after a brief pause in input.
        alpha.ValueChanged+=(_,_)=>{
            if(syncing || closed || moving || panelVersion!=version || opacity==(int)alpha.Value)return;
            pending = true;
            opacity=(int)alpha.Value;
            percent.Text=opacity+"%";
            if(preview.Child is StackPanel group && group.Children.Last() is Viewbox {Child:Border b} && backdrop==2)
                b.Background.Opacity=opacity/100.0;
            if (delay == null)
            {
                delay = alpha.DispatcherQueue.CreateTimer();
                delay.Interval = TimeSpan.FromMilliseconds(180);
                delay.IsRepeating = false;
                delay.Tick += (_, _) => CommitOpacity();
            }
            delay.Stop();
            delay.Start();
        };

        for (int i=0;i<styles.Length;i++)
        {
            int index = i;
            selectors[i] = Btn(styles[i],() => { style = index; Save("TaskStyle",style); Paint(true); });
            selectors[i].HorizontalAlignment = HorizontalAlignment.Stretch;
            selectors[i].Padding = new Thickness(2,6,2,6);
        }
        Paint(false);
        host.Children.Add(new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(3),
            Background = Brush(Dark ? "303B4E" : "E3EBF8"), Child = Columns(selectors,3,!tiny) });
        host.Children.Add(preview);
        var metricGrid = Col(4);
        metricGrid.Children.Add(Text(Loc.T("显示指标"), 13, true));
        metricGrid.Children.Add(Columns(checks, tiny ? 2 : narrow ? 3 : 6, true));
        metricGrid.Children.Add(hint);
        host.Children.Add(metricGrid);
        host.Children.Add(temperatureRow);

        var details = Col(10);
        var appearance = Leading(Text(Loc.T("背景"), 13), background);
        details.Children.Add(tiny ? StackAppearance() : Pair(appearance, separators));
        details.Children.Add(opacityLine);
        details.Children.Add(Pair(Text(Loc.T("全屏时隐藏")), fullscreen));
        details.Children.Add(Text(Loc.T("排列顺序"), 13, true));
        details.Children.Add(optionHost);
        var advanced = SettingsFold(Loc.T("高级设置"), details);
        advanced.Expanding += (_, _) => { if (optionHost.Children.Count == 0) Arrange(); };
        host.Children.Add(advanced);
        return host;
        StackPanel StackAppearance()
        {
            var row=Col(2);
            row.Children.Add(appearance);
            row.Children.Add(separators);
            return row;
        }
    }
}
