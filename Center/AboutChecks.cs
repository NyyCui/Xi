using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    async Task CheckAbout()
    {
        if (!test || page != 11) throw new InvalidOperationException("About checks require the settings test page");
        var panel = content.Children.OfType<FrameworkElement>().Single(e => e.Tag as string == "Xi.About");
        if (!Elements<TextBlock>(panel).Any(t => t.Text == "v" + XiRelease.Installed) || XiRelease.Installed.Contains('+'))
            throw new Exception("Missing or invalid installed version");
        await Capture(Loc.English ? "en-about" : "about",panel);

        const string fixture = """
        {"tag_name":"v1.5.0","draft":false,"prerelease":false,
         "assets":[{"name":"Xi-win-x64.zip","state":"uploaded","size":67091290,"browser_download_url":"https://example.invalid/file"}],
         "body":"## 汐\n\n- 键盘热力图可以按应用查看。\n- 资源监控新增分钟快照，可展开到进程。\n- 优化窄窗口中的弹窗布局。"}
        """;
        const string notes = "### English\n- **Open** the menu\n* Settings\n### 简体中文\n- 打开侧栏\n- 设置";
        if (!XiRelease.Notes(notes,true).SequenceEqual(["Open the menu","Settings"]) ||
            !XiRelease.Notes(notes,false).SequenceEqual(["打开侧栏","设置"]) ||
            XiRelease.Notes("- " + new string('a',169) + "🌊xy",false).Single().Length != 170)
            throw new Exception("Release language or truncated emoji");
        var release = XiRelease.Parse(Encoding.UTF8.GetBytes(fixture));
        if (!release.NewerThan("1.4.9") || release.NewerThan("1.10.0") || release.NewerThan("1.5.0") ||
            !release.NewerThan("1.5.0-beta.2") || release.Changes.Length != 3 ||
            release.Download != "https://github.com/NyyCui/Xi/releases/download/v1.5.0/Xi-win-x64.zip")
            throw new Exception("Release comparison, notes or download origin");
        foreach (var invalid in new[] { fixture.Replace("false","true"), fixture.Replace("v1.5.0","v1.5.0-beta"),
            fixture.Replace("v1.5.0","v1.5.0/path") })
        {
            try { XiRelease.Parse(Encoding.UTF8.GetBytes(invalid)); throw new Exception("Not a stable release"); }
            catch (InvalidDataException) { }
        }
        if (Loc.English) release = release with { Changes = XiRelease.Notes(notes,true) };
        int attempts = 0;
        await UpdateDialog(_ => ++attempts == 1 ? Task.FromException<XiRelease>(new HttpRequestException())
            : Task.FromResult(release),preview:true);
        if (attempts != 2) throw new Exception("Update retry count");
    }

    async Task PreviewUpdate(ContentDialog dialog,StackPanel host)
    {
        try
        {
            await Task.Delay(380);
            var retry = Elements<Button>(host).Single(b => b.Tag as string == "Xi.Retry");
            ((IInvokeProvider)new ButtonAutomationPeer(retry).GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(300);
            if (dialog.Content is not Grid modal || !Elements<TextBlock>(host).Any(t => t.Text.Contains(Loc.English ? "What's new" : "更新内容")) ||
                Elements<ScrollViewer>(modal).Any(s => s.ScrollableWidth > 1))
                throw new Exception("Invalid update view");
            await Capture(Loc.English ? "en-update" : "update",modal);
        }
        finally { dialog.Hide(); }
    }
}
