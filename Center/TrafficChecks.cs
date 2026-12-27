namespace Xi;

public partial class App
{
    // --test only. Screenshots use sample data, never personal network activity.
    async Task CheckTraffic()
    {
        var log = new List<string>();
        var truncated = RatesFromSample("3000 0\n429496 1500 3000\n429496 123");
        if (truncated.Code != 0 || !truncated.Partial || truncated.Rates.Single().Down != 500 ||
            RatesFromSample("3000 ?").Code == 0)
            throw new Exception("Incomplete live traffic reports");
        log.Add("PASS malformed headers and truncated live traffic records");
        var fixture = await Task.Run(() => TrafficReport.Group((Transfer[])[
            new(@"\Device\HarddiskVolume999\Browser\chrome.exe", "", 1_633_700_200, 364_061_041),
            new("Weixin.exe", null, 622_012_100, 122_046_191),
            new("WeChatAppEx.exe", "", 900_000, 1_600_000),
            new("Xi.exe", "汐", 215_352_000, 143_562_010),
            new("", "", 8_827_000, 78_400_000),
            new(null, "", 21_744_166, 0),
            new("explorer.exe", "", 512, 10_251_201),
            new("unknown", "应用名称过长时可悬停查看完整名称和流量明细", 0, 18_063),
            new("empty", "", 0, 0)
        ], catalog));
        if (fixture.Rows.Count != 7 || fixture.Rows[1].App.Title != "微信" || fixture.Rows[1].Total != 746_558_291
            || fixture.Rows.Any(x => string.IsNullOrWhiteSpace(x.App.Title)) || fixture.Rows[0].App.Title != "Google Chrome"
            || !fixture.Rows.Any(r => r.App.Title == "系统服务") || !fixture.Rows.Any(r => r.App.Title == "未识别应用"))
            throw new Exception("Traffic name resolution, aliases or grouping failed");
        var more = TrafficReport.Group(Enumerable.Range(1, 25).Select(i => new Transfer($"id{i}", "示例应用 " + i, (ulong)i, 0)), catalog);
        if (more.Rows.Count != 25 || more.Total != 325 || more.Rows[0].Down != 25
            || TrafficReport.Group((Transfer[])[new(null, null, ulong.MaxValue, 1)], catalog).Total != (decimal)ulong.MaxValue + 1)
            throw new Exception("Traffic denominator or wide byte totals");
        log.Add("PASS counts, aliases, missing names, no double counting, all rows and 64-bit amounts");
        var ids = TrafficReport.Group((Transfer[])[
            new("opaque\u0002\\svchost", "", 20, 0),
            new("another\\svchost", "", 0, 35),
            new("S-1-5-19", "", 0, 15),
            new("system", null, 0, 10)
        ], catalog);
        if (ids.Rows.Count != 4 || ids.Rows.Any(x => x.App.Title.Any(char.IsControl) || x.App.Title.Contains('\\'))
            || ids.Rows.Count(x => x.App.Title == "服务主机") != 2)
            throw new Exception("Opaque system attribution handling");
        var until = DateTime.Now;
        var since = until.Date;
        if (Environment.GetCommandLineArgs().Contains("--live-traffic"))
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var actual = await Task.Run(() => TrafficReport.Read(since, until, catalog, timeout.Token));
            if (actual.Rows.Any(x => string.IsNullOrWhiteSpace(x.App.Title))) throw new Exception("Empty live app label");
            log.Add($"Live rows={actual.Rows.Count}, icons={actual.Rows.Count(x => x.App.Path != null || x.App.Logo != null)}, " +
                $"unknown={actual.Rows.Count(x => x.App.Key == "unresolved")}, notice={actual.Notice}");
        }
        foreach (int mode in new[] { 1, 2 })
        {
            Save("Theme", mode);
            Go(2);
            await AwaitPage();
            await Task.Delay(250);
            var tiles = (Microsoft.UI.Xaml.Controls.Grid)content.Children[3];
            var panel = (Microsoft.UI.Xaml.Controls.Border)tiles.Children[0];
            var host = (Microsoft.UI.Xaml.Controls.StackPanel)panel.Child;
            var body = (Microsoft.UI.Xaml.Controls.StackPanel)host.Children[0];
            var top = (Microsoft.UI.Xaml.Controls.Grid)body.Children[0];
            var toggle = (Microsoft.UI.Xaml.Controls.ToggleSwitch)top.Children[1];
            toggle.IsOn = mode == 1;
            // The switch refreshes the page asynchronously. Capture the replacement
            // visual only after the query and its layout have both completed.
            await AwaitPage();
            if (Opt("Heat") != (mode == 1 ? 1 : 0)) throw new Exception("Heatmap switch did not persist");
            var heat = content.Children[3];
            if (Elements<Microsoft.UI.Xaml.Controls.ToggleSwitch>(heat).First().IsOn != (mode == 1))
                throw new Exception("Heatmap switch not reflected in the refreshed page");
            await Capture("heat-" + mode, heat);
            Go(5);
            await AwaitPage();
            await ShowTraffic(since, until, fixture, $"traffic-{mode}");
        }
        var empty = TrafficReport.Group((Transfer[])[], catalog);
        if (empty.Notice == null) throw new Exception("Empty report");
        await ShowTraffic(since, until, empty, "traffic-empty");
        async Task ResizeForDialog(int width,int height)
        {
            win.AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(width*Scale),(int)(height*Scale)));
            for(int i=0;i<60;i++)
            {
                await Task.Delay(50);
                if(Math.Abs(root.ActualWidth-width)<32 && Math.Abs(root.ActualHeight-height)<48)
                {
                    await AwaitPage();
                    return;
                }
            }
            throw new Exception($"Traffic resize failed at {width}x{height}, got {root.ActualWidth}x{root.ActualHeight}");
        }
        await ResizeForDialog(490,560);
        await ShowTraffic(since, until, fixture, "traffic-slim");
        await ResizeForDialog(370,510);
        await ShowTraffic(since, until, more, "traffic-tiny");
        log.Add("PASS");
        File.WriteAllLines(System.IO.Path.Combine(dir, "traffic-check.txt"), log);
        win.Close();
    }
}
