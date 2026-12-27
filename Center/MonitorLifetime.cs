using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint window, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SetPropW(nint window, string key, nint value);
    [DllImport("kernel32.dll")] static extern SafeWaitHandle OpenProcess(uint access, bool inherit, int pid);

    // Hold a handle to the actual process instance. No timer, process-name scan,
    // title matching or termination of other windows is needed on exit.
    sealed class MonitorSignal : WaitHandle
    {
        public MonitorSignal(int pid) => SafeWaitHandle = OpenProcess(0x00100000, false, pid); // SYNCHRONIZE
    }

    MonitorSignal? monitorSignal;
    RegisteredWaitHandle? registration;
    bool exitPending, lifetimeTest;
    int expectedMonitor;
    ContentDialog? openDialog;

    bool PrepareMonitor(string[] args)
    {
        lifetimeTest = test && args.Contains("--lifetime-test");
        if (test && !lifetimeTest) return true;
        int index = Array.IndexOf(args, "--monitor");
        if (index >= 0)
        {
            // A late launch from the tray must never resurrect a monitor the
            // user already exited, including before WinUI finished starting.
            if (!int.TryParse(args.ElementAtOrDefault(index + 1), out expectedMonitor) || expectedMonitor <= 0) return false;
            return MonitorWindow() != 0;
        }
        var existing = MonitorWindow();
        if (existing != 0)
        {
            GetWindowThreadProcessId(existing, out expectedMonitor);
            return expectedMonitor > 0;
        }
        if (test) return false;
        using var startedMonitor = Process.Start(System.IO.Path.Combine(InstallDir, "Xi.exe"),"--from-center");
        return startedMonitor != null;
    }

    nint MonitorWindow()
    {
        var window = FindWindow(test ? "XiTest.v1" : "XiMonitor.v1", null);
        if (window == 0 || expectedMonitor == 0) return window;
        GetWindowThreadProcessId(window, out int pid);
        return pid == expectedMonitor ? window : 0;
    }

    async Task<bool> ConnectMonitor()
    {
        if (test && !lifetimeTest) return true;
        // Only direct launches may have to wait for Xi to create its HWND.
        for (int i = 0; expectedMonitor == 0 && i < 80 && !closed && MonitorWindow() == 0; i++)
            await Task.Delay(75);
        nint owner = MonitorWindow();
        if (closed || owner == 0 || GetWindowThreadProcessId(owner, out var pid) == 0) return false;
        expectedMonitor = pid;
        monitorSignal = new MonitorSignal(pid);
        if (monitorSignal.SafeWaitHandle.IsInvalid || monitorSignal.WaitOne(0)) return false;
        nint handle = WinRT.Interop.WindowNative.GetWindowHandle(win);
        // The monitor serializes registrations and activates the first window
        // if another launch got here first.
        if (!SetPropW(handle, "Xi.Center.Owner", owner) ||
            SendMessageTimeout(owner, 0x8000 + 67, handle, page, 2, 2200, out var result) == 0 || result != 1)
            return false;
        var queue = root.DispatcherQueue;
        registration = ThreadPool.RegisterWaitForSingleObject(monitorSignal,
            (_, _) => queue.TryEnqueue(MonitorExited), null, Timeout.Infinite, executeOnlyOnce: true);
        return true;
    }

    void MonitorExited()
    {
        if (closed) return;
        exitPending = true;
        if (moving) return;
        try { openDialog?.Hide(); }
        catch (COMException) { /* The popup presenter is already closing. */ }
        win.Close();
    }

    void ReleaseCenter()
    {
        FlushTaskbar();
        closed = true;
        folderStop?.Cancel();
        StopLiveDashboard();
        readingHealth?.Cancel();
        version++;
        registration?.Unregister(null);
        monitorSignal?.Dispose();
        ResetLedger();
        db?.Dispose();
        ReleaseWindowIcons();
    }

    async Task LifetimeScenario()
    {
        var args = Environment.GetCommandLineArgs();
        if (args.Contains("--language-sync") || args.Contains("--language-restore"))
            await CheckLanguageSync(args.Contains("--language-restore"));
        if (args.Contains("--with-dialog"))
        {
            await AwaitPage();
            if (apps.Count == 0) throw new InvalidOperationException("Missing fixture application");
            AppInfo(apps[0]);
            await Task.Delay(350);
            if (openDialog == null) throw new InvalidOperationException("Missing details dialog");
        }
        if (!closed) File.WriteAllText(System.IO.Path.Combine(dir, "center-ready.txt"), Environment.ProcessId.ToString());
    }
}
