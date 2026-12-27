using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Xi;
public partial class App
{
    LiveView? liveView;
    readonly SemaphoreSlim liveGate = new(1, 1);

    UIElement LiveDashboard()
    {
        StopLiveDashboard();
        liveView = new LiveView(this);
        return liveView.Root;
    }

    void StopLiveDashboard()
    {
        liveView?.Close();
        liveView = null;
    }

    sealed class LiveView
    {
        readonly App app;
        readonly int seconds;
        readonly bool network;
        readonly TextBlock status, rankTitle;
        readonly Button pause;
        readonly List<LivePoint> points = new(32);
        readonly LiveChart[] charts;
        readonly Border sorting = new();
        readonly Expander cores;
        readonly List<(TextBlock Label, ScaleTransform Bar)> levels = [];
        readonly List<(Grid Row, TextBlock Title, TextBlock Count, TextBlock Value, ScaleTransform Bar)> ranks = [];
        readonly TextBlock noRows;
        LiveSample? sample;
        CancellationTokenSource? session;
        int order, coreCount;
        bool paused, suspended, listening, disposed;
        public StackPanel Root { get; }
        public event Action<bool>? PauseChanged;
        public LiveView(App owner)
        {
            app = owner;
            bool slow = owner.Opt("Low") != 0;
            try { slow |= Windows.System.Power.PowerManager.PowerSupplyStatus == Windows.System.Power.PowerSupplyStatus.NotPresent; }
            catch (Exception) { slow = true; }
            seconds = slow ? 4 : 2;
            network = app.Opt("Network", 1) != 0;
            Root = Col(app.dense ? 9 : 12);
            status = Text(Loc.T("正在采样…"), 13, false, app.Sub);
            status.TextWrapping = TextWrapping.Wrap;
            pause = app.Btn(Loc.T("暂停"), Toggle);
            pause.MinWidth = 70;
            pause.Padding = new Thickness(10, 4, 10, 4);
            var label = new Border { Background = Brush(app.Accent), Width = 7, Height = 7, CornerRadius = new(4) };
            Root.Children.Add(Pair(Leading(label, status), pause));
            charts = Enumerable.Range(0, 5).Select(i => new LiveChart(app, points, i)).ToArray();
            Root.Children.Add(app.Columns([charts[0].Card, charts[1].Card, charts[2].Card], 3, !app.tiny));
            Root.Children.Add(app.Columns([charts[3].Card, charts[4].Card], 2));
            cores = new Expander { Header = Loc.T("逻辑处理器"), HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Visibility = Visibility.Collapsed };
            cores.Expanding += (_, _) => UpdateCores(true);
            Root.Children.Add(cores);
            var list = Col(11);
            rankTitle = Text(Loc.T("应用排行"), 16, true);
            if (app.tiny) { list.Children.Add(rankTitle); list.Children.Add(sorting); }
            else list.Children.Add(Pair(rankTitle, sorting));
            noRows = Text(Loc.T("等待采样"), 13, false, app.Sub);
            list.Children.Add(noRows);
            for (int i = 1; i <= 5; i++)
            {
                var name = Text("", 14, true);
                var n = Text("", 12, false, app.Sub);
                var value = Text("", 14, true);
                if (!app.tiny)
                {
                    value.MinWidth = 94;
                    value.TextAlignment = TextAlignment.Right;
                }
                var number = Text(i.ToString("00"), 12, true, app.Sub);
                var meter = Track(out var scale);
                var block = Col(5);
                var summary = app.tiny ? Pair(name, value) : Pair(Pair(name, n), value);
                block.Children.Add(summary);
                block.Children.Add(meter);
                var row = new Grid { ColumnSpacing = 12, Visibility = Visibility.Collapsed };
                row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new());
                Grid.SetColumn(block, 1);
                row.Children.Add(number);
                row.Children.Add(block);
                ranks.Add((row, name, n, value, scale));
                list.Children.Add(row);
            }
            Select(0);
            Root.Children.Add(app.Panel("", list));
            Root.Loaded += OnLoaded;
            Root.Unloaded += OnUnloaded;
        }

        Border Track(out ScaleTransform scale)
        {
            scale = new ScaleTransform { ScaleX = 0 };
            return new Border { Height = 4, CornerRadius = new(2), Background = Brush(app.Dark ? "3A4960" : "E8EFF8"),
                Child = new Border { CornerRadius = new(2), Background = Brush(app.Accent), RenderTransform = scale } };
        }

        void UpdateCores(bool opening = false)
        {
            if (sample == null) return;
            var values = sample.Cores;
            cores.Visibility = values.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (values.Length == 0) return;
            if (coreCount != values.Length)
            {
                coreCount = values.Length;
                cores.Header = (Loc.English ? $"Logical processors  ·  {coreCount}" : $"逻辑处理器  ·  {coreCount}");
            }
            if (levels.Count != values.Length)
            {
                if (!opening && !cores.IsExpanded) return;
                levels.Clear();
                var cells = new UIElement[values.Length];
                for (int i = 0; i < cells.Length; i++)
                {
                    var block = Col(5);
                    var text = Text("", 12, false, app.Sub);
                    block.Children.Add(text);
                    block.Children.Add(Track(out var scale));
                    levels.Add((text, scale));
                    cells[i] = block;
                }
                cores.Content = app.Columns(cells, app.tiny ? 2 : app.narrow ? 3 : 4, true);
            }
            if (!opening && !cores.IsExpanded) return;
            for (int i = 0; i < values.Length; i++)
            {
                var (id, load) = values[i];
                levels[i].Label.Text = $"CPU {id}   {load:F0}%";
                levels[i].Bar.ScaleX = load / 100;
            }
        }

