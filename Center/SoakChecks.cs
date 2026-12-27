using Microsoft.UI.Xaml.Controls;
using System.Diagnostics;

namespace Xi;

public partial class App
{
    // Invoked only against a disposable --test installation. No timers or
    // process measurements are registered in a normal statistics window.
    async Task CheckNavigationCycles()
    {
        if (!test || core != 0 || System.IO.Path.GetFileName(dir) != "testdata") throw new InvalidOperationException();
        string log = System.IO.Path.Combine(dir, "cycles.txt");
        File.WriteAllText(log, "");
        int language = LanguageOption, theme = Opt("Theme");
        var initial = day;
        using var process = Process.GetCurrentProcess();
        int rounds = Environment.GetCommandLineArgs().Contains("--extended") ? 18 : 6;
        var pagesSeen = new List<WeakReference>();
        int handles = 0;
        long managed = 0;
        try
        {
            await AwaitPage();
            for (int round = 1; round <= rounds; round++)
            {
                int mode = (round - 1) % 2 + 1;
                Save("Language", mode);
                Save("Theme", mode);
                await Task.Delay(240);
                Go(0);
                await AwaitPage();
                period = 3;
                Draw();
                if (visiblePicker != (period,day)) throw new Exception("Pending year selection not shown");
                period = 0;
                Draw();
                Refresh();
                Go(3);
                Go(2);
                Go(0);
                await AwaitPage();
                if (shownDate != (0,From) || content.Children.Any(c => !c.IsHitTestVisible))
                    throw new Exception("Stale or disabled overview");
                period = 2;
                day = initial.AddMonths(-1);
                Draw();
                await AwaitPage();
                Go(2);
                await AwaitPage();
                day = new DateTime(day.Year,day.Month,day.Day == 1 ? 2 : 1);
                Draw();
                await AwaitPage();
                Go(0);
                await AwaitPage();
                var pick = Elements<CalendarDatePicker>(content).Single();
                if (pick.Date?.Date != day) throw new Exception("Cached calendar belongs to another day");
                period = 0;
                day = initial;
                foreach (int id in Enumerable.Range(0,pages.Length))
                {
                    Go(id);
                    await AwaitPage();
                    pagesSeen.Add(new WeakReference(content));
                    if (heading.Text != pages[id] || openDialog != null || content.Children.Count == 0)
                        throw new Exception("Unstable page " + id);
                    if (id == 1)
                    {
                        liveResources = true;
                        Draw();
                        await AwaitPage();
                        liveResources = false;
                        Draw();
                        await AwaitPage();
                    }
                    if (id == 3)
                    {
                        var owner = content;
                        var dialog = ShowInfo(pages[id], DialogSummary("A","12","B"), icons[id]);
                        await Task.Delay(285);
                        openDialog!.Hide();
                        await dialog;
                        if (owner != content || !rail.IsHitTestVisible) throw new Exception("Dialog changed owner");
                    }
                }
                await Task.WhenAll(workerTail, detailReadTail, folderTask).WaitAsync(TimeSpan.FromSeconds(6));
                await Task.Delay(380);
                if (liveView != null || waiting || !folderTask.IsCompleted || recentViews.Count > 2 ||
                    softwareIcons.Count > IconCacheLimit || openDialog != null)
                    throw new Exception("Activity or cache outlived the page");
                long bytes = GC.GetTotalMemory(true);
                int alive = pagesSeen.Count(x => x.IsAlive);
                process.Refresh();
                File.AppendAllText(log, $"cycle {round} pages={alive}/{pagesSeen.Count} handles={process.HandleCount} managed={bytes/1048576d:F1} MiB private={process.PrivateMemorySize64/1048576d:F1} MiB\n");
                if (round == 2) (handles,managed) = (process.HandleCount,bytes);
                if (round == rounds && (alive > 6 || bytes - managed > 32L*1024*1024 || process.HandleCount - handles > 120))
                    throw new Exception("Sustained resource growth after warm-up");
            }
            File.AppendAllText(log, "PASS\n");
        }
        finally
        {
            Save("Language",language);
            Save("Theme",theme);
            win.Close();
        }
    }
}
