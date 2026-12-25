using Microsoft.Data.Sqlite;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    // Run only from the isolated --test --feature-test scenario.
    async Task CheckAppKeys()
    {
        if (!test || core != 0 || System.IO.Path.GetFileName(dir) != "testdata") throw new Exception("Test isolation");
        using var writer = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = System.IO.Path.Combine(dir,"activity.db"), Pooling = false, Mode = SqliteOpenMode.ReadWrite }.ToString());
        writer.Open();
        using var q = writer.CreateCommand();
        string first = HeatmapData.Day(start), until = HeatmapData.Day(end);
        q.CommandText = """
            SELECT count(*) FROM app_key_source WHERE id IN (-31,-32,-33)
            """;
        if (Convert.ToInt64(q.ExecuteScalar()) != 0) throw new Exception("App heat fixture occupied");
        q.CommandText = """
            BEGIN;
            INSERT INTO app_key_source(id,app,path) VALUES
            (-31,'Code.exe','C:\Sample\Code.exe'),(-32,'CodeHelper.exe',''),(-33,'Code.exe','C:\Other\Code.exe');
            INSERT INTO app_keys VALUES ($day,-33,65,99999),($until,-31,65,99999),($day,-32,65,201);
            COMMIT;
            """;
        q.Parameters.AddWithValue("$day",first);
        q.Parameters.AddWithValue("$until",until);
        q.ExecuteNonQuery();
        var old = ledger;
        int heat = Opt("Heat"), appHeat = Opt("AppHeat");
        try
        {
            var program = catalog.Identify("Code.exe",null);
            var sample = new SoftwareUse(program) { Ms = 5205000, Clicks = 862, Entries = 54, Longest = 2180000 };
            long born = start.AddHours(9).ToFileTime();
            sample.Members.Add(new(new("Code.exe",314,born,program,@"C:\Sample\Code.exe")) { Ms=4205000, Clicks=762, Entries=40 });
            sample.Members.Add(new(new("Code.exe",983,born+5010000000L,program,@"C:\sample\CODE.EXE")) { Ms=800000, Clicks=90, Entries=12 });
            sample.Members.Add(new(new("CodeHelper.exe",1201,born+5710000000L,program)) { Ms=200000, Clicks=10, Entries=2, Keys=201 });
            q.CommandText = "INSERT INTO app_keys VALUES ($day,-31,$v,$n)";
            var key = q.Parameters.Add("$v",SqliteType.Integer);
            var count = q.Parameters.Add("$n",SqliteType.Integer);
            foreach (int k in "ABCDEFGHIJKLMNOPQRSTUVWXYZ1234567890".Select(c=>(int)c).Concat(new[]{8,9,13,16,17,32,37,38,39,40,186,188,190,191,219,221}))
            {
                int n = k switch { 32=>691,8=>405,13=>316,17=>287, 69=>372, 65=>91, _ => 15 + k*53%226 };
                key.Value = k; count.Value = n; q.ExecuteNonQuery();
                sample.Members[0].Keys += n;
            }
            sample.Keys = sample.Members.Sum(x=>x.Keys);
            var result = ReadAppKeys(db,sample,first,until,default);
            if (result.Total != sample.Keys || result[65] != 292 || result[32] != 691)
                throw new Exception("Alias, path, duplicate PID, or exclusive day boundary");
            Save("Heat",1);
            Save("AppHeat",0);
            Save("Theme",1);
            Go(2); await AwaitPage();
            var switcher = Elements<ToggleSwitch>(content).Single(t=>AutomationProperties.GetName(t)=="按应用记录键位");
            if (!switcher.IsEnabled || switcher.IsOn) throw new Exception("App heat initial state");
            switcher.IsOn = true;
            await AwaitPage();
            if (Opt("AppHeat") != 1) throw new Exception("App heat setting");
            ledger = new SoftwareLedger { Ms=10600000 };
            ledger.Apps.Add(sample);
            var testPanel = Col();
            var all = Text("全部应用");
            AddAppHeatPicker(testPanel, all, true, true);
            content.Children.Add(testPanel);
            try
            {
                await Task.Delay(160);
                var picker = Elements<ComboBox>(testPanel).Single();
                picker.SelectedIndex=1;
                for (int i=0; i<40 && !Elements<TextBlock>(testPanel).Any(t=>t.Text==$"{sample.Keys:N0} 次"); i++)
                    await Task.Delay(75);
                if (!Elements<TextBlock>(testPanel).Any(t=>t.Text==$"{sample.Keys:N0} 次"))
                    throw new Exception("Heatmap picker total");
                picker.SelectedIndex=0;
                if (heatSelection != null || all.Parent == null) throw new Exception("Restore global heatmap");
            }
            finally { content.Children.Remove(testPanel); }
            int[] seconds = [38,53,20,57,16,23,48,51,59,60,40,13,45,30,47];
            for (int i=0;i<seconds.Length;i++)
                sample.RecentMinutes.Enqueue(new MinuteUse(From+(14*60+i)*60,seconds[i]*1000,sample.Members[0]));
            await ShowDetails(sample, "app-heat");
            await ShowDetails(sample, "app-members");
        }
        finally
        {
            ledger = old;
            Save("Heat",heat); Save("AppHeat",appHeat);
            q.CommandText = """
                BEGIN;
                DELETE FROM app_keys WHERE source_id IN (-31,-32,-33);
                DELETE FROM app_key_source WHERE id IN (-31,-32,-33);
                COMMIT;
                """;
            q.ExecuteNonQuery();
        }
    }
}
