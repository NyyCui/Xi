using Microsoft.Data.Sqlite;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    // The software ledger already groups aliases and separates unrelated paths.
    // Resolve only the selected app's distinct executable identities, never one
    // query per PID or a scan of all historical key counts.
    static HeatmapData ReadAppKeys(SqliteConnection reader, SoftwareUse app,
        string first, string until, CancellationToken token)
    {
        var data = new HeatmapData();
        using var source = reader.CreateCommand();
        source.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='app_keys'";
        if (source.ExecuteScalar() == null) return data;
        source.CommandText = "SELECT id FROM app_key_source WHERE app=$exe AND path=$path";
        var exe = source.Parameters.Add("$exe",SqliteType.Text);
        var path = source.Parameters.Add("$path",SqliteType.Text);
        using var totals = reader.CreateCommand();
        totals.CommandText = """
            SELECT v,sum(n) FROM app_keys
            WHERE source_id=$source AND day >= $first AND day < $until GROUP BY v
            """;
        var id = totals.Parameters.Add("$source",SqliteType.Integer);
        totals.Parameters.AddWithValue("$first",first);
        totals.Parameters.AddWithValue("$until",until);
        var seen = new HashSet<long>();
        foreach (var image in app.Members.Select(m => (m.Image.Exe,m.Image.RecordedPath)).Distinct())
        {
            token.ThrowIfCancellationRequested();
            exe.Value = image.Exe;
            path.Value = image.RecordedPath ?? "";
            if (source.ExecuteScalar() is not long number || !seen.Add(number)) continue;
            id.Value = number;
            using var r = totals.ExecuteReader();
            while (r.Read()) data.Add(r.GetInt32(0),r.GetInt64(1));
        }
        return data;
    }

    string AppHeatHint()
    {
        if (Opt("Keys",1) == 0 || Opt("Apps",1) == 0) return Loc.T("需在设置中开启键盘次数和前台应用记录。");
        if (Opt("Heat") == 0) return Loc.T("先在「键鼠统计」打开按键热力图，再开启按应用记录。");
        if (Opt("AppHeat") == 0) return Loc.T("请在键鼠统计中开启「按应用记录键位」。");
        return "";
    }

    UIElement AppKeysView(SoftwareUse app, DateTime from, DateTime to, bool detail = false)
    {
        var panel = Col(10);
        var title = Text(app.Product.Title,14,true);
        var amount = Text("",13,true,Accent);
        panel.Children.Add(Pair(detail ? Text(Loc.T("本期键位统计"),14,true) : Leading(SoftwareIcon(app.Product.Path,app.Product.Title,24,true),title),amount));
        var details = new Border();
        panel.Children.Add(details);
        string hint = AppHeatHint();
        CancellationTokenSource? lifetime = null;
        async void Load()
        {
            if (!panel.IsLoaded || closed || moving) return;
            lifetime?.Cancel();
            using var request = new CancellationTokenSource();
            lifetime = request;
            var token = request.Token;
            try
            {
                var read = DetailQuery(db => ReadAppKeys(db,app,HeatmapData.Day(from),HeatmapData.Day(to),token));
                if (await Task.WhenAny(read,Task.Delay(200)) != read && !token.IsCancellationRequested && !closed)
                    amount.Text = Loc.T("读取中…");
                var data = await read;
                if (closed || moving || token.IsCancellationRequested || !panel.IsLoaded) return;
                amount.Text = data.Total > 0 ? (Loc.English ? Loc.Count(data.Total,"press","presses") : $"{data.Total:N0} 次") : "";
                if (data.Total > 0)
                {
                    var body = Col(8);
                    body.Children.Add(HeatmapGrid(data));
                    var frequent = HeatmapData.Layout.Concat(HeatmapData.Auxiliary).SelectMany(row => row)
                        .Where(cap => data[cap.Code]>0).OrderByDescending(cap => data[cap.Code]).Take(4)
                        .Select(cap => {
                            var info = Col(3);
                            info.Children.Add(Text(cap.Label,12,false,Sub));
                            info.Children.Add(Text((Loc.English ? Loc.Count(data[cap.Code],"press","presses") : $"{data[cap.Code]:N0} 次"),14,true));
                            return (UIElement)new Border { Child=info, CornerRadius=new CornerRadius(8),
                                Background=Brush(Dark ? "26344B" : "F1F6FD"), Padding=new Thickness(12,7,10,8) };
                        }).ToArray();
                    if (frequent.Length>0) body.Children.Add(Columns(frequent, Math.Min(tiny ? 2 : 4,frequent.Length),true));
                    if (hint.Length > 0 || app.Keys != data.Total)
                        body.Children.Add(HeatmapNote(Loc.T("这里只统计按应用记录开启期间的键位。"),Sub));
                    details.Child = body;
                }
                else
                {
                    details.Child = HeatmapNote(hint.Length > 0 ? hint :
                        Loc.T("这段时间没有该应用的键位记录。"),Sub);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception)
            {
                if (closed || moving || token.IsCancellationRequested || !panel.IsLoaded) return;
                amount.Text = "";
                details.Child = Pair(HeatmapNote(Loc.T("暂时无法读取应用键位。"),Sub),Btn(Loc.T("重试"),Load));
            }
            finally { if (lifetime == request) lifetime = null; }
        }
        panel.Loaded += (_,_) => Load();
        panel.Unloaded += (_,_) => lifetime?.Cancel();
        return panel;
    }

    string? heatSelection;
    void AddAppHeatPicker(StackPanel body, UIElement global, bool keyboard, bool enabled)
    {
        bool allowed = keyboard && enabled && Opt("Apps",1) != 0;
        var byApp = new ToggleSwitch {
            IsOn = Opt("AppHeat") != 0, IsEnabled = allowed || Opt("AppHeat") != 0,
            OnContent = Loc.T("开"), OffContent = Loc.T("关"), MinWidth = 84
        };
        AutomationProperties.SetName(byApp,Loc.T("按应用记录键位"));
        var explanation = HeatmapNote("",Sub);
        void Explain() => explanation.Text = allowed ? Loc.T("只按天保存每个前台应用的键位次数。") :
            Loc.T("需同时开启键盘次数、按键热力图和前台应用记录。");
        Explain();
        byApp.Toggled += (_,_) =>
        {
            if (closed || moving) return;
            if (byApp.IsOn != (Opt("AppHeat") != 0)) Save("AppHeat",byApp.IsOn ? 1 : 0);
            byApp.IsOn = Opt("AppHeat") != 0;
            byApp.IsEnabled = allowed || byApp.IsOn;
            Refresh();
        };
        var caption = Col(2);
        caption.Children.Add(Text(Loc.T("按应用记录键位"),14,true));
        if (!allowed) caption.Children.Add(explanation);
        body.Children.Add(Pair(caption,byApp));

        var candidates = apps.Where(a => a.Keys > 0 && a.Product != SoftwareCatalog.Unknown)
            .OrderByDescending(a => a.Keys).ToList();
        var view = new Border { Child = global };
        if (candidates.Count > 0 && (byApp.IsOn || HasAppKeys()))
        {
            var labels = candidates.Select(a => a.Product.Title).Prepend(Loc.T("全部应用")).ToArray();
            var picker = new ComboBox { ItemsSource = labels, MinWidth = 0, MaxWidth = 310,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                SelectedIndex = candidates.FindIndex(a => a.Product.Key == heatSelection) + 1 };
            AutomationProperties.SetName(picker,Loc.T("查看应用热力图"));
            DateTime first = start, until = end;
            void Select()
            {
                int i = picker.SelectedIndex;
                if (i < 0 || i > candidates.Count) return;
                var app = i > 0 ? candidates[i-1] : null;
                heatSelection = app?.Product.Key;
                view.Child = app == null ? global : AppKeysView(app,first,until);
            }
            if (picker.SelectedIndex > 0) Select();
            picker.SelectionChanged += (_,_) => Select();
            body.Children.Add(Leading(Text(Loc.T("查看范围"),13,false,Sub),picker));
        }
        body.Children.Add(view);
    }
    bool HasAppKeys()
    {
        try
        {
            using var q = db.CreateCommand();
            q.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='app_keys'";
            if (q.ExecuteScalar() == null) return false;
            q.CommandText = "SELECT 1 FROM app_keys WHERE day >= $from AND day < $until LIMIT 1";
            q.Parameters.AddWithValue("$from",HeatmapData.Day(start));
            q.Parameters.AddWithValue("$until",HeatmapData.Day(end));
            return q.ExecuteScalar() != null;
        }
        catch (SqliteException) { return false; }
    }
}