        void Select(int index)
        {
            order = index;
            sorting.Child = app.Segments(["CPU", Loc.T("内存"), Loc.T("读取"), Loc.T("写入")], order, Select);
            var hint = order switch
            {
                0 => Loc.T("合并同一应用的进程，按整机 CPU 占比排序。"),
                1 => Loc.T("按工作集合计排序，共享内存可能重复计算。"),
                _ => Loc.T("进程 I/O 包含文件、网络和设备读写。")
            };
            ToolTipService.SetToolTip(rankTitle,hint);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(rankTitle,hint);
            UpdateRanks();
        }

        void UpdateRanks()
        {
            if (sample == null) return;
            double Score(LiveApp a) => order switch { 0 => a.Cpu, 1 => a.Memory, 2 => a.Read, _ => a.Write };
            var sorted = sample.Apps.Where(a => Score(a) > 0)
                .OrderByDescending(Score).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase).Take(ranks.Count).ToArray();
            noRows.Visibility = sorted.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (sorted.Length == 0) noRows.Text = sample.Warming ? Loc.T("正在采样…") : sample.Apps.Length == 0 ?
                Loc.T("应用计数器不可用") : Loc.T("当前没有活动");
            for (int i = 0; i < ranks.Count; i++)
            {
                var row = ranks[i];
                row.Row.Visibility = i < sorted.Length ? Visibility.Visible : Visibility.Collapsed;
                if (i >= sorted.Length) continue;
                var item = sorted[i];
                row.Title.Text = item.Name;
                row.Count.Text = (Loc.English ? $"{item.Count} {(item.Count == 1 ? "process" : "processes")}" : $"{item.Count} 个进程");
                row.Value.Text = order switch
                {
                    0 => item.Cpu < .1 ? "<0.1%" : $"{item.Cpu:F1}%",
                    1 => Size(item.Memory),
                    _ => LiveChart.Rate(Score(item))
                };
                row.Bar.ScaleX = Score(item) / Score(sorted[0]);
            }
        }

        public void Present(LiveSample next)
        {
            if (disposed || suspended) return;
            sample = next;
            points.RemoveAll(p => next.Point.Tick - p.Tick > 60000);
            if (points.Count >= 32) points.RemoveAt(0);
            points.Add(next.Point);
            foreach (var chart in charts) chart.Update(next, network);
            UpdateRanks();
            UpdateCores();
            status.Text = next.Warming ? Loc.T("正在采样…") : (Loc.English ? $"Last 60 s  ·  Updates every {seconds} s" : $"过去 60 秒  ·  每 {seconds} 秒更新");
        }

        void Toggle()
        {
            paused = !paused;
            pause.Content = paused ? Loc.T("继续") : Loc.T("暂停");
            if (paused) status.Text = Loc.T("已暂停");
            Sync();
        }

        void OnLoaded(object sender, RoutedEventArgs args)
        {
            if (disposed || listening || app.test) return;
            app.win.AppWindow.Changed += OnWindowChanged;
            listening = true;
            Sync();
        }
        void OnUnloaded(object sender, RoutedEventArgs args) => Close();
        void OnWindowChanged(AppWindow sender, AppWindowChangedEventArgs args) => Sync();
        void Sync()
        {
            if (disposed || app.closed || (!app.test && !listening)) return;
            SetVisible(app.test || app.win.AppWindow.IsVisible &&
                app.win.AppWindow.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Minimized });
        }

        void Suspend(bool value)
        {
            if (suspended == value) return;
            suspended = value;
            PauseChanged?.Invoke(value);
        }

        // Window visibility and the user's pause choice are independent.
        // Stop both workers immediately and resume only when both allow it.
        public void SetVisible(bool visible)
        {
            if (disposed) return;
            Suspend(!visible || paused || app.closed || app.moving || !app.liveResources || app.page != 1);
            if (suspended)
            {
                Cancel();
                return;
            }
            if (app.test || session != null) return;
            points.Clear();
            session = new();
            _ = Run(session);
        }
        void Cancel()
        {
            session?.Cancel();
            session = null;
        }
        public void Close()
        {
            if (disposed) return;
            disposed = true;
            Suspend(true);
            PauseChanged = null;
            Root.Loaded -= OnLoaded;
            Root.Unloaded -= OnUnloaded;
            if (listening) app.win.AppWindow.Changed -= OnWindowChanged;
            Cancel();
        }

        // Serialize repeated page changes. Cancellation never races a native
        // call with disposal, and the UI cannot accumulate queued samples.
        async Task Run(CancellationTokenSource owner)
        {
            var token = owner.Token;
            try
            {
                status.Text = Loc.T("正在采样…");
                await app.liveGate.WaitAsync(token);
                try
                {
                    var probe = new LiveSampler(network);
                    try
                    {
                        while (!token.IsCancellationRequested)
                        {
                            var frame = await Task.Run(probe.Read, token);
                            token.ThrowIfCancellationRequested();
                            Sync();
                            token.ThrowIfCancellationRequested();
                            Present(frame);
                            var wait = Math.Max(500, seconds * 1000 - (Environment.TickCount64 - frame.Point.Tick));
                            await Task.Delay(TimeSpan.FromMilliseconds(wait), token);
                        }
                    }
                    finally { await Task.Run(probe.Dispose); }
                }
                finally { app.liveGate.Release(); }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception)
            {
                if (session != owner || disposed) return;
                paused = true;
                status.Text = Loc.T("采样中断，请稍后重试");
                pause.Content = Loc.T("重试");
                Suspend(true);
            }
            finally
            {
                if (session == owner) session = null;
                owner.Dispose();
            }
        }
    }
}
