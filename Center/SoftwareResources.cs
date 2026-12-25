using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Path = System.IO.Path;

namespace Xi;

public partial class App
{
    sealed record ResourceItem(ProcessImage Image, long Ram, long Cpu, long Read, long Written);
    sealed record ResourceGroup(Software Product, ResourceItem[] Members, long Ram, long Cpu, long Read, long Written);
    sealed record MachineSample(List<ResourceGroup> Groups, int Count, long Threads, long Handles);
    Task<MachineSample>? liveSample;
    static List<ResourceGroup> ResourceGroups(IEnumerable<ResourceItem> source)
    {
        return source.GroupBy(x => x.Image.Software.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ResourceGroup(g.MaxBy(x => x.Image.Software.Priority)!.Image.Software,
                g.OrderByDescending(x => x.Ram).ToArray(), g.Sum(x => x.Ram), g.Sum(x => x.Cpu),
                g.Sum(x => x.Read), g.Sum(x => x.Written)))
            .OrderByDescending(g => g.Ram).ToList();
    }
    MachineSample CollectMachine()
    {
        var rows = new List<ResourceItem>();
        long threads = 0, handles = 0;
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                if (closed) continue;
                try
                {
                    int pid = p.Id;
                    if (pid == 0) continue; // Windows idle placeholder, not an executable.
                    long ram = p.WorkingSet64;
                    var path = SoftwareCatalog.ImagePath(pid);
                    var exe = path == null ? p.ProcessName : Path.GetFileName(path);
                    if (path == null && pid > 4 && !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe += ".exe";
                    var product = catalog.Identify(exe, path);
                    long born = 0, read = 0, written = 0, cpu = 0;
                    try
                    {
                        threads += p.Threads.Count;
                        handles += p.HandleCount;
                        born = p.StartTime.ToFileTimeUtc();
                        cpu = (long)p.TotalProcessorTime.TotalMilliseconds;
                        if (GetProcessIoCounters(p.Handle, out var io)) { read = (long)io.read; written = (long)io.write; }
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or ArgumentException) { }
                    rows.Add(new(new(exe, pid, born, product), ram, cpu, read, written));
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or ArgumentException) { }
            }
        }
        return new(ResourceGroups(rows), rows.Count, threads, handles);
    }
    // Only sample when opening the resource page or explicitly inspecting a
    // software item. Concurrent requests share the same in-flight enumeration.
    Task<MachineSample> CurrentMachine()
    {
        if (liveSample is not { IsCompleted: false }) liveSample = Task.Run(CollectMachine);
        return liveSample;
    }
    async void ShowMachine(StackPanel target, int revision)
    {
        try
        {
            var sample = await CurrentMachine();
            if (closed || moving || revision != version) return;
            var mem = Windows.System.MemoryManager.GetAppMemoryReport();
            target.Children.Clear();
            target.Children.Add(Panel("当前系统", Kv("逻辑处理器", Environment.ProcessorCount.ToString()),
                Kv("进程 / 线程 / 句柄", $"{sample.Count} / {sample.Threads} / {sample.Handles}"),
                Kv("统计中心私有提交", Size((long)mem.PrivateCommitUsage))));
            target.Children.Add(Panel("当前工作集排行", ResourceRanking(sample.Groups)));
        }
        catch (Exception)
        {
            if (closed || revision != version) return;
            target.Children.Clear();
            target.Children.Add(Empty("无法获取当前进程，请刷新重试。"));
        }
    }

    UIElement ResourceRanking(List<ResourceGroup> groups)
    {
        if (groups.Count == 0) return Empty();
        return Batch(groups, 8, (group, index) =>
        {
            var busy = group.Members[0].Image;
            int count = group.Members.Length;
            string suffix = group.Members.All(x => x.Image.Pid > 0) ? " 个进程" : " 项记录";
            string subtitle = count == 1 ? busy.Label : $"{busy.Exe}  ·  {count}{suffix}";
            var header = SoftwareLine(group.Product, subtitle, Size(group.Ram));
            return Disclosure(header, group.Product.Title + " · " + Size(group.Ram), () => ResourceMembers(group));
        });
    }
    UIElement ResourceMembers(ResourceGroup group)
    {
        var body = Col(8);
        body.Children.Add(Kv("累计 CPU 时间", Time(group.Cpu)));
        body.Children.Add(Kv("累计读取 / 写入", Size(group.Read) + " / " + Size(group.Written)));
        body.Children.Add(Batch(group.Members, 10, (r, _) =>
        {
            var item = Col(3);
            var name = Text(r.Image.Label, 13, true);
            name.TextWrapping = TextWrapping.Wrap;
            if (r.Image.Software.Path is { } path) ToolTipService.SetToolTip(name, path);
            item.Children.Add(Pair(name, Text(Size(r.Ram), 13, true)));
            var io = Text($"CPU {Time(r.Cpu)}  ·  读 {Size(r.Read)}  ·  写 {Size(r.Written)}", 12, false, Sub);
            io.TextWrapping = TextWrapping.Wrap;
            item.Children.Add(io);
            return item;
        }));
        return body;
    }
    async void OpenSnapshot(object stamp, object alert)
    {
        int revision = version;
        try
        {
            bool modern = SoftwareLedger.HasImages(db, "snapshot");
            string fields = modern ? "p.path,p.pid,p.born" : "NULL,NULL,NULL";
            string join = modern ? "LEFT JOIN process_image p ON p.id=s.image_id" : "";
            var rows = Query($"SELECT s.app,s.ram,s.cpu,s.rd,s.wr,{fields} FROM snapshot s {join} WHERE s.t=$p0 AND s.alert=$p1", stamp, alert);
            var groups = await Task.Run(() => ResourceGroups(rows.Select(x =>
            {
                string exe = x[0].ToString() ?? "";
                var identity = catalog.Identify(exe, x[5] as string, historical: x[5] is DBNull);
                return new ResourceItem(new(exe, (int)L(x[6]), L(x[7]), identity), L(x[1]), L(x[2]), L(x[3]), L(x[4]));
            })));
            if (closed || revision != version) return;
            var panel = Col(10);
            var note = Text("仅汇总本次快照已采集的进程，CPU 与读写为进程累计值。", 12, false, Sub);
            note.TextWrapping = TextWrapping.Wrap;
            panel.Children.Add(note);
            panel.Children.Add(ResourceRanking(groups));
            Info("工作集快照", panel);
        }
        catch (Exception) { if (!closed && revision == version) Info("快照", Empty("无法读取快照。")); }
    }
}
