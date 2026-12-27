using System.Globalization;

namespace Xi;

// Only the existing per-day aggregate table is read. The overall keyboard
// count in usage never supplies missing key data.
internal sealed class HeatmapData
{
    internal const string Query = "SELECT v,sum(n) FROM keys WHERE day>=$p0 AND day<$p1 GROUP BY v";
    internal static string Day(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    internal static readonly string[][] Rows =
    [
        Letters("1234567890"), Letters("QWERTYUIOP"), Letters("ASDFGHJKL"), Letters("ZXCVBNM"),
        ["Ctrl", "Shift", "Alt", "空格", "回车", "退格"],
        ["方向键", "功能键", "小键盘", "其他"]
    ];
    static string[] Letters(string row) => row.Select(c => c.ToString()).ToArray();
    internal readonly record struct Cap(string Name, int Code, double Units = 1)
    {
        internal string Label => !Loc.English ? Name : Code is >= 96 and <= 105 ? $"Num {Code-96}" : Loc.T(Name);
    }
    static IEnumerable<Cap> Keys(string letters) => letters.Select(c => new Cap(c.ToString(), c));
    internal static readonly Cap[][] Layout =
    [
        [new("Esc", 27, 1.5), ..Enumerable.Range(1, 12).Select(n => new Cap($"F{n}", 111 + n)), new("截图", 44, 1.5)],
        [new("~", 192), ..Keys("1234567890"), new("-", 189), new("=", 187), new("退格", 8, 2)],
        [new("Tab", 9, 1.5), ..Keys("QWERTYUIOP"), new("[", 219), new("]", 221), new("\\", 220, 1.5)],
        [new("大写", 20, 1.8), ..Keys("ASDFGHJKL"), new(";", 186), new("'", 222), new("回车", 13, 2.2)],
        [new("Shift", 16, 2.2), ..Keys("ZXCVBNM"), new(",", 188), new(".", 190), new("/", 191),
            new("↑", 38), new("Del", 46, 1.8)],
        [new("Ctrl", 17, 1.5), new("Win", 91, 1.5), new("Alt", 18, 1.5), new("空格", 32, 6),
            new("菜单", 93, 1.5), new("←", 37), new("↓", 40), new("→", 39)]
    ];
    internal static readonly Cap[][] Auxiliary =
    [
        [new("Ins", 45), new("Home", 36, 1.3), new("End", 35), new("PgUp", 33, 1.3), new("PgDn", 34, 1.3),
            new("ScrLk", 145, 1.3), new("Pause", 19, 1.3), new("Num", 144, 1.4), new("/", 111), new("×", 106),
            new("−", 109), new("+", 107), new(".", 110)],
        [..Enumerable.Range(0, 10).Select(n => new Cap($"小 {n}", 96 + n)), new("其他", 0, 1.5)]
    ];
    readonly long[] detail = new long[256];
    public long this[int code] => detail[code];
    public long MaxKey { get; private set; }
    static readonly bool[] Mapped = Codes();
    static bool[] Codes()
    {
        var mapped = new bool[256];
        foreach (var row in Layout.Concat(Auxiliary))
            foreach (var key in row) mapped[key.Code] = true;
        return mapped;
    }

    readonly Dictionary<string, long> counts = new(StringComparer.Ordinal);
    public long Total { get; private set; }
    public long Peak { get; private set; }
    public long this[string label] => counts.GetValueOrDefault(label);
    public void Add(int code, long count)
    {
        if (count <= 0) return;
        // Some keyboards report a generic modifier while others report sides.
        // Aggregate once for these shared caps, never infer a missing side.
        int vk = code switch
        {
            160 or 161 => 16, 162 or 163 => 17, 164 or 165 => 18, 92 => 91,
            _ => (uint)code < 256 && Mapped[code] ? code : 0
        };
        detail[vk] += count;
        MaxKey = Math.Max(MaxKey, detail[vk]);

        // Preserve the compact daily overview groups separately.
        string label = code switch
        {
            >= '0' and <= '9' or >= 'A' and <= 'Z' => ((char)code).ToString(),
            0x08 => "退格",
            0x0D => "回车",
            0x10 or 0xA0 or 0xA1 => "Shift",
            0x11 or 0xA2 or 0xA3 => "Ctrl",
            0x12 or 0xA4 or 0xA5 => "Alt",
            0x20 => "空格",
            >= 0x25 and <= 0x28 => "方向键",
            >= 0x60 and <= 0x6F => "小键盘",
            >= 0x70 and <= 0x87 => "功能键",
            _ => "其他"
        };
        counts[label] = this[label] + count;
        Total += count;
        Peak = Math.Max(Peak, counts[label]);
    }

    internal string Status(bool keyboard, bool enabled, bool past)
    {
        if (!keyboard) return Total == 0 ? Loc.T("键盘次数已关闭，热力图暂停记录") : Loc.T("键盘次数已关闭，仅显示已有记录");
        if (!enabled) return Total == 0 ? Loc.T("按键热力图未开启") : Loc.T("热力图已关闭，仅显示已有记录");
        if (Total > 0) return (Loc.English ? Loc.Count(Total,"keystroke","keystrokes") : $"本期已记录 {Total:N0} 次");
        return past ? Loc.T("所选时段没有键位记录") : Loc.T("热力图已开启，等待新的按键");
    }
}
