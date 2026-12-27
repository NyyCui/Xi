using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text;
using System.Runtime.InteropServices;

namespace Xi;
public partial class App
{
    [DllImport("kernel32", EntryPoint = "GetPrivateProfileStringW", CharSet = CharSet.Unicode)]
    static extern uint ReadLimit(string section, string key, string fallback, StringBuilder result, uint size, string file);

    Button UsageLimitButton(SoftwareUse app)
    {
        static string Encode(string s) => Convert.ToHexString(Encoding.UTF8.GetBytes(s));
        string id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(app.Product.Key.ToUpperInvariant())));
        const string section = "DailyLimits";
        int Current() => Math.Clamp(GetPrivateProfileInt(section, id, 0, ini), 0, 1440);
        string Label() { int m = Current(); return m > 0 ? $"每日 {m} 分钟" : "每日限额"; }
        var button = new Button { Content = Label(), Padding = new Thickness(10, 6, 10, 6) };
        button.IsEnabled = app.Product != SoftwareCatalog.Unknown && app.Members.Any(m => !string.IsNullOrWhiteSpace(m.Image.Exe));
        if (!button.IsEnabled) { ToolTipService.SetToolTip(button, "未识别应用无法设置限额"); return button; }
        var flyout = new Flyout();
        button.Flyout = flyout;
        flyout.Opening += (_, _) =>
        {
            var minutes = new NumberBox
            {
                Header = "每日使用上限（分钟）", Minimum = 0, Maximum = 1440, Value = Current(),
                SmallChange = 5, LargeChange = 30, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline
            };
            var body = Col(12);
            body.Width = Math.Clamp(root.ActualWidth - 110, 200, 284);
            body.Children.Add(Text(app.Product.Title, 16, true));
            body.Children.Add(minutes);
            var notice = Text("每天按前台时长提醒一次，设为 0 关闭。", 12, false, Sub);
            notice.TextWrapping = TextWrapping.Wrap;
            body.Children.Add(notice);
            void Set(int value)
            {
                if (closed || moving) return;
                var previous = new StringBuilder(8192);
                ReadLimit(section, id, "", previous, 8192, ini);
                var images = SoftwareCatalog.LimitImages(app)
                    .Distinct(StringComparer.OrdinalIgnoreCase).Select(Encode)
                    .Concat(previous.ToString().Split('|').Skip(2)).Distinct();
                string? entry = value == 0 ? null : $"{value}|{Encode(app.Product.Title)}|{string.Join('|', images)}";
                if (entry?.Length >= 8100 || !WritePrivateProfileString(section, id, entry, ini) || Current() != value)
                {
                    notice.Text = "无法保存限额，请检查配置文件和目录权限。";
                    return;
                }
                if (core != 0) PostMessage(core, 0x8003, 0, 0);
                button.Content = Label();
                flyout.Hide();
            }
            var ok = Btn("保存", () => { if (double.IsFinite(minutes.Value)) Set((int)Math.Round(minutes.Value)); }, true);
            body.Children.Add(Pair(Btn("关闭限额", () => Set(0)), ok));
            flyout.Content = body;
        };
        return button;
    }

    bool exporting;
    UIElement ExportPanel()
    {
        var range = new ComboBox { ItemsSource = new[] { "今天", "近 7 天", "近 30 天", "全部记录" }, SelectedIndex = 1, MinWidth = 120 };
        var button = new Button { Content = "导出 CSV", IsEnabled = !test && !exporting };
        var note = Text("按天汇总，空白表示当天没有记录。", 12, false, Sub);
        note.TextWrapping = TextWrapping.Wrap;
        button.Click += async (_,_) =>
        {
            if (moving || exporting || closed) return;
            exporting = true;
            button.IsEnabled = false;
            try
            {
                var picker = new Windows.Storage.Pickers.FolderPicker();
                picker.FileTypeFilter.Add("*");
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(win));
                var folder = await picker.PickSingleFolderAsync();
                if (folder == null || closed || moving) return;
                var now = DateTime.Today;
                int days = new[] { 1, 7, 30, 0 }[Math.Max(0, range.SelectedIndex)];
                long from = days == 0 ? 0 : new DateTimeOffset(now.AddDays(1-days)).ToUnixTimeSeconds();
                long to = new DateTimeOffset(now.AddDays(1)).ToUnixTimeSeconds();
                if (core != 0) SendMessageTimeout(core, 0x8004, 0, 0, 2, 1200, out _);
                string source = dir, dest = folder.Path;
                note.Text = "正在生成每日统计…";
                string? path = await Task.Run(() => WriteSummary(source, dest, from, to));
                if (!closed) Info(path == null ? "暂无可导出的记录" : "已导出每日汇总",
                    Text(path ?? "所选日期没有统计记录，请尝试扩大范围。"), "\uE896");
            }
            catch (Exception) { if (!closed) Info("导出失败", Text("请检查文件夹权限和可用空间。")); }
            finally
            {
                exporting = false;
                if (!closed)
                {
                    button.IsEnabled = true;
                    note.Text = "按天汇总，空白表示当天没有记录。";
                }
            }
        };
        UIElement duration=tiny ? range : Row(Text("日期范围",13,false,Sub),range);
        ToolTipService.SetToolTip(range,"选择每日统计的导出范围");
        return tiny ? Panel("",SettingTitle("\uE896","数据导出"),Pair(duration,button),note)
            : Panel("",Pair(SettingTitle("\uE896","数据导出"),Row(duration,button)),note);
    }

    static string? WriteSummary(string source, string dest, long from, long to)
    {
        using var connection = OpenReader(source);
        using var command = connection.CreateCommand();
        // Indexed local-day ranges avoid a per-row callback, including across DST.
        // The Windows-supplied SQLite does not always implement 'localtime'.
        using var transaction = connection.BeginTransaction(deferred:true);
        command.Transaction = transaction;
        command.CommandText = "SELECT min(stamp) FROM (SELECT min(t) stamp FROM usage UNION ALL SELECT min(t) FROM metrics)";
        long earliest = L(command.ExecuteScalar() ?? DBNull.Value);
        if (earliest <= 0 || earliest >= to) return null;
        long lo = Math.Max(from, earliest);
        command.CommandText = """
            SELECT sum(ms),sum(k),sum(l+r+mid),sum(entries),sum(rx),sum(tx),sum(rd),sum(wr)
            FROM (
                SELECT sum(ms) AS ms,sum(k) AS k,sum(l) AS l,sum(r) AS r,sum(mid) AS mid,
                       sum(entries) AS entries,NULL AS rx,NULL AS tx,NULL AS rd,NULL AS wr
                FROM usage WHERE t >= $from AND t < $to HAVING count(*)>0
                UNION ALL
                SELECT NULL,NULL,NULL,NULL,NULL,NULL,sum(rx),sum(tx),sum(rd),sum(wr)
                FROM metrics WHERE t >= $from AND t < $to HAVING count(*)>0
            ) HAVING count(*)>0
            """;
        var low = command.Parameters.AddWithValue("$from", lo);
        var high = command.Parameters.AddWithValue("$to", to);
        command.Prepare();
        var lines = new List<string>();
        while (lo < to)
        {
            var day = DateTimeOffset.FromUnixTimeSeconds(lo).LocalDateTime.Date;
            long hi = Math.Min(new DateTimeOffset(day.AddDays(1)).ToUnixTimeSeconds(),to);
            if (hi <= lo) throw new InvalidDataException("日期边界无效");
            low.Value = lo;
            high.Value = hi;
            using var row = command.ExecuteReader();
            if (row.Read())
            {
                var line = new StringBuilder(day.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture));
                for (int i=0; i<8; i++)
                {
                    line.Append(',');
                    if (!row.IsDBNull(i)) line.Append(row.GetInt64(i).ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
                lines.Add(line.ToString());
            }
            lo = hi;
        }
        transaction.Commit();
        if (lines.Count == 0) return null;
        var target = System.IO.Path.Combine(dest, $"汐-每日统计-{DateTime.Now:yyyyMMdd-HHmmss-fff}.csv");
        var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (var writer = new StreamWriter(file, new UTF8Encoding(true)))
            {
                writer.WriteLine("日期,前台时长(毫秒),键盘次数,鼠标点击,切入前台,下载(字节),上传(字节),磁盘读取(字节),磁盘写入(字节)");
                foreach (var line in lines) writer.WriteLine(line);
            }
            File.Move(temp,target);
            return target;
        }
        catch { file.Dispose(); TryDelete(temp); throw; }
    }
}
