using Microsoft.Data.Sqlite;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    async Task CheckTimePlan()
    {
        if (!test || core != 0) throw new InvalidOperationException("Test mode required");
        var saved = (day, period, focusOnly, timeApp);
        void Require(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException("Time dashboard: " + reason);
        }
        try
        {
            period = 0; day = DateTime.Today;
            Go(0); await AwaitPage();
            var initial = ledger;
            using var sample = new SqliteConnection("Data Source=:memory:");
            sample.Open();
            using var q = sample.CreateCommand();
            q.CommandText = $"""
                CREATE TABLE usage(t INTEGER,app,ms,k,l,r,mid,wheel,px,entries);
                WITH RECURSIVE x(i) AS (VALUES(0) UNION ALL SELECT i+1 FROM x WHERE i<149)
                INSERT INTO usage SELECT {From}+60*(i+540),
                    CASE WHEN i IN (17,18) OR i>=118 THEN 'Weixin.exe' WHEN i<26 THEN 'Code.exe'
                    WHEN i<56 THEN 'WindowsTerminal.exe' WHEN i<75 THEN 'Code.exe' ELSE 'WINWORD.EXE' END,
                    60000,CASE WHEN i<26 THEN 68 ELSE 14 END,CASE WHEN i>=118 THEN 12 ELSE 5 END,
                    0,0,0,0,CASE WHEN i%4=0 OR i>120 THEN 1 ELSE 0 END FROM x WHERE i<75 OR i>=82;
                """;
            q.ExecuteNonQuery();
            try
            {
                ClearViews();
                ledger = SoftwareLedger.Read(sample, catalog, From, To, default);
                Draw(); await AwaitPage();
                Require(focus == 109 * 60000 && ledger.FocusCount == 2 && ledger.LongestFocus == 73 * 60000, "totals");
                Require(ledger.FocusSessions[0].Excluded == 120000 && ledger.FocusSessions[1].Excluded == 0,
                    "exclude a break only if work resumes");
                Require(DailySpans(null).Sum(x => x.Total) == active, "all minutes preserved");
                var code = apps.Single(a => a.Product.Title == "Visual Studio Code");
                Require(DailySpans(code).Sum(x => x.Total) == code.Ms, "app filter");
                // The regular core fixture has one app. Run the interactive
                // ranking checks against this multi-application day instead.
                await CheckApplicationPlan();
                Go(0); await AwaitPage();
                await Capture("time-overview");
                var focusButton = Elements<Button>(content).First(b => AutomationProperties.GetName(b).StartsWith(focusLabel + "  ·  "));
                var peer = new ButtonAutomationPeer(focusButton);
                ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
                await Task.Delay(170); await AwaitPage();
                Require(page == 4 && focusOnly && timeApp == null && FocusedSpans().Sum(x => x.Total) == focus, "overview link");
                await Capture("time-focus");
                OpenTime(false); await AwaitPage();
                Require(!focusOnly && timeApp == null, "clear focus filter");
                await Capture("time-day");
                ShowUsageTime(code); await AwaitPage();
                Require(!focusOnly && timeApp == code.Product.Key, "software link");
            }
            finally { ledger = initial; ClearViews(); }
            timeApp = null;
            foreach (int range in new[] { 1, 2, 3 })
            {
                period = range;
                Draw(); await AwaitPage();
                Require(ledger.Timeline.Count == 0 && ledger.ActivityDays.Values.Sum(a => a.Ms) == active, "range totals");
                if (range == 1) await Capture("time-week");
            }
            DrillTime(DateTime.Today, 0);
            await AwaitPage();
            Require(period == 0 && page == 4 && day == DateTime.Today, "open day");
        }
        finally
        {
            (day, period, focusOnly, timeApp) = saved;
            ResetLedger();
            Go(3); await AwaitPage();
        }
    }
}
