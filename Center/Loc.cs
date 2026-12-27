using System.Globalization;
using System.Runtime.InteropServices;

namespace Xi;

// Only translate presentation values. Database identifiers and user-defined
// labels stay in their original form, regardless of the current language.
internal static partial class Loc
{
    [DllImport("kernel32.dll")]
    static extern ushort GetUserDefaultUILanguage();

    static volatile bool english;
    internal static bool English => english;
    internal static CultureInfo Culture => CultureInfo.GetCultureInfo(English ? "en-US" : "zh-CN");
    internal static int Option(int value) => value is 1 or 2 ? value : 0;
    internal static bool IsEnglish(int option, ushort systemLanguage) => option switch
    {
        1 => false,
        2 => true,
        _ => (systemLanguage & 0x3ff) != 4
    };

    internal static void Set(int option) => english = IsEnglish(option, GetUserDefaultUILanguage());

    // The English table is allocated once, and only if English is requested.
    static class EnglishStrings
    {
        internal static readonly Dictionary<string, string> Values = Build();
        static Dictionary<string, string> Build()
        {
            var values = new Dictionary<string, string>(960, StringComparer.Ordinal);
            AddReports(values);
            AddStrings(values);
            return values;
        }
    }

    internal static string T(string key) =>
        English && EnglishStrings.Values.TryGetValue(key, out var value) ? value : key;

    internal static string Count(long n, string singular, string plural) =>
        $"{n:N0} {(n == 1 ? singular : plural)}";

    internal static string Event(string name)
    {
        if (!English) return name;
        const string busy = "持续高负载 · CPU ≥ ";
        if (name.StartsWith(busy, StringComparison.Ordinal))
            return "Sustained load · CPU ≥ " + name[busy.Length..].Replace(" 达 3 分钟", " for 3 min");
        if (name.StartsWith("高温提醒", StringComparison.Ordinal))
            return name.Replace("高温提醒", "High temperature").Replace("磁盘", "Disk")
                .Replace("，已达到设置的 ", " · Threshold ").Replace("。", "");
        return T(name);
    }
}
