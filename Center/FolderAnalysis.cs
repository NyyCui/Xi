using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Text.Json;
using Path = System.IO.Path;

namespace Xi;

public partial class App
{
    record Volume(string Name, long Available, long Total);
    Task<List<Volume>>? volumeRead;
    static List<Volume> FixedVolumes()
    {
        var result = new List<Volume>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType == DriveType.Fixed && drive.IsReady)
                    result.Add(new(drive.Name, drive.AvailableFreeSpace, drive.TotalSize));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return result;
    }

    async void ReadVolumes(StackPanel host, int stamp)
    {
        List<Volume> drives;
        try
        {
            if (volumeRead is not { IsCompleted: false }) volumeRead = Task.Run(FixedVolumes);
            drives = await volumeRead;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { drives = []; }
        if (closed || moving || stamp != version) return;
        foreach (var d in drives)
            host.Children.Add(Panel(d.Name, Kv(Loc.T("可用 / 总容量"), Size(d.Available) + " / " + Size(d.Total)),
                new ProgressBar { Value = Math.Clamp(100d * (d.Total - d.Available) / Math.Max(1, d.Total), 0, 100) }));
        if (drives.Count == 0) host.Children.Add(Empty(Loc.T("暂无磁盘信息")));
    }

    CancellationTokenSource? folderStop;
    Task folderTask = Task.CompletedTask;
    const string ScanPrefix = "xi-scan-";
    record FolderRow(string Name, long Bytes, long Delta);
    record FolderResult(bool Compared, FolderRow[] Rows);
    static FolderResult ScanFolder(string source, string output, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var root = new DirectoryInfo(source);
        int offset = root.FullName.Length + (Path.EndsInDirectorySeparator(root.FullName) ? 0 : 1);
        var rows = new Dictionary<string, long>();
        var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint };
        if (!root.Exists) throw new DirectoryNotFoundException();
        foreach (var item in root.EnumerateFileSystemInfos("*", options))
        {
            cancel.ThrowIfCancellationRequested();
            if (item is not FileInfo file) continue;
            int slash = file.FullName.IndexOf('\\', offset);
            // No real folder can have an empty name. Display text depends on the UI language.
            string key = slash < 0 ? "" : file.FullName[offset..slash];
            try { rows[key] = checked(rows.GetValueOrDefault(key) + file.Length); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        cancel.ThrowIfCancellationRequested();
        string id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(source.ToUpperInvariant())));
        var path = Path.Combine(output, ScanPrefix + id + ".json");
        // Existing scans have no prefix. Read only this exact folder's digest
        // and leave unmarked files untouched, including during migration.
        bool legacy = !File.Exists(path);
        string previousPath = legacy ? Path.Combine(output, id + ".json") : path;
        Dictionary<string,long>? prior = null;
        if (File.Exists(previousPath) && !File.GetAttributes(previousPath).HasFlag(FileAttributes.ReparsePoint))
        {
            try
            {
                using var stream = File.OpenRead(previousPath);
                prior = JsonSerializer.Deserialize(stream, ScanJsonContext.Default.Scan);
                if (prior?.Values.Any(x => x < 0) == true) prior = null;
            }
            catch (JsonException) { }
        }
        if (legacy && prior != null && !prior.ContainsKey(""))
        {
            foreach (var label in new[] { "根目录文件", "Root files" })
                if (prior.ContainsKey(label) && !Directory.Exists(Path.Combine(source, label)) && prior.Remove(label, out long bytes))
                {
                    prior[""] = bytes;
                    break;
                }
        }
        var last = prior ?? new();
        var changes = rows.Keys.Union(last.Keys).Select(key => new FolderRow(key, rows.GetValueOrDefault(key),
            rows.GetValueOrDefault(key) - last.GetValueOrDefault(key)))
            .OrderByDescending(row => Math.Abs(row.Delta)).ThenByDescending(row => row.Bytes)
            .ThenBy(row => row.Name, StringComparer.Ordinal).ToArray();
        cancel.ThrowIfCancellationRequested();
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                JsonSerializer.Serialize(stream, rows, ScanJsonContext.Default.Scan);
            cancel.ThrowIfCancellationRequested();
            File.Move(temp, path, true);
        }
        finally { TryDelete(temp); }
        return new(prior != null, changes);
    }

    async void Folder(StackPanel host)
    {
        if (closed || moving || folderStop is { IsCancellationRequested: false }) return;
        var stamp = version;
        using var stop = new CancellationTokenSource();
        folderStop = stop;
        try
        {
            var picker = new Windows.Storage.Pickers.FolderPicker();
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(win));
            var folder = await picker.PickSingleFolderAsync();
            if (folder == null || stop.IsCancellationRequested) return;
            var status = HeatmapNote(Loc.T("正在统计，切换页面可停止…"), Sub);
            host.Children.Clear();
            host.Children.Add(status);
            try { await folderTask; }
            catch (Exception) { /* A previous scan already reported its own error. */ }
            if (stop.IsCancellationRequested) return;
            string source = folder.Path, output = dir;
            var scan = Task.Run(() => ScanFolder(source, output, stop.Token), stop.Token);
            folderTask = scan;
            FolderResult result;
            try { result = await scan; }
            finally { if (ReferenceEquals(scan, folderTask)) folderTask = Task.CompletedTask; }
            if (closed || moving || stamp != version || stop.IsCancellationRequested) return;
            status.Text = Loc.T("文件逻辑大小 · 跳过链接及无权读取的文件");
            UIElement Entry(FolderRow row, int index)
            {
                var title = Text(row.Name == "" ? Loc.T("根目录文件") : row.Name, 14, row.Name == "");
                title.TextWrapping = TextWrapping.Wrap;
                title.TextTrimming = TextTrimming.None;
                var values = Col(2);
                values.Children.Add(Text(Size(row.Bytes), 14, true));
                if (result.Compared)
                    values.Children.Add(Text((row.Delta > 0 ? "+" : "") + Size(row.Delta), 12, false, Sub));
                return DialogListRow(Pair(title, values), index, 6);
            }
            var title = result.Compared ? Loc.T("目录变化 · 较上次扫描") : Loc.T("目录占用 · 首次扫描");
            host.Children.Add(Panel(title, HeatmapNote(source, Sub), result.Rows.Length == 0 ?
                Empty(Loc.T("目录中没有可统计的文件")) : Batch(result.Rows, 20, Entry)));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception)
        {
            if (closed || stamp != version || stop.IsCancellationRequested) return;
            host.Children.Clear();
            host.Children.Add(HeatmapNote(Loc.T("无法读取或保存此目录的统计结果。"), Sub));
        }
        finally { if (ReferenceEquals(stop, folderStop)) folderStop = null; }
    }
}
