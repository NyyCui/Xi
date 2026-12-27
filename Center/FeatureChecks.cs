using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace Xi;
public partial class App
{
    // Explicit --test --feature-test only. This process runs from an isolated
    // fixture copy, uses the same off-screen WinUI window as Smoke, and never
    // invokes a picker, UAC, a live trace or a startup registry write.
    static IEnumerable<T> Elements<T>(DependencyObject node) where T: DependencyObject
    {
        if (node is T item) yield return item;
        for (int i=0; i<VisualTreeHelper.GetChildrenCount(node); i++)
            foreach (var child in Elements<T>(VisualTreeHelper.GetChild(node,i))) yield return child;
    }
    async Task CheckReplayUi()
    {
        await Task.Run(ReplayStore.Check);
        if (!test || core != 0 || System.IO.Path.GetFileName(dir) != "testdata")
            throw new InvalidOperationException("Replay test needs an isolated database");
        using var writer = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder {
            DataSource = System.IO.Path.Combine(dir, "activity.db"), Pooling = false,
            Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadWrite }.ToString());
        writer.Open();
        using var q = writer.CreateCommand();
        long t = From + 15*3600 + 51*60;
        q.CommandText = "SELECT count(*) FROM replay WHERE t >= $t AND t < $t + 60";
        q.Parameters.AddWithValue("$t", t);
        if (Convert.ToInt64(q.ExecuteScalar()) != 0) throw new Exception("Replay fixture occupied");
        q.CommandText = """
            INSERT INTO replay(t,span_ms,app,pid,cpu,ram,fg,path,reason) VALUES
            ($t+21,4000,'Weixin.exe',401,2712,536870912,1,NULL,1),
            ($t+21,4000,'WeChatAppEx.exe',402,1133,134217728,0,NULL,1),
            ($t+21,4000,'chrome.exe',410,2300,2684354560,0,NULL,1),
            ($t+21,4000,'Code.exe',411,1480,805306368,0,NULL,1),
            ($t+21,4000,'explorer.exe',412,740,201326592,0,NULL,1),
            ($t+21,4000,'Xi.exe',413,12,22124544,0,NULL,1),
            ($t+43,6000,'chrome.exe',410,5733,2147483648,1,NULL,2),
            ($t+43,6000,'Weixin.exe',401,202,636870912,0,NULL,2),
            ($t+43,6000,'explorer.exe',412,125,225326592,0,NULL,2),
            ($t+43,6000,'Code.exe',411,615,811306368,0,NULL,2),
            ($t+43,6000,'Xi.exe',413,5,22124544,0,NULL,2);
            UPDATE replay SET cpu_ms=10200,rd=120000000,wr=40000000,
                rd_delta=CASE WHEN pid=411 THEN 52320000 ELSE pid*200 END,
                wr_delta=CASE WHEN pid=412 THEN 10400000 ELSE pid*80 END
                WHERE t >= $t AND t < $t+60;
            """;
        q.ExecuteNonQuery();
        try
        {
            var points = ReplayStore.Points(db,t,t+60);
            var body = ReplayMinutesBody("CPU 占用","均值 79.7%  ·  峰值 100%",false,
                [[t+61,96,2,22,75*HistoryIndex.Unit-t-67],
                 [t+21,298,3,98,101*HistoryIndex.Unit-t-21],
                 [t-59,84,1,84,85*HistoryIndex.Unit-t+59]],points);
            var operation = ShowInfo("15:00 – 16:00",body,icons[1]);
            try
            {
                await Task.Delay(400);
                if (openDialog?.Content is not Grid layout) throw new Exception("Replay dialog missing");
                var filter = Elements<ComboBox>(body).First();
                filter.SelectedIndex = 1;
                await Task.Delay(125);
                var toggle = Elements<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>(body)
                    .First(b => Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b).Contains("应用排行"));
                toggle.IsChecked = true;
                async Task WaitText(string value)
                {
                    for (int i=0;i<35;i++)
                    {
                        await Task.Delay(75);
                        if (Elements<TextBlock>(body).Any(x => x.Text.Contains(value))) return;
                    }
                    throw new Exception("Replay view missing " + value);
                }
                await WaitText("微信");
                await Task.Delay(300);
                if (Elements<ScrollViewer>(layout).Any(s => s.ScrollableWidth > 1))
                    throw new Exception("Replay horizontal overflow");
                await Capture("replay",layout);
                var app = Elements<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>(body)
                    .First(b => Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b).StartsWith("微信"));
                app.IsChecked = true;
                await WaitText("PID 402");
                app.IsChecked = false;
                var ram = Elements<Button>(body).First(b => b.Content as string == "内存");
                ((IInvokeProvider)new ButtonAutomationPeer(ram).GetPattern(PatternInterface.Invoke)).Invoke();
                await Task.Delay(180);
                var firstApp = Elements<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>(body)
                    .Select(b => Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b))
                    .First(n => n.Contains("GB") || n.Contains("MB"));
                if (!firstApp.StartsWith("Google Chrome")) throw new Exception("Memory sort");
                foreach (var (button, expected) in new[] { ("读取","49.9 MB"), ("写入","9.9 MB"), ("内存","2.50 GB") })
                {
                    var choice = Elements<Button>(body).First(b => b.Content as string == button);
                    ((IInvokeProvider)new ButtonAutomationPeer(choice).GetPattern(PatternInterface.Invoke)).Invoke(); await Task.Delay(160);
                    await WaitText(expected);
                    var first = Elements<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>(body)
                        .Select(b=>Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b))
                        .First(n => n.Contains("GB") || n.Contains("MB") || n.Contains("KB"));
                    if (!first.Contains(expected)) throw new Exception("Replay order "+button+" "+first);
                    if(button=="读取") await Capture("replay-io",layout);
                }
                var stamps = Elements<ComboBox>(body).First(b => b != filter);
                stamps.SelectedIndex = 1;
                await WaitText("57.3%");
                toggle.IsChecked = false;
                filter.SelectedIndex = 2;
                await Task.Delay(150);
                if (Elements<TextBlock>(body).Any(x => x.Text=="15:52")) throw new Exception("Replay filter");
            }
            finally { openDialog?.Hide(); await operation; }
            int theme = Opt("Theme");
            Save("Theme",2);
            try
            {
                await Task.Delay(180);
                await ShowInfo("性能回溯",ReplayView(points,true,true),icons[1],"replay-dark");
            }
            finally { Save("Theme",theme); }
        }
        finally
        {
            q.CommandText = "DELETE FROM replay WHERE t >= $t AND t < $t + 60";
            q.ExecuteNonQuery();
        }
    }

    static void CheckFolderSnapshots()
    {
        using var stop = new CancellationTokenSource();
        string parent = Directory.CreateTempSubdirectory("XiScan-").FullName;
        try
        {
            string root = Directory.CreateDirectory(System.IO.Path.Combine(parent, "scan")).FullName;
            FolderResult Read() => ScanFolder(root, parent, stop.Token);
            if (Read().Compared || !Read().Compared) throw new Exception("Missing empty scan");
            File.WriteAllBytes(System.IO.Path.Combine(root, "a"), new byte[100]);
            foreach (var folder in new[] { "根目录文件", "Root files" })
            {
                var path = Directory.CreateDirectory(System.IO.Path.Combine(root, folder));
                File.WriteAllBytes(System.IO.Path.Combine(path.FullName,"test"), new byte[27]);
            }
            var sample = Read();
            if (sample.Rows.Length != 3 || sample.Rows[0] != new FolderRow("", 100, 100))
                throw new Exception("Localized names merged");
            File.Delete(System.IO.Path.Combine(root,"a"));
            if (Read().Rows[0] != new FolderRow("", 0, -100)) throw new Exception("Deleted files missing");
            Directory.Delete(System.IO.Path.Combine(root, "Root files"), true);
            File.WriteAllBytes(System.IO.Path.Combine(root,"second"), new byte[27]);
            var renamed = Read();
            if (!renamed.Rows.Contains(new FolderRow("Root files",0,-27)) ||
                !renamed.Rows.Contains(new FolderRow("",27,27))) throw new Exception("Root label collision");
            stop.Cancel();
            try { Read(); throw new Exception("Uncancelled folder scan"); }
            catch (OperationCanceledException) { }
            if (Directory.GetFiles(parent).Length != 1 ||
                ScanFolder(root,parent,default).Rows.Any(x => x.Delta != 0)) throw new Exception("Changed snapshot");
        }
        finally { Directory.Delete(parent, true); }
    }

    async Task CheckFeatures()
    {
        var report = new List<string>();
        await Task.Run(CheckFolderSnapshots);
        report.Add("PASS folder scans, localization, large deltas, cancellation and empty folders");
        void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException(label);
            report.Add("PASS " + label);
        }
        static async Task Press(Button button)
        {
            var peer = new ButtonAutomationPeer(button);
            var action = (IInvokeProvider)peer.GetPattern(PatternInterface.Invoke);
            action.Invoke();
            await Task.Delay(185);
        }
        Check(test && core == 0 && System.IO.Path.GetFileName(dir) == "testdata","test isolation");
        Check(TaskSequence(543216) == "543216" && TaskSequence(112345) == "123456","taskbar order validation");
        Check(RemainingHours(24000,-12000,Windows.System.Power.BatteryStatus.Discharging) == "2时0分" &&
            RemainingHours(24000,12000,Windows.System.Power.BatteryStatus.Charging) == "—","battery estimate and missing data");
        Check(RatesFromSample("3000 0\n429496 3000 6000\n429496 3000 0\n").Rates.Single().Down == 2000 &&
            RatesFromSample("0 0").Code != 0 && RatesFromSample("3000 1\n").Partial, "traffic units and partial samples");
        string? file = WriteSummary(dir,dir,0,new DateTimeOffset(DateTime.Today.AddDays(1)).ToUnixTimeSeconds());
        var csv = file==null ? [] : File.ReadAllLines(file).Skip(1).Select(x=>x.Split(',')).ToArray();
        Check(csv.Length>0 && csv.All(r=>r.Length==9),"CSV columns");
        var totals = Query("SELECT sum(ms),sum(k),sum(l+r+mid),sum(entries) FROM usage")[0]
            .Concat(Query("SELECT sum(rx),sum(tx),sum(rd),sum(wr) FROM metrics")[0]).ToArray();
        for(int i=0;i<totals.Length;i++)
        {
            var values=csv.Select(row=>row[i+1]).Where(v=>v.Length>0).ToArray();
            Check(totals[i] is DBNull ? values.Length==0 : values.Length>0 && values.Sum(v=>long.Parse(v))==L(totals[i]),
                $"CSV field {i+1} matches SQLite, including missing samples");
        }
        if (file != null) File.Delete(file);
        await AwaitPage();
        await Welcome(true);
        Go(11);
        await Task.Delay(350);
        async Task Section(string section)
        {
            await Press(Elements<Button>(content.Children[0]).Single(b => b.Content as string == section));
            scroll.UpdateLayout();
        }
        Check(settingsSection == 0 && !Elements<Button>(content.Children[0]).Any(b => b.Content as string == "全部"),"general first");
        Check(!Elements<ToggleSwitch>(content).Any(s => Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(s) == "显示任务栏监控"),"lazy settings");
        await Capture("general");
        var reminders = content.Children.OfType<Expander>().Single();
        reminders.IsExpanded = true;
        await Task.Delay(320);
        var rest = Elements<ToggleSwitch>(reminders).Single(s =>
            Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(s) == "连续使用提醒");
        bool originalRest = rest.IsOn;
        rest.IsOn = true;
        await Task.Delay(80);
        var interval = Elements<ComboBox>(reminders).Single(c =>
            Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(c) == "休息间隔");
        Check(interval.ActualWidth > 0,"dependent option opens with reminder");
        rest.IsOn = false;
        Check(((FrameworkElement)((FrameworkElement)interval.Parent).Parent).Visibility == Visibility.Collapsed,"dependent option hidden");
        rest.IsOn = originalRest;
        reminders.IsExpanded = false;
        await Section("显示");
        var card = content.Children.First(c=> c.Visibility == Visibility.Visible && Elements<ToggleSwitch>(c).Any(b =>
            Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b) == "显示任务栏监控"));
        var toggle = Elements<ToggleSwitch>(card).First();
        Check(!toggle.IsOn && Opt("TaskStyle",1) == 1 && Opt("TaskItems",15) == 15,"off by default with B ready");
        Check(!Elements<Expander>(card).Any(),"no taskbar details when disabled");
        await Capture("display-off");
        toggle.IsOn = true;
        await Task.Delay(200);
        Check(Opt("Taskbar") == 1 && Opt("TaskStyle",1) == 1, "first enable uses B");
        var temperaturePicker = Elements<ComboBox>(card).Single(c => AutomationProperties.GetName(c) == "任务栏温度显示");
        foreach (int i in new[] { 0,2,1 })
        {
            var b = Elements<Button>(card).First(b => b.Content is string s && s.StartsWith((char)('A'+i)));
            await Press(b);
            Check(Opt("TaskStyle",1) == i,"taskbar style " + i);
            foreach (int selection in new[] { 1, 2, 0 })
            {
                temperaturePicker.SelectedIndex = selection;
                await Task.Delay(80);
                root.UpdateLayout();
                var preview = Elements<Viewbox>(card).Single(v =>
                    Elements<FontIcon>(v).Any(icon => AutomationProperties.GetName(icon) == "温度"));
                var readings = Elements<TextBlock>(preview).Where(t => t.ActualWidth>0 && !t.IsTextTrimmed)
                    .Select(t => t.Text).ToArray();
                Check(readings.Contains("23%") && readings.Contains("16%") &&
                    readings.Contains("52°C") == (selection != 2) &&
                    readings.Contains("45°C") == (selection != 1),
                    $"taskbar load and temperature preview {i}/{selection}");
            }
            await Capture("preview-" + i,card);
        }
        var fold = Elements<Expander>(card).Single();
        Check(!fold.IsExpanded && Elements<CheckBox>(card).Count(c=>c.Content as string!="显示分隔线")==6,"six configurable metrics");
        fold.IsExpanded = true;
        await Task.Delay(350);
        var backdrop=Elements<ComboBox>(fold).First();
        foreach(int mode in new[]{1,2,0})
        {
            backdrop.SelectedIndex=mode;
            await Task.Delay(100);
            Check(Opt("TaskBackground")==mode,"taskbar background "+mode);
        }
        var opacity = Elements<Slider>(fold).Single();
        int savedOpacity = Opt("TaskOpacity",92);
        opacity.Value = 63;
        opacity.Value = 79;
        toggle.IsOn = false;
        Check(Opt("TaskOpacity") == 79, "last opacity saved before hidden");
        Save("TaskOpacity", savedOpacity);
        await Task.Delay(200);
        Check(Opt("TaskOpacity") == savedOpacity, "old opacity timer stopped");
        Check(!Elements<Expander>(card).Any(),"taskbar details released");
        var search = Elements<TextBox>(content.Children[0]).First();
        search.Text = "导出";
        await Task.Delay(100);
        Check(content.Children.Count(c => c.Visibility == Visibility.Visible) == 2,"settings search");
        search.Text = "温度来源";
        await Task.Delay(350);
        Check(Elements<ComboBox>(content).Any(x=> Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(x) == "CPU 温度来源" &&
            x.ActualWidth > 0),"search opens temperature source");
        search.Text = "刷新间隔";
        await Task.Delay(330);
        Check(content.Children.OfType<Expander>().Any(x=>x.IsExpanded && x.Header as string=="高级监控"),"search opens advanced");
        search.Text = "";
        await Section("监控与数据");
        await Capture("collect");
        if (Environment.GetCommandLineArgs().Contains("--amd-test"))
        {
            var checkTemp = Elements<Button>(content).Single(b => b.Content as string == "检测温度");
            var saved = (Opt("CpuTempSource",-1), Opt("TempSource",-1), Opt("EnhancedTemp",-1));
            await Press(checkTemp);
            for(int n=0;n<190 && !checkTemp.IsEnabled;n++) await Task.Delay(100);
            var reading = Elements<TextBlock>(content).FirstOrDefault(t=>AutomationProperties.GetAutomationId(t) == "CpuTemperature" && t.Text.EndsWith("°C") &&
                int.TryParse(t.Text[..^2],out int degrees) && degrees > 0);
            Check(checkTemp.IsEnabled && saved == (Opt("CpuTempSource",-1), Opt("TempSource",-1), Opt("EnhancedTemp",-1)) &&
                CpuProbeMode == 1 && reading!=null, "automatic CPU reading via settings");
            report.Add("PASS automatic temperature reading " + reading!.Text);
            await Capture("temperatures-real",content.Children.First(c => Elements<Button>(c).Contains(checkTemp)));
        }
        var databaseFold=content.Children.OfType<Expander>().Single(x=>x.Header as string=="数据库管理");
        Check(!databaseFold.IsExpanded, "database closed by default");
        databaseFold.IsExpanded = true;
        await Task.Delay(350);
        var database = (Border)databaseFold.Content;
        scroll.UpdateLayout();
        await Press(Elements<Button>(database).First(b=>b.Content as string=="查看用量"));
        if(databaseTask!=null)await databaseTask;
        await Task.Delay(250);
        var list=Elements<Expander>(database).Single();
        Check(!list.IsExpanded,"database summary first");
        await Capture("database",database);
        list.IsExpanded=true;
        await Task.Delay(400);
        Check(Elements<TextBlock>(database).Any(t=>t.Text=="前台与键鼠"),"database detail");
        await Capture("database-list",database);
        await Section("关于");
        await CheckAbout();
        report.Add("PASS about, version order, release source and retry");
        Save("Density",1);
        Go(1); await AwaitPage();
        var replaySwitch = Elements<ToggleSwitch>(content).First(b =>
            Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b) == "记录性能回溯");
        Check(!replaySwitch.IsOn,"replay off by default");
        replaySwitch.IsOn = true;
        Check(Opt("Replay") == 1,"unified replay setting");
        replaySwitch.IsOn = false;
        var real=perf;
        perf=new MetricSummary();
        int[] averages=[24,31,14,2,29,53,37];
        for(int i=0;i<averages.Length;i++)
        {
            int hour=10+i;
            int peak=i==5?100:averages[i]+16;
            int memory=i==5?98:65+i;
            long stamp=From+hour*3600+128;
            perf.Record(0,hour,new Level(averages[i]*10+(i==5?4:0),10,1,(peak+1)*HistoryIndex.Unit-stamp));
            perf.Record(1,hour,new Level(540+i*22,10,48,(memory+1)*HistoryIndex.Unit-stamp));
        }
        perf.Record(0,19,new Level(0,1,0,HistoryIndex.Unit-From-19*3600));
        perf.Record(2,10,new Level(80,1,80,81*HistoryIndex.Unit-From-10*3600));
        perf.Record(2,11,new Level(140,2,60,81*HistoryIndex.Unit-From-11*3600));
        version++;
        NewPanel();
        Dates();
        Add(Columns([LevelTile(0,false),LevelTile(0,true),LevelTile(1,false),LevelTile(1,true)],4),
            LevelChart(0),LevelChart(1),LevelChart(2));
        scroll.ChangeView(null,0,null,true);
        await Task.Delay(500);
        await Capture("resource-trends");
        var cpu=content.Children[^3];
        Check(Elements<TextBlock>(cpu).Any(e=>e.Text=="峰值 100.0%") &&
            Elements<TextBlock>(content.Children[^2]).Any(e=>e.Text=="峰值 98.0%"),"plot and tile maxima");
        foreach(int index in new[]{1,2,0})
        {
            var button=Elements<Button>(cpu).ElementAt(index);
            await Press(button);
            Check(levelModes[0]==index,"chart mode "+index);
            if(index==1)Check(Elements<TextBlock>(cpu).Any(e=>e.Text=="53.4%"),"highest average 53.4 percent");
        }
        // A chart tap can leave focus on a control above the viewport. Exercise
        // native focus restoration while the resource page is scrolled.
        var currentPage = content;
        int revision = version;
        scroll.ChangeView(null, scroll.ScrollableHeight, null, true);
        await Task.Delay(125);
        double offset = scroll.VerticalOffset;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var operation = ShowInfo("15:00 – 16:00", Kv("CPU 占用", "100%"), icons[1]);
            await Task.Delay(350);
            if (openDialog?.Content is not Grid modal) throw new Exception("Missing chart dialog");
            var close = Elements<Button>(modal).First(b =>
                Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b) == "关闭");
            openDialog.Closing += (_, _) => ((FrameworkElement)currentPage.Children[0]).StartBringIntoView();
            await Press(close);
            await operation.WaitAsync(TimeSpan.FromSeconds(3));
            await Task.Delay(100);
            Check(openDialog == null && rail.IsHitTestVisible && version == revision &&
                ReferenceEquals(currentPage, scroll.Content) && ReferenceEquals(cpu, content.Children[^3]) &&
                Math.Abs(scroll.VerticalOffset - offset) < 1, "closing details preserves chart and scroll " + attempt);
        }
        scroll.ChangeView(null, 0, null, true);
        await Task.Delay(100);
        await Capture("battery-trend",content.Children[^1]);
        await CheckInputDialog();
        report.Add("PASS input hour dialog");
        await CheckReplayUi();
        report.Add("PASS replay timeline, sorting, process breakdown, CPU, memory, reads, writes, filter");
        perf=real;
        Go(7); await AwaitPage();
        await Task.Delay(280);
        await Capture("power");
        Go(5); await AwaitPage();
        await Task.Delay(260);
        await Capture("network");
        await CheckNetworkPlan();
        report.Add("PASS network dashboard");
        await CheckTimePlan();
        report.Add("PASS application dashboard");
        report.Add("PASS focus and activity timeline");
        Go(3);
        await AwaitPage();
        var firstContent=content;
        var dateRow=content.Children[0];
        Refresh();
        Check(ReferenceEquals(firstContent,content) && content.Children.Count>=3,"refresh does not blank the page");
        await AwaitPage();
        Check(ReferenceEquals(dateRow,content.Children[0]),"preserved date controls");
        Check(PointerSurface.Resolve(new Button())==1 && PointerSurface.Resolve(new Button{ IsEnabled=false })==-1 &&
            PointerSurface.Resolve(new TextBox())==0, "cursor behavior");
        var app = apps.FirstOrDefault(x => x.Product != SoftwareCatalog.Unknown);
        if (app != null)
        {
            var button = UsageLimitButton(app);
            content.Children.Insert(0,button);
            await Task.Delay(160);
            var fly = (Flyout)button.Flyout;
            fly.ShowAt(button);
            await Task.Delay(320);
            var body = (StackPanel)fly.Content;
            var field = Elements<NumberBox>(body).First();
            field.Value = 30;
            await Press(Elements<Button>(body).First(x => x.Content as string == "保存"));
            Check(button.Content.ToString() == "每日 30 分钟","daily limit save");
        }
        await CheckAppKeys();
        report.Add("PASS per-app heatmap, day bounds, duplicate PIDs, alias grouping and switches");
        if (Environment.GetCommandLineArgs().Contains("--amd-test"))
        {
            int mode = CpuProbeMode;
            Check(mode == 1, "Automatic by default");
            var trial = await Task.Run(() => ReadOnce(false, mode, temperaturesOnly: true));
            Check(trial.CpuSource == 2 && trial.SensorStatus == 1 && trial.CpuTemp is > 0 and <= 135,
                "AMD ADL CPU temperature");
            Check(mode == CpuProbeMode, "AMD probe preserves preferences");
            using var stream = new SensorSession();
            var live = await stream.Read(false, mode);
            var next = await stream.Read(false, mode);
            Check(live.CpuSource == 2 && next.CpuSource == 2 && next.Time > live.Time, "reusable AMD worker");
            report.Add($"PASS automatic AMD ADL CPU {trial.CpuTemp}, {live.CpuTemp}, {next.CpuTemp} C, GPU {next.GpuTemp} C");
        }
        int[] reply = [20,4100,60,-1,17,59,-1,-1,35,4000,29,-1,-1,0,3,1,1,0x10DE];
        for (int sourceId=1; sourceId<=6; sourceId++)
        {
            reply[14] = sourceId;
            Check(ValidSensors(reply,1) && ValidSensors(reply,ProbeMode(sourceId,true)) &&
                ValidSensors(reply,7)==(sourceId!=2), "Sensor protocol and routing " + sourceId);
        }
        foreach (int sourceId in new[] { 7, 8 })
        {
            reply[14]=sourceId;
            Check(ValidSensors(reply,1) && !ValidSensors(reply,7) && !ValidSensors(reply,2) &&
                CpuOrigin(sourceId) != CpuOrigin(0), "Automatic-only OEM reading " + sourceId);
        }
        reply[14]=9;
        Check(!ValidSensors(reply,1) && ProbeMode(2,false)==1 && ProbeMode(0,false)==1 &&
            ProbeMode(7,true)==7, "Unknown ID rejected, Intel automatic and shared-only modes");
        reply[14]=4;
        Check(!ValidSensors(reply,3) && GpuOrigin(1,0x10DE).Contains("NVIDIA") &&
            GpuOrigin(1,0x1002).Contains("AMD") && GpuOrigin(1,0x8086).Contains("Intel"), "Source pinning and GPU vendors");
        reply[5]=360;
        Check(!ValidSensors(reply,1),"Corrupt GPU temperature rejected");
        await CheckTemperatureUi();
        report.Add("PASS automatic temperature, manual sources and diagnostics");
        await CheckLiveUi();
        report.Add("PASS live resources and sampling lifecycle");
        await CheckHealthUi();
        report.Add("PASS system diagnostics and replay");
        File.WriteAllLines(System.IO.Path.Combine(dir,"features.txt"),report.Append("PASS"));
        win.Close();
    }
}
