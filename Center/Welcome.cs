using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    async Task Welcome(bool preview=false)
    {
        if (closed || moving || openDialog!=null || (!preview && Opt("WelcomeDone")!=0)) return;
        var body=Col(14);
        var modes=new RadioButtons { Header=Loc.T("显示方式"), MaxColumns=1 };
        int mode=Math.Clamp(Opt("Mode"),0,3);
        bool task=Opt("Taskbar")!=0;
        int initial=task && mode==3 ? 4 : mode;
        string[] labels=[Loc.T("横向悬浮窗"),Loc.T("竖向贴边"),Loc.T("完全贴边 · 保留细条"),Loc.T("仅托盘 · 隐藏桌面组件"),Loc.T("任务栏监控 · 双行紧凑")];
        if(task && mode<3) labels[mode]+=Loc.T(" + 任务栏");
        foreach (var label in labels) modes.Items.Add(label);
        modes.SelectedIndex=initial;
        body.Children.Add(modes);
        var note=HeatmapNote(Loc.T("汐在本机统计资源、应用和键鼠活动。关闭窗口后仍在运行，可从托盘暂停或退出。"),Sub);
        body.Children.Add(new Border { Child=note,Padding=new Thickness(13),CornerRadius=new CornerRadius(9),
            Background=Brush(Dark?"202936":"EFF5FD") });
        var startButton=new Button { Content=Loc.T("开始使用"),Style=(Style)Resources["AccentButtonStyle"],MinWidth=108 };
        var options=new Button {Content=Loc.T("查看设置")};
        body.Children.Add(Pair(options,startButton));
        bool settings=false;
        var operation=ShowInfo(Loc.T("欢迎使用汐"),body,icons[1]);
        var dialog=openDialog;
        void Accept(bool go)
        {
            if(dialog==null || closed || moving) return;
            int selected=modes.SelectedIndex;
            if (selected<0 || selected>4) return;
            if (selected!=initial)
            {
                int next=selected==4?3:selected;
                if(next==3 && mode!=3) WritePrivateProfileString("Xi","LastMode",mode.ToString(),ini);
                if(!WritePrivateProfileString("Xi","Mode",next.ToString(),ini) ||
                   !WritePrivateProfileString("Xi","Taskbar",selected==4?"1":"0",ini))
                { note.Text=Loc.T("设置保存失败，请检查数据目录的写入权限。");return; }
            }
            if (!WritePrivateProfileString("Xi","WelcomeDone","1",ini))
            { note.Text=Loc.T("无法保存启动设置，请检查数据目录权限。");return; }
            if(core!=0) PostMessage(core,0x8003,0,0);
            settings=go;
            dialog.Hide();
        }
        startButton.Click+=(_,_)=>Accept(false);
        options.Click+=(_,_)=>Accept(true);
        if (preview)
        {
            if(dialog?.Content is not FrameworkElement visual) throw new Exception("Missing welcome dialog");
            await Task.Delay(450);
            await Capture(Loc.English ? "en-welcome" : "welcome",visual);
            if (modes.SelectedIndex!=initial) throw new Exception("Wrong initial welcome choice");
            dialog?.Hide();
        }
        await operation;
        if (!closed && !moving && settings) Go(11);
    }
}
