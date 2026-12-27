using Microsoft.Data.Sqlite;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    async Task CheckHealthUi()
    {
        if (!test || core != 0 || Path.GetFileName(dir) != "testdata")
            throw new InvalidOperationException("Diagnostics tests require an isolated fixture");
        static void Require(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("Diagnostics: " + label);
        }
        // Open and leave immediately to exercise cancellation before attaching a new reader.
        Go(8);
        Go(11);
        Go(8);
        await AwaitPage();
        Require(readingHealth == null && Elements<ComboBox>(content)
            .Any(c => AutomationProperties.GetName(c) == "筛选系统事件"),"reader lifetime");

        // Only aggregate counts leave the real, read-only scan. Locked-down machines
        // can deny access, in which case a partial result must be visibly marked.
        long stop = DateTimeOffset.Now.ToUnixTimeSeconds() + 1;
        string status = await Task.Run(() =>
        {
            var live = new HealthLog();
            live.Windows(stop - 7*86400,stop,CancellationToken.None);
            return $"Application matches={live.AppsRead}, system matches={live.SystemRead}, events={live.Timeline().Length}, warnings={string.Join(", ",live.Warnings)}";
        });
        File.WriteAllText(Path.Combine(dir,"health-check.txt"),status);

        var data = new HealthLog();
        long t = From + 15*3600 + 51*60;
        void Record(int offset, string source, int id, string? name = null)
            => data.Items.Add(data.Decode(t+offset,source,id,name) ?? throw new Exception("Missing event type"));
        Record(-5900,"Microsoft-Windows-Kernel-General",12);
        Record(-5890,"Microsoft-Windows-Kernel-Power",41);
        Record(-5880,"EventLog",6008);
        Record(-5820,"Microsoft-Windows-WER-SystemErrorReporting",1001);
        Record(-5020,"Microsoft-Windows-WindowsUpdateClient",19);
        Record(-5000,"Microsoft-Windows-Kernel-Power",42);
        Record(-4940,"Microsoft-Windows-Kernel-Power",107);
        Record(-4938,"Microsoft-Windows-Power-Troubleshooter",1);
        Record(-2600,"Application Error",1000,"chrome.exe");
        Record(-2270,"Application Hang",1002,"Code.exe");
        Record(-2040,"Application Error",1000,@"C:\Demo\WeChatAppEx.exe");
        Record(-1890,"Application Hang",1002,"Weixin.exe");
        Record(-1550,"Application Error",1000,"chrome.exe");
        Record(-790,"Application Error",1000,"explorer.exe");
        Record(-65,"Application Hang",1002,"Weixin.exe");
        Record(0,"Application Error",1000,"chrome.exe");
        string evidence = HealthLog.Evidence(HealthKind.Crash,@"C:\Example\demo.dll","c0000005",null);
        Require(evidence == "故障模块 demo.dll   ·   异常代码 0xC0000005" &&
            HealthLog.Evidence(HealthKind.Crash,"invalid.txt","abc",null) == "" &&
            HealthLog.Evidence(HealthKind.Update,null,null,"示例更新 (KB1234567)") == "KB1234567" &&
            HealthLog.Evidence(HealthKind.UpdateFailed,null,null,"未指定更新") == "", "named evidence and redaction");
        data.Items[^1] = data.Items[^1] with { Evidence = evidence };
        data.Items.Add(new(t+80,HealthKind.Cpu,"汐",0,"持续高负载 · CPU ≥ 90% 达 3 分钟"));
        var timeline = data.Timeline();
        var ranks = data.Ranking();
        Require(timeline.Length == 14 && timeline.Single(i => i.Main.Failure).Reports.Count == 3 &&
            timeline.Single(i => i.Main.Kind == HealthKind.Resume).Reports.Count == 2 &&
            ranks.Single(i => i.Product.Title=="微信") is {Crashes:1,Hangs:2} &&
            data.Decode(t,"Wrong provider",1000) == null && data.Items.All(i => !i.Detail.Contains('\\')),
            "event families, deduplication and private paths");
        var large = new HealthLog();
        for (int i=0;i<375;i++)
            large.Items.Add(large.Decode(t+i,"Application Error",1000,"chrome.exe")!);
        Require(large.Timeline().Length == 375 && large.Ranking().Single().Total == 375,"long timeline");
        var warning = HealthPanel([],[],["应用日志无读取权限"]);
        Require(Elements<TextBlock>(warning).Any(t=>t.Text.Contains("应用日志无读取权限")),"partial results");

        var panel = HealthPanel(timeline,ranks,[]);
        panel.Background = workspace.Background;
        panel.Padding = new Microsoft.UI.Xaml.Thickness(12);
        asyncSection!.Children.Clear();
        asyncSection.Children.Add(panel);
        ScrollTo(0);
        await Task.Delay(240);
        Require(panel.IsLoaded && scroll.ScrollableWidth <= 1,"layout");
        await Capture("health",panel);
        async Task Press(string hint)
        {
            var button = Elements<Button>(panel).Single(b => AutomationProperties.GetName(b).StartsWith(hint));
            Require(button.IsEnabled,hint);
            ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(150);
        }
        bool Has(string value) => Elements<TextBlock>(panel).Any(t => t.Text == value);
        await Press("查看更早的事件");
        Require(Has("系统错误检查"),"paging");
        await Press("筛选 微信");
        Require(Has("共 3 项"),"application filter");
        await Press("清除应用筛选");
        var combo = Elements<ComboBox>(panel).First(c => AutomationProperties.GetName(c) == "筛选系统事件");
        combo.SelectedIndex = 5;
        await Task.Delay(140);
        Require(Has("共 2 项") && Has("唤醒"),"power filter");
        combo.SelectedIndex = 0;
        using var writer = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = Path.Combine(dir,"activity.db"), Pooling = false, Mode = SqliteOpenMode.ReadWrite }.ToString());
        writer.Open();
        using var query = writer.CreateCommand();
        query.Parameters.AddWithValue("$t",t);
        query.CommandText = "SELECT count(*) FROM replay WHERE t BETWEEN $t-301 AND $t+301";
        Require(Convert.ToInt64(query.ExecuteScalar()) == 0,"isolated replay");
        query.CommandText = """
            INSERT INTO replay(t,span_ms,app,pid,cpu,ram,fg,path,reason) VALUES
            ($t-301,4000,'chrome.exe',100,100,536870912,1,NULL,0),
            ($t-300,4000,'chrome.exe',100,2100,536870912,1,NULL,0),
            ($t-5,4000,'chrome.exe',100,5400,1073741824,1,NULL,1),
            ($t-5,4000,'Code.exe',101,1250,268435456,0,NULL,1),
            ($t+300,4000,'chrome.exe',100,200,536870912,1,NULL,0),
            ($t+301,4000,'chrome.exe',100,100,536870912,1,NULL,0);
            UPDATE replay SET rd_delta=4500000,wr_delta=1400000,cpu_ms=1700,rd=15000000,wr=5100000
            WHERE t=$t-5
            """;
        query.ExecuteNonQuery();
        try
        {
            bool touched = false;
            try
            {
                await DetailQuery(_ => touched = true, new CancellationToken(canceled: true));
                throw new Exception("Canceled detail read was not skipped");
            }
            catch (OperationCanceledException) { }
            Require(!touched, "queued detail cancellation");
            var points = await DetailQuery(db => HealthPoints(db,t));
            Require(points.Select(i => i.Stamp).SequenceEqual(new long[] { t-5, t-300, t+300 }),"nearest replay and bounds");

            await Press(Local(t).ToString("MM-dd HH:mm:ss"));
            try
            {
                for (int i = 0; i < 40; i++)
                {
                    await Task.Delay(75);
                    if (openDialog?.Content is Grid grid &&
                        Elements<TextBlock>(grid).Any(x => x.Text == "Visual Studio Code")) break;
                }
                if (openDialog?.Content is not Grid layout ||
                    !Elements<TextBlock>(layout).Any(x => x.Text == "Visual Studio Code") ||
                    !Elements<TextBlock>(layout).Any(x => x.Text == evidence) ||
                    Elements<ScrollViewer>(layout).Any(x => x.ScrollableWidth > 1))
                    throw new Exception("Diagnostics event replay or layout failed");
                await Capture("health-detail",layout);
            }
            finally { openDialog?.Hide(); }
            await Task.Delay(320);
            Require(openDialog == null && panel.IsLoaded,"dialog close retained the page");
        }
        finally
        {
            query.CommandText = "DELETE FROM replay WHERE t BETWEEN $t-301 AND $t+301";
            query.ExecuteNonQuery();
        }
    }
}
