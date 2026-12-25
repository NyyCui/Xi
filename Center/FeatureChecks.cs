using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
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
    async Task CheckFeatures()
    {
        var report = new List<string>();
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
        var card = content.Children[1];
        var toggle = Elements<ToggleSwitch>(card).First();
        Check(!toggle.IsOn && Opt("TaskStyle",1) == 1 && Opt("TaskItems",15) == 15,"off by default with B ready");
        toggle.IsOn = true;
        Check(Opt("Taskbar") == 1 && Opt("TaskStyle",1) == 1, "first enable uses B");
        foreach (int i in new[] { 0,2,1 })
        {
            var b = Elements<Button>(card).First(b => b.Content is string s && s.StartsWith((char)('A'+i)));
            await Press(b);
            Check(Opt("TaskStyle",1) == i,"taskbar style " + i);
            await Capture("preview-" + i,card);
        }
        var backdrop=Elements<ComboBox>(card).First();
        foreach(int mode in new[]{1,2,0})
        {
            backdrop.SelectedIndex=mode;
            await Task.Delay(100);
            Check(Opt("TaskBackground")==mode,"taskbar background "+mode);
        }
        var fold = Elements<Expander>(card).First();
        fold.IsExpanded = true;
        await Task.Delay(350);
        Check(Elements<CheckBox>(fold).Count() == 6,"six configurable metrics");
        toggle.IsOn = false;
        var search = Elements<TextBox>(content.Children[0]).First();
        search.Text = "导出";
        await Task.Delay(100);
        Check(content.Children.Count(c => c.Visibility == Visibility.Visible) == 2,"settings search");
        search.Text = "";
        var dataTab=Elements<Button>(content.Children[0]).First(b=>b.Content as string=="数据");
        await Press(dataTab);
        var database=content.Children.First(c=>c.Visibility==Visibility.Visible &&
            Elements<Button>(c).Any(b=>b.Content as string=="查看用量"));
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
        await Press(Elements<Button>(content.Children[0]).First(b=>b.Content as string=="全部"));
        Save("Density",1);
        Go(1); await AwaitPage();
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
        await Capture("battery-trend",content.Children[^1]);
        perf=real;
        Go(7); await AwaitPage();
        await Task.Delay(280);
        await Capture("power");
        Go(5); await AwaitPage();
        await Task.Delay(260);
        await Capture("network");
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
        File.WriteAllLines(System.IO.Path.Combine(dir,"features.txt"),report.Append("PASS"));
        win.Close();
    }
}
