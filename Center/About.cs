using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    Button ProjectLink(string glyph, string title, string suffix)
    {
        var label = Pair(Leading(Icon(glyph,15,Accent),Text(title,13)),Icon("\uE8A7",11,Sub));
        var link = Flat(label, () => OpenProject(XiRelease.Repository + suffix), title + Loc.T(" · 在浏览器打开"));
        link.HorizontalAlignment = link.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        link.Padding = new Thickness(10,9,10,9);
        link.CornerRadius = new CornerRadius(7);
        return link;
    }

    async void OpenProject(string url)
    {
        if (closed || moving || test) return;
        try { if (await Windows.System.Launcher.LaunchUriAsync(new Uri(url))) return; }
        catch (Exception) { /* No handler for HTTPS on this system. */ }
        if (closed || moving) return;
        DismissDialogThen(() => Info(Loc.T("无法打开浏览器"), new TextBlock
        {
            Text = Loc.T("请复制链接到浏览器打开。\n\n") + url, IsTextSelectionEnabled = true
        }));
    }

    UIElement AboutPanel()
    {
        var logo = new Border
        {
            Width = 54, Height = 54, CornerRadius = new CornerRadius(14), Child = Wave(),
            Padding = new Thickness(11,14,10,12), Background = Brush(Dark ? "202F45" : "EAF3FF")
        };
        var identity = Col(4);
        identity.Children.Add(Row(Text(Loc.T("汐 · Xi"),20,true), new Border
        {
            Child = Text("v" + XiRelease.Installed,12,true,Accent),
            CornerRadius = new CornerRadius(5), Padding = new Thickness(7,3,7,3),
            Background = Brush(Dark ? "233D58" : "E9F3FF")
        }));
        identity.Children.Add(HeatmapNote(Loc.T("Windows 桌面监控与使用统计  ·  x64"),Sub));
        var brand = Leading(logo,identity);
        var check = Btn(Row(Icon("\uE895",14),Text(Loc.T("检查更新"))), ShowUpdates, true);
        AutomationProperties.SetName(check,Loc.T("检查更新"));
        check.VerticalAlignment = VerticalAlignment.Center;
        ToolTipService.SetToolTip(check,Loc.T("从 GitHub 查询最新正式版"));
        var card = Col(13);
        card.Children.Add(Text(Loc.T("关于汐"),16,true));
        if (tiny)
        {
            card.Children.Add(brand);
            check.HorizontalAlignment = HorizontalAlignment.Stretch;
            card.Children.Add(check);
        }
        else card.Children.Add(Pair(brand,check));
        card.Children.Add(new Border { Height = 1, Background = Brush(DetailLine) });
        var links = Columns([
            ProjectLink("\uE943",Loc.T("GitHub 仓库"),""),
            ProjectLink("\uE81C",Loc.T("更新日志"),"/releases"),
            ProjectLink("\uE939",Loc.T("问题反馈"),"/issues"),
            ProjectLink("\uE72E",Loc.T("隐私说明"),"/blob/main/docs/PRIVACY.md"),
            ProjectLink("\uE8A5",Loc.T("GPL-3.0 许可"),"/blob/main/LICENSE"),
            ProjectLink("\uE8D4",Loc.T("第三方组件许可"),"/blob/main/THIRD_PARTY_NOTICES.md")
        ],tiny ? 1 : 3);
        links.RowSpacing = 3;
        card.Children.Add(links);
        var panel = (FrameworkElement)Panel("",card);
        panel.Tag = "Xi.About";
        return panel;
    }

    async void ShowUpdates()
    {
        if (closed || moving || openDialog != null || test) return;
        try { await UpdateDialog(XiRelease.Latest); }
        catch (System.Runtime.InteropServices.COMException) { /* The window is closing. */ }
    }

    FrameworkElement UpdateSummary(UIElement icon, string headline, string detail)
    {
        var labels = Col(5);
        var title = Text(headline,17,true);
        title.TextWrapping = TextWrapping.Wrap;
        labels.Children.Add(title);
        labels.Children.Add(HeatmapNote(detail,Sub));
        return new Border
        {
            Child = Leading(icon,labels), Background = Brush(Dark ? "202B3A" : "F2F7FE"),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(16,15,16,15)
        };
    }

    void UpdateResult(StackPanel host, XiRelease release)
    {
        bool newer = release.NewerThan(XiRelease.Installed);
        string details = Loc.T("当前版本  v") + XiRelease.Installed;
        if (release.Published is { } date) details += (Loc.English ? $"    ·    Released {date.LocalDateTime:yyyy-MM-dd}" : $"    ·    发布于 {date.LocalDateTime:yyyy-MM-dd}");
        bool ahead = !newer && XiRelease.Installed != release.Number.ToString();
        host.Children.Clear();
        host.Children.Add(UpdateSummary(Icon(newer ? "\uE898" : "\uE73E",24,newer ? Accent : Dark ? "68DDB7" : "087752"),
            newer ? (Loc.English ? $"Update available  v{release.Number}" : $"发现新版本  v{release.Number}") : ahead ? (Loc.English ? $"Latest release  v{release.Number}" : $"最新正式版  v{release.Number}") : Loc.T("已是最新版本"), details));

        if (release.Changes.Length > 0)
        {
            var list = Col(10);
            list.Children.Add(Text((Loc.English ? $"What's new in v{release.Number}" : $"v{release.Number} 更新内容"),14,true));
            foreach (string line in release.Changes)
            {
                var text = HeatmapNote(line,Sub);
                text.FontSize = 13;
                var dot = new Border { Width=5, Height=5, CornerRadius=new CornerRadius(3), Background=Brush(Accent),
                    Margin=new Thickness(3,7,0,0), VerticalAlignment=VerticalAlignment.Top };
                list.Children.Add(Leading(dot,text));
            }
            host.Children.Add(list);
        }

        bool available = newer && release.Bytes > 0;
        if (available)
        {
            host.Children.Add(HeatmapNote(Loc.T("请从托盘退出汐，将新版完整解压到新文件夹，再打开 Xi.exe。"),Sub));
        }
        else if (newer) host.Children.Add(HeatmapNote(Loc.T("绿色包暂未就绪，请稍后查看发布页。"),Sub));
        var pageLink = Flat(Text(Loc.T("完整发布说明  ↗"),13,true,Accent),() => OpenProject(release.Page),Loc.T("在浏览器打开本次发布"));
        var action = available ?
            Btn((Loc.English ? $"Download x64 ZIP  ·  {release.Bytes / 1048576d:0.#} MiB" : $"下载 x64 绿色版  ·  {release.Bytes / 1048576d:0.#} MiB"), () => OpenProject(release.Download),true) :
            Btn(Loc.T("关闭"),() => { if (!dismissingDialog) openDialog?.Hide(); });
        UpdateActions(host,pageLink,action);
    }

    void UpdateActions(StackPanel host, Button link, Button action)
    {
        host.Children.Add(new Border { Height=1, Background=Brush(DetailLine) });
        if (tiny)
        {
            host.Children.Add(link);
            action.HorizontalAlignment = HorizontalAlignment.Stretch;
            host.Children.Add(action);
        }
        else host.Children.Add(Pair(link,action));
    }

    async Task UpdateDialog(Func<CancellationToken,Task<XiRelease>> fetch, bool preview=false)
    {
        using var cancel = new CancellationTokenSource();
        var host = Col(16);
        var operation = ShowInfo(preview ? Loc.T("检查更新 · 示例") : Loc.T("检查更新"),host,"\uE895");
        var dialog = openDialog;
        if (dialog == null) { await operation; return; }
        void Stop(ContentDialog sender, ContentDialogClosingEventArgs args) => cancel.Cancel();
        dialog.Closing += Stop;
        bool reading = false;
        async void Read()
        {
            if (reading || closed || dialog != openDialog || dismissingDialog) return;
            reading = true;
            var token = cancel.Token;
            var ring = new ProgressRing { Width=26, Height=26, IsActive=motion };
            host.Children.Clear();
            host.Children.Add(UpdateSummary(motion ? ring : Icon("\uE895",22,Accent),
                Loc.T("正在查询 GitHub…"),Loc.T("当前版本  v") + XiRelease.Installed));
            try
            {
                var latest = await fetch(token);
                if (!closed && dialog == openDialog && !token.IsCancellationRequested) UpdateResult(host,latest);
            }
            catch (Exception ex)
            {
                if (closed || dialog != openDialog || token.IsCancellationRequested) return;
                host.Children.Clear();
                host.Children.Add(UpdateSummary(Icon("\uE946",23,Accent),Loc.T("暂时无法检查更新"),XiRelease.Error(ex)));
                var retry = Btn(Loc.T("重新检查"),Read,true);
                retry.Tag = "Xi.Retry";
                UpdateActions(host,Flat(Text(Loc.T("前往发布页  ↗"),13,true,Accent),
                    () => OpenProject(XiRelease.Repository + "/releases"),Loc.T("在浏览器打开发布页")), retry);
            }
            finally { if (!closed) ring.IsActive = false; reading = false; }
        }
        Read();
        try
        {
            if (preview) await PreviewUpdate(dialog,host);
            await operation;
        }
        finally
        {
            dialog.Closing -= Stop;
            cancel.Cancel();
        }
    }
}
