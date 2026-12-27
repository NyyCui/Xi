#pragma once
#include "language.h"
// The monitor owns SQLite and all counters on its UI thread. No additional
// polling, timers or process enumeration for reminders.
void notify(const wchar_t *);
namespace Activity
{
struct Rule
{
    W id, title;
    vector<W> images;
    U threshold = 0, used = 0;
    int sent = 0;
};
inline vector<Rule> rules;
inline int highThreshold = 90;
inline bool highNotice;
inline U since, last, checked;
inline bool logged;
inline void interrupt()
{
    since = 0;
    logged = false;
}
inline W decode(const W &hex)
{
    if (hex.empty() || hex.size() % 2 || hex.size() > 4096)
        return {};
    string bytes;
    for (size_t i = 0; i < hex.size(); i += 2)
    {
        auto digit = [](wchar_t c) {
            return c >= L'0' && c <= L'9' ? c - L'0' : c >= L'A' && c <= L'F' ? c - L'A' + 10 : -1;
        };
        int a = digit(hex[i]), b = digit(hex[i + 1]);
        if (a < 0 || b < 0 || !(a | b))
            return {};
        bytes += char(a * 16 + b);
    }
    W value(bytes.size(), 0);
    int n = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, bytes.data(), int(bytes.size()), value.data(),
                                int(value.size()));
    value.resize(n);
    return value;
}
inline void configure()
{
    int threshold = clamp(opt(L"HighCpu", 90), 50, 100);
    if (threshold != highThreshold || paused)
        since = 0;
    highThreshold = threshold;
    highNotice = opt(L"HighCpuNotice") != 0;
    rules.clear();
    checked = 0;
    if (!cfg.apps || testing || paused)
        return;
    vector<wchar_t> entries(2048);
    for (;;)
    {
        DWORD n = GetPrivateProfileSectionW(L"DailyLimits", entries.data(), DWORD(entries.size()), ini.c_str());
        if (n < entries.size() - 2)
            break;
        if (entries.size() >= 1048576)
            return;
        entries.resize(entries.size() * 2);
    }
    for (auto p = entries.data(); *p; p += wcslen(p) + 1)
    {
        W line(p);
        if (line.size() < 70 || line[64] != L'=' || line.find_first_not_of(L"0123456789ABCDEF") != 64)
            continue;
        Rule rule;
        rule.id = L"Day_" + line.substr(0, 64);
        rule.sent = opt(rule.id.c_str());
        wchar_t *end = nullptr;
        long minutes = wcstol(p + 65, &end, 10);
        if (*end != L'|' || minutes < 1 || minutes > 1440)
            continue;
        rule.threshold = U(minutes) * 60000;
        size_t pos = end + 1 - p, sep = line.find(L'|', pos);
        rule.title = decode(line.substr(pos, sep - pos));
        while (sep != W::npos)
        {
            pos = sep + 1;
            sep = line.find(L'|', pos);
            W name = decode(line.substr(pos, sep - pos));
            if (!name.empty())
                rule.images.push_back(name);
        }
        if (!rule.title.empty() && !rule.images.empty())
            rules.push_back(move(rule));
    }
}
inline void check()
{
    if (!db || rules.empty() || paused || !cfg.apps || quitting)
        return;
    const U now = GetTickCount64();
    if (checked && now - checked < 15000)
        return;
    checked = now;
    bool pending = false;
    for (auto &r : rules)
    {
        r.used = 0;
        if (r.sent != day)
            pending = true;
    }
    if (!pending)
        return;
    sqlite3_stmt *s = nullptr;
    // winsqlite3 may be built without the localtime/utc modifiers.
    // Compute both civil midnights separately to allow 23/25-hour days.
    time_t currentTime = time(nullptr);
    tm local{};
    if (localtime_s(&local, &currentTime))
        return;
    local.tm_hour = local.tm_min = local.tm_sec = 0;
    local.tm_isdst = -1;
    const auto begin = mktime(&local);
    ++local.tm_mday;
    local.tm_isdst = -1;
    const auto end = mktime(&local);
    if (begin < 0 || end <= begin)
        return;
    const char *query = "SELECT u.app,sum(u.ms),p.path FROM usage u LEFT JOIN process_image p ON u.image_id=p.id "
                        "WHERE u.t>=? AND u.t<? AND u.ms>0 GROUP BY u.app,p.path";
    if (sqlite3_prepare_v2(db, query, -1, &s, nullptr) != SQLITE_OK)
        return;
    sqlite3_bind_int64(s, 1, begin);
    sqlite3_bind_int64(s, 2, end);
    int rc;
    while ((rc = sqlite3_step(s)) == SQLITE_ROW)
    {
        auto name = static_cast<const wchar_t *>(sqlite3_column_text16(s, 0));
        if (!name)
            continue;
        auto path = static_cast<const wchar_t *>(sqlite3_column_text16(s, 2));
        for (auto &r : rules)
            if (r.sent != day && any_of(r.images.begin(), r.images.end(), [&](const W &exe) {
                    auto slash = exe.find_last_of(L"\\/");
                    bool qualified = slash != W::npos;
                    const wchar_t *actual = qualified && path ? path : name;
                    const wchar_t *wanted = qualified && !path ? exe.c_str() + slash + 1 : exe.c_str();
                    return CompareStringOrdinal(actual, -1, wanted, -1, TRUE) == CSTR_EQUAL;
                }))
                r.used += sqlite3_column_int64(s, 1);
    }
    sqlite3_finalize(s);
    if (rc != SQLITE_DONE)
        return;
    for (auto &r : rules)
        if (r.sent != day && r.used >= r.threshold)
        {
            r.sent = day;
            save(r.id.c_str(), day);
            wchar_t message[160];
            swprintf_s(message, XiText::dailyLimit(), r.title.substr(0, 60).c_str(), static_cast<U>(r.used / 60000));
            notify(message);
        }
}
} // namespace Activity
inline void extrasConfigure()
{
    Activity::configure();
}
inline void extrasFlush()
{
    Activity::check();
}
inline void extrasTick()
{
    using namespace Activity;
    U now = GetTickCount64();
    // A suspend or a break in sampling cannot count as sustained load.
    if (now - last > 20000 || perf.cpu < highThreshold || paused)
        interrupt();
    last = now;
    if (perf.cpu < highThreshold || paused)
        return;
    if (!since)
    {
        since = now;
        logged = false;
    }
    if (!logged && now - since >= 180000)
    {
        logged = true;
        wchar_t label[100];
        swprintf_s(label, XiText::cpuAlert.zh, highThreshold);
        event(label);
        if (highNotice)
        {
            if (XiText::english)
                swprintf_s(label, XiText::cpuAlert.en, highThreshold);
            notify(label);
        }
    }
}
