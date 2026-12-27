using Microsoft.Data.Sqlite;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Windows.Storage.Pickers;
using Path = System.IO.Path;

namespace Xi;

[System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string, long>), TypeInfoPropertyName = "Scan")]
internal partial class ScanJsonContext : System.Text.Json.Serialization.JsonSerializerContext { }

public partial class App
{
    string locatorDir = "";
    string Locator => locatorDir + ".location";
    bool moving;

    void InitStorage()
    {
        locatorDir = dir;
        // The default directory still hosts local error diagnostics.
        Directory.CreateDirectory(locatorDir);
        // A copied test folder can contain a locator for a different instance.
        // Test UI always starts with the database beside its own binaries.
        if (!test) dir = StoredPath();
        ini = Path.Combine(dir, "xi.ini");
    }

    string StoredPath()
    {
        if (!File.Exists(Locator)) return locatorDir;
        try
        {
            string path = File.ReadAllText(Locator, Encoding.Unicode);
            if (Path.IsPathFullyQualified(path) && path.Length >= 3 && path[1] == ':' && !path.Contains('\0'))
                return path;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        // The monitor will warn and refuse to create a new DB for a bad pointer.
        return locatorDir;
    }

    UIElement StoragePanel()
    {
        var label = Text(dir, 13, false, Sub);
        label.TextWrapping = TextWrapping.Wrap;
        var line = Col(4);
        line.Children.Add(Text(Loc.T("统计数据位置"), 14, true));
        line.Children.Add(label);
        var select = Btn(Loc.T("更改位置"), PickStorage);
        select.IsEnabled = !test;
        var path=new Border { Child=Pair(line,select),CornerRadius=new CornerRadius(8),
            Background=Brush(Dark?"202B3A":"F4F7FC"),Padding=new Thickness(14,10,14,10) };
        return Panel("",SettingTitle("\uE8B7",Loc.T("数据与存储")),path, HeatmapNote(Loc.T("更改位置会自动迁移数据和设置。"),Sub));
    }

    async void PickStorage()
    {
        if (moving || test) return;
        if (exporting) { Info(Loc.T("正在导出"), Text(Loc.T("请在导出完成后更改存储位置。"))); return; }
        try
        {
            var picker = new FolderPicker();
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(win));
            var folder = await picker.PickSingleFolderAsync();
            if (folder == null || closed || moving || exporting) return;
            string target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder.Path));
            if (SamePath(dir, target)) return;
            if (target.Length < 3 || target[1] != ':' || new DriveInfo(target).DriveType == DriveType.Network)
                throw new IOException(Loc.T("请选择本机磁盘目录，网络路径不支持当前数据库模式。"));
            await ChangeStorage(target, core);
        }
        catch (Exception e)
        {
            if (!closed) Info(Loc.T("无法更改存储位置"), new TextBlock { Text = e.Message, TextWrapping = TextWrapping.Wrap });
        }
    }

    static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
                      Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    static SqliteConnection OpenReader(string path)
    {
        var con = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(path, "activity.db"),
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
            DefaultTimeout = 2
        }.ToString());
        try { con.Open(); return con; }
        catch { con.Dispose(); throw; }
    }

    async Task ChangeStorage(string target, nint monitor)
    {
        FlushTaskbar();
        moving = true;
        folderStop?.Cancel();
        version++;
        var pending = Task.WhenAll(folderTask, workerTail, detailReadTail, databaseTask ?? Task.CompletedTask, (Task?)pendingComparison ?? Task.CompletedTask);
        ResetLedger();
        StopLoading();
        if (pending != null)
        {
            try { await pending; }
            catch (Exception) { /* Any unsuccessful read is superseded by reopening below. */ }
        }
        var old = dir;
        root.IsHitTestVisible = false;
        content.Children.Clear();
        Add(Text(Loc.T("正在迁移统计数据…"), 22, true), new ProgressBar { IsIndeterminate = true });
        db.Dispose();
        string warning = "";
        try
        {
            warning = await Task.Run(() => MoveStorage(old, target, monitor));
        }
        finally
        {
            if (!closed)
            {
                moving = false;
                if (exitPending) MonitorExited();
                else
                {
                    root.IsHitTestVisible = true;
                    dir = StoredPath();
                    ini = Path.Combine(dir, "xi.ini");
                    db = OpenReader(dir);
                    Draw();
                }
            }
        }
        if (!closed && warning != "")
            Info(Loc.T("数据已迁移"), new TextBlock { Text = warning, TextWrapping = TextWrapping.Wrap });
    }

    [DllImport("user32", EntryPoint = "SendMessageW")]
    static extern nint SendStorageMessage(nint hwnd, uint message, nint command, nint owner);

    static bool StorageCommand(nint monitor, int action) =>
        monitor != 0 && SendStorageMessage(monitor, 0x8000 + 66, action, Environment.ProcessId) == 1;

    void Publish(string destination)
    {
        string tmp = Locator + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(Encoding.Unicode.GetPreamble());
                stream.Write(Encoding.Unicode.GetBytes(destination));
                stream.Flush(true);
            }
            File.Move(tmp, Locator, true);
        }
        finally { File.Delete(tmp); }
    }

    static IEnumerable<string> OwnedFiles(string folder)
    {
        yield return Path.Combine(folder, "activity.db");
        string settings = Path.Combine(folder, "xi.ini");
        if (File.Exists(settings)) yield return settings;
        foreach (string file in Directory.EnumerateFiles(folder, ScanPrefix + "*.json"))
        {
            var stem = Path.GetFileNameWithoutExtension(file);
            if (!stem.StartsWith(ScanPrefix, StringComparison.Ordinal) ||
                stem.Length != ScanPrefix.Length + 64 || !stem.Skip(ScanPrefix.Length).All(Uri.IsHexDigit)) continue;
            // ScanFolder writes exactly this shape. Never take unrelated JSON.
            if (File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint)) continue;
            Dictionary<string, long>? scan;
            try
            {
                using var stream = File.OpenRead(file);
                scan = JsonSerializer.Deserialize(stream, ScanJsonContext.Default.Scan);
            }
            catch (JsonException) { continue; }
            if (scan != null) yield return file;
        }
    }

    static void VerifiedCopy(string source, string destination)
    {
        if (File.GetAttributes(source).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException(Loc.T("请先将数据文件从链接还原为本地文件。"));
        using var src = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var dst = new FileStream(destination, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        src.CopyTo(dst);
        dst.Flush(true);
        src.Position = dst.Position = 0;
        var a = new byte[65536];
        var b = new byte[a.Length];
        while (src.Position < src.Length)
        {
            int n = src.Read(a);
            dst.ReadExactly(b, 0, n);
            if (n == 0 || !a.AsSpan(0, n).SequenceEqual(b.AsSpan(0, n)))
                throw new IOException(Loc.T("迁移校验失败，未更换数据目录。"));
        }
    }

    static void CheckDatabase(string folder)
    {
        using var con = OpenReader(folder);
        using var cmd = con.CreateCommand();
        cmd.CommandText = "PRAGMA quick_check";
        if ((string?)cmd.ExecuteScalar() != "ok")
            throw new IOException(Loc.T("数据库校验失败。"));
    }

    // Only application files are moved. A successful flush + WAL truncate and
    // closed reader/writer are required before copying the standalone main DB.
    string MoveStorage(string old, string target, nint monitor)
    {
        if (!SamePath(StoredPath(), old))
            throw new IOException(Loc.T("存储位置已经改变，请重新打开统计中心。"));
        foreach (string name in new[] { "activity.db", "activity.db-wal", "activity.db-shm", "activity.db-journal", "xi.ini" })
            if (Path.Exists(Path.Combine(target, name))) throw new IOException(Loc.T("该目录已有同名数据文件，请选择其他目录。"));

        string stage = Path.Combine(target, ".xi-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        var installed = new List<string>();
        var copied = new List<string>();
        bool released = false, published = false, live = false;
        try
        {
            if (!StorageCommand(monitor, 1))
                throw new IOException(Loc.T("常驻端未响应或数据库正忙，请确认已运行新版 Xi.exe 后重试。"));
            released = true;
            var files = OwnedFiles(old).ToList();
            foreach (string source in files)
            {
                var path = Path.Combine(stage, Path.GetFileName(source));
                copied.Add(path);
                VerifiedCopy(source, path);
            }
            CheckDatabase(stage);
            foreach (string path in copied)
            {
                string dest = Path.Combine(target, Path.GetFileName(path));
                File.Move(path, dest, false);
                installed.Add(dest);
            }
            Publish(target);
            published = true;
            if (!StorageCommand(monitor, 2))
                throw new IOException(Loc.T("无法启用新目录。"));
            live = true;
            var pending = new List<string>();
            foreach (var source in files)
            {
                try { File.Delete(source); }
                catch (IOException) { pending.Add(Path.GetFileName(source)); }
                catch (UnauthorizedAccessException) { pending.Add(Path.GetFileName(source)); }
            }
            return pending.Count == 0 ? "" : Loc.T("原目录中有文件未能移除：") + string.Join("、", pending);
        }
        finally
        {
            if (released && !live)
            {
                try { if (published) Publish(old); }
                finally
                {
                    // Do not discard the verified target if the original database
                    // is also unavailable. End the migration handshake explicitly.
                    if (!StorageCommand(monitor, 2))
                    {
                        StorageCommand(monitor, 3);
                        throw new IOException(Loc.T("无法重新打开统计库，已保留原文件和已复制的文件。"));
                    }
                }
                foreach (string file in installed) TryDelete(file);
            }
            foreach (string file in copied) TryDelete(file);
            TryDelete(Path.Combine(stage, "activity.db-shm"));
            TryDelete(Path.Combine(stage, "activity.db-wal"));
            try { Directory.Delete(stage, false); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // Invoked only by tests/storage.ps1 using an isolated, disposable binary copy.
    void StorageTest()
    {
        if (!test || !System.IO.File.Exists(Path.Combine(locatorDir, "storage-test.flag")))
        {
            Exit();
            return;
        }
        try
        {
            nint monitor = FindWindow("XiTest.v1", null);
            var target = Path.Combine(locatorDir, Loc.T("迁移目录"));
            Directory.CreateDirectory(target);
            var unrelated = Path.Combine(dir, new string('B', 64) + ".json");
            File.WriteAllText(unrelated, "{}");
            var fixture = Path.Combine(dir, ScanPrefix + new string('A', 64) + ".json");
            File.WriteAllText(fixture, "{\"foo\":123}");
            File.WriteAllText(ini, "[Xi]\nMode=2\n");
            File.WriteAllText(Path.Combine(target, "xi.ini"), "existing");
            bool collision = false;
            try { MoveStorage(dir, target, monitor); }
            catch (IOException) { collision = true; }
            if (!collision || File.ReadAllText(Path.Combine(target, "xi.ini")) != "existing") throw new Exception("Collision check failed");
            File.Delete(Path.Combine(target, "xi.ini"));
            if (MoveStorage(dir, target, monitor) != "") throw new Exception("Incomplete cleanup");
            CheckDatabase(target);
            if (!File.Exists(unrelated) || File.Exists(fixture) || File.Exists(ini) || File.Exists(Path.Combine(dir, "activity.db")) ||
                !File.Exists(Path.Combine(target, Path.GetFileName(fixture))) || !SamePath(target, StoredPath()))
                throw new Exception("Migration verification failed");
            using var con = OpenReader(target);
            using var cmd = con.CreateCommand();
            cmd.CommandText = "SELECT SUM(k) FROM usage";
            if (Convert.ToInt64(cmd.ExecuteScalar()) < 25) throw new Exception("Missing unflushed activity");
            File.WriteAllText(Path.Combine(locatorDir, "storage-result.txt"), "PASS");
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(locatorDir, "storage-result.txt"), ex.ToString()); }
        finally { Exit(); }
    }
}
