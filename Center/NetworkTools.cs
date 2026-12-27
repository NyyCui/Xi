using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Diagnostics;
using System.IO.Pipes;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Xi;
public partial class App
{
    bool networkBusy;
    UIElement NetworkTools(long interruptions)
    {
        var group = Col(10);
        var status = Text("", 12, false, Sub);
        status.Visibility = Visibility.Collapsed;
        status.TextWrapping = TextWrapping.Wrap;
        var result = Col(10);
        var progress = new ProgressBar { Visibility = Visibility.Collapsed };
        var live = new Button { Content = "应用网速" };
        var delay = new Button { Content = "网关延迟" };
        ToolTipService.SetToolTip(live,"采样 3 秒，按应用汇总网速");
        ToolTipService.SetToolTip(delay,"测试到本地网关的延迟");
        var allow = new Button { Content = Row(Icon("\uEA18", 14), Text("授权本次测速")) };
        allow.Visibility = Visibility.Collapsed;
        ToolTipService.SetToolTip(allow, "仅为 3 秒采样单独启动一个管理员进程，结束后自动退出。");
        int token = version;
        async Task Measure(bool ping, bool elevated)
        {
            if (token != version || closed) return;
            status.Visibility = Visibility.Visible;
            if (networkBusy) { status.Text = "上一次采样尚未结束，请稍后重试。"; return; }
            networkBusy = true;
            live.IsEnabled = delay.IsEnabled = false;
            allow.Visibility = Visibility.Collapsed;
            progress.Visibility = Visibility.Visible;
            progress.IsIndeterminate = true;
            result.Children.Clear();
            status.Text = ping ? "正在测试到默认网关的延迟…" : "正在汇总 TCP 和 UDP 流量…";
            try
            {
                if (ping)
                {
                    var outcome = await Task.Run(PingGateway);
                    if (!closed && token == version) status.Text = outcome;
                    return;
                }
                var report = await Task.Run(() => SampleRates(elevated));
                if (closed || token != version) return;
                if (report.Code != 0)
                {
                    status.Text = report.Code switch
                    {
                        5 or 1314 => "本次测速需要管理员授权。",
                        1223 => "已取消授权，没有采集实时流量。",
                        _ => $"无法完成系统网络采样（{report.Code}）。请稍后重试。"
                    };
                    if (!elevated && report.Code is 5 or 1314) allow.Visibility = Visibility.Visible;
                    return;
                }
                status.Text = report.Rates.Count == 0 ? "本次采样未收到可归属应用的流量事件。" :
                    $"{DateTime.Now:HH:mm:ss}  ·  最近 3 秒均速，按应用合并，最多显示前 10 项" + (report.Partial ? "  ·  部分事件丢失" : "");
                if (report.Rates.Count > 0)
                {
                    result.Children.Add(Pair(Text("应用", 12, true, Sub), Text("下载   /   上传", 12, true, Sub)));
                    foreach (var entry in report.Rates)
                        result.Children.Add(Kv(entry.Name, $"↓ {Size(entry.Down)}/s     ↑ {Size(entry.Up)}/s"));
                    Reveal(result);
                }
            }
            catch (Exception)
            {
                if (!closed && token == version) status.Text = ping ? "无法访问网关。请确认网络已连接。" : "实时采样不可用，历史查询仍可使用。";
            }
            finally
            {
                networkBusy = false;
                if (!closed && token == version)
                {
                    progress.IsIndeterminate = false;
                    progress.Visibility = Visibility.Collapsed;
                    live.IsEnabled = delay.IsEnabled = true;
                }
            }
        }
        live.Click += async (_, _) => await Measure(false, false);
        allow.Click += async (_, _) => await Measure(false, true);
        delay.Click += async (_, _) => await Measure(true, false);
        var disconnect = Btn($"断开记录 · {interruptions}", () =>
        {
            var rows = Query($"SELECT t FROM events WHERE {filter} AND rowid<={perf.LastEvent} AND kind='网卡断开' ORDER BY t DESC LIMIT 100");
            var stack = Col();
            stack.Tag = "Xi.Distribution";
            stack.Children.Add(DialogSummary("全部物理网卡断开", $"{interruptions:N0} 次", $"最近 {rows.Count} 条记录"));
            stack.Children.Add(Batch(rows,12,(row,index) =>
            {
                var when = Local(row[0]);
                return DialogListRow(Kv(when.ToString("yyyy-MM-dd  ddd"),when.ToString("HH:mm:ss")),index);
            }));
            Info("连接中断", stack, icons[5]);
        });
        disconnect.IsEnabled = interruptions > 0;
        group.Children.Add(tiny ? Columns([live,delay,disconnect], 2, true) : Row(live, delay, disconnect));
        group.Children.Add(status);
        group.Children.Add(progress);
        group.Children.Add(allow);
        group.Children.Add(result);
        return group;
    }

