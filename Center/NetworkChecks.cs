using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Xi;

public partial class App
{
    // Run only inside the isolated feature suite. No network or adapter query.
    async Task CheckNetworkPlan()
    {
        if (!test || core!=0 || page!=5 || Path.GetFileName(dir)!="testdata")
            throw new InvalidOperationException("Run on the isolated Network page");
        static void Require(bool ok,string message)
        {
            if (!ok) throw new Exception("Network: " + message);
        }
        var rows = TrafficReport.Group((Transfer[])[
            new("chrome.exe", null, 620_000_000, 86_000_000),
            new("Weixin.exe", null, 13_300_000, 299_000_000),
            new("WeChatAppEx.exe",null, 25_000_000, 3_000_000),
            new("explorer.exe", null, 152_000_000, 1_000_000),
            new("system",null, 62_000_000, 43_100_000),
        ],catalog);
        Require(TrafficRanking(rows,2)[0].Up == 302_000_000 && TrafficRanking(rows,1)[0].Down == 620_000_000 &&
            TrafficRanking(rows,0)[0].Total == 706_000_000, "sort and group");
        var date = new DateTime(2024,2,29);
        var days = new Dictionary<DateTime,DailyBucket>
        {
            [date.AddDays(-29)]=new(){ Value=256 }, [date.AddDays(-28)]=new(){ Value=10 },
            [date]=new(){ Value=30 }, [date.AddDays(1)]=new(){ Value=128 }
        };
        Require(MonthTraffic(days,date)==(true,40m) && MonthTraffic(days,date.AddMonths(2))==(false,0m),"month budget");
        Require(NetworkSpan(date,0,23).Until == date.AddDays(1) &&
            NetworkSpan(new DateTime(2024,1,1),3,1).Until == date.AddDays(1),"calendar drill");
        var demo = new MetricSummary { Link=[20_000_000L,1_020_000_000,204_000_000,12_000_000,4_000_000] };
        long[] rx = [61,208,393,28,81,135,43], tx = [25,19,52,16,72,23,68];
        int offset = period == 0 ? 9 : 0;
        for (int i = 0; i < rx.Length; ++i)
        {
            demo.Samples[offset+i]=1;
            demo.Chart[offset+i,5]=rx[i]*1_000_000;
            demo.Chart[offset+i,6]=tx[i]*1_000_000;
        }
        demo.Count=rx.Length;
        demo.Totals[3]=rx.Sum()*1_000_000;
        demo.Totals[4]=tx.Sum()*1_000_000;
        demo.Totals[10]=20_000_000;
        var slots=NetworkSlots(demo,BinCount);
        Require(BusiestTransfer(slots)==offset+2 && slots.Sum(s=>s.Total)==demo.Totals[3]+demo.Totals[4] &&
            BusiestTransfer([new(0,0,false)])==-1 && BusiestTransfer([new(0,0,true)])==0, "trend consistency");
        var status=new NetworkStatus("Wi-Fi",4,[new("Wi-Fi",866000000,0,900000000,142500000)]);
        var previous = (networkTab, trafficOrder, selectedNetworkSlot, perf, content);
        try
        {
            perf=demo;
            selectedNetworkSlot=null;
            for (int i=0;i<3;i++)
            {
                NewPanel();
                Dates();
                networkTab=i;
                Network(rows,status);
                ScrollTo(0);
                await Task.Delay(130);
                if (i == 1)
                {
                    string sort = Loc.English ? "Sort app usage" : "应用流量排序";
                    var order=Elements<ComboBox>(content).Single(x=>AutomationProperties.GetName(x)==sort);
                    order.SelectedIndex=2;
                    Require(trafficOrder==2,"sort selector");
                    order.SelectedIndex=0;
                }
                Require(scroll.ScrollableWidth<=1,"horizontal overflow");
                await Capture(new[]{"network-trend","network-apps","network-tools"}[i]);
            }
        }
        finally
        {
            (networkTab,trafficOrder,selectedNetworkSlot,perf,content)=previous;
            scroll.Content=content;
        }
    }
}