    static async Task<string> PingGateway()
    {
        var gateway = NetworkInterface.GetAllNetworkInterfaces()
            .Where(i => i.OperationalStatus == OperationalStatus.Up &&
                i.NetworkInterfaceType is NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet)
            .SelectMany(i => i.GetIPProperties().GatewayAddresses)
            .Select(address => address.Address)
            .Where(ip => !ip.Equals(System.Net.IPAddress.Any) && !ip.Equals(System.Net.IPAddress.IPv6Any))
            .OrderBy(ip => ip.AddressFamily != AddressFamily.InterNetwork).FirstOrDefault();
        if (gateway == null) return "未找到可测试的本地网关。";
        using var ping = new Ping();
        var replies = new List<long>();
        for (int i = 0; i < 3; i++)
        {
            var response = await ping.SendPingAsync(gateway, 1000);
            if (response.Status == IPStatus.Success) replies.Add(response.RoundtripTime);
        }
        return replies.Count == 0 ? "网关未回应，可能禁用了 ICMP。不能据此判定断网。" :
            $"网关平均 {replies.Average():0.#} ms   ·   峰值 {replies.Max()} ms   ·   收到 {replies.Count}/3 次回应";
    }

    record SpeedReport(int Code, bool Partial, List<(string Name,long Down,long Up)> Rates);
    static async Task<SpeedReport> SampleRates(bool admin)
    {
        var nonce = Guid.NewGuid().ToString("N");
        using var pipe = admin ? new NamedPipeServerStream("Xi.Net." + nonce, PipeDirection.In, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly) : null;
        var options = new ProcessStartInfo(System.IO.Path.Combine(InstallDir, "Xi.exe"),
            "--network-sample" + (admin ? "=" + nonce : ""))
        {
            RedirectStandardOutput = !admin, CreateNoWindow = true, UseShellExecute = admin,
            WorkingDirectory = InstallDir
        };
        if (admin) options.Verb = "runas";
        try
        {
            using var proc = Process.Start(options) ?? throw new IOException();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var ct = timeout.Token;
            var exit = proc.WaitForExitAsync(ct);
            if (pipe != null)
            {
                var connect = pipe.WaitForConnectionAsync(ct);
                if (await Task.WhenAny(connect, exit) == exit && !pipe.IsConnected)
                    return new(proc.ExitCode == 0 ? 13 : proc.ExitCode, false, []);
                await connect;
            }
            using var reader = pipe != null ? new StreamReader(pipe) : proc.StandardOutput;
            var data = await reader.ReadToEndAsync(ct);
            await exit;
            if (proc.ExitCode != 0) return new(proc.ExitCode, false, []);
            return RatesFromSample(data);
        }
        catch (System.ComponentModel.Win32Exception e) { return new(e.NativeErrorCode, false, []); }
        catch (OperationCanceledException) { return new(1460, false, []); }
    }

    static SpeedReport RatesFromSample(string data)
    {
        var lines = data.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0) return new(13, false, []);
        var header = lines[0].Split(' ');
        if (header.Length != 2 || !long.TryParse(header[0], out var elapsed) || elapsed < 1000) return new(13, false, []);
        var sums = new Dictionary<string,(string Name,long Down,long Up)>(StringComparer.OrdinalIgnoreCase);
        var catalog = new SoftwareCatalog();
        foreach (string line in lines.Skip(1).Take(4096))
        {
            var fields = line.Split(' ');
            if (fields.Length != 3 || !int.TryParse(fields[0], out var id) || id < 1 ||
                !long.TryParse(fields[1], out var down) || !long.TryParse(fields[2], out var up) || down < 0 || up < 0) continue;
            var path = SoftwareCatalog.ImagePath(id);
            var product = path != null ? catalog.Identify(System.IO.Path.GetFileName(path), path) :
                new Software("pid:" + id, id == 4 ? "系统服务" : "进程 " + id, "其他", null, 0);
            var old = sums.GetValueOrDefault(product.Key);
            sums[product.Key] = (product.Title, checked(old.Down + down), checked(old.Up + up));
        }
        return new(0, header[1] == "1", sums.Values.OrderByDescending(x => x.Down + x.Up).Take(10)
            .Select(x => (x.Name, checked(x.Down * 1000) / elapsed, checked(x.Up * 1000) / elapsed)).ToList());
    }
}
