#pragma once
#include <memory>

// All state lives on Xi's monitor thread. A rolling counter baseline contains no
// names or file paths. Resolve identities only for rows selected for storage.
namespace replay
{
struct Counter
{
    U born, cpu, rd = 0, wr = 0;
};
struct Frame
{
    U tick = 0, clock = 0, fileTime = 0;
    map<DWORD, Counter> counters;
};
Frame previous;
U lastWrite, lastRoutine, retryAfter;

void reset()
{
    previous = {};
    lastWrite = lastRoutine = retryAfter = 0;
}

struct Plan
{
    bool read, routine;
    int reason;
};
Plan schedule(U now, int cpu, int ram)
{
    int reason = (cpu >= 80 ? 1 : 0) | (ram >= 85 ? 2 : 0);
    if (now < retryAfter)
        return {};
    if (!previous.tick || now - previous.tick > 45000)
        return {true, false, 0};
    bool routine = !lastRoutine || now - lastRoutine >= 300000;
    bool high = reason && (!lastWrite || now - lastWrite >= (cfg.low ? 30000ULL : 15000ULL));
    return {routine || high || now - previous.tick >= (cfg.low ? 20000ULL : 10000ULL), routine, high ? reason : 0};
}

int share(const Frame &before, DWORD pid, Counter current, U capacity)
{
    auto it = before.counters.find(pid);
    if (!capacity || !current.born)
        return 0;
    U delta = current.cpu;
    if (it != before.counters.end() && it->second.born == current.born)
    {
        if (it->second.cpu > current.cpu)
            return 0;
        delta -= it->second.cpu;
    }
    else if (current.born < before.fileTime)
        return 0; // no matching baseline and not newly launched
    return int(min(10000., double(delta) * 10000. / capacity + .5));
}

// SystemProcessInformation lists all PIDs, their start/user/kernel times
// and working sets in one call. Bound the transient buffer even on hosts
// with unusually many threads. Back off on API failure.
bool read(Frame &frame, SnapshotMap *groups)
{
    static auto query = reinterpret_cast<decltype(&NtQuerySystemInformation)>(
        GetProcAddress(GetModuleHandleW(L"ntdll.dll"), "NtQuerySystemInformation"));
    if (!query)
        return false;
    static ULONG hint = 512 * 1024;
    constexpr ULONG maxSize = 8 * 1024 * 1024;
    ULONG used = 0;
    unique_ptr<BYTE[]> bytes;
    for (int attempt = 0; attempt < 3; ++attempt)
    {
        bytes.reset(new (nothrow) BYTE[hint]);
        if (!bytes)
            return false;
        NTSTATUS status = query(SystemProcessInformation, bytes.get(), hint, &used);
        if (status >= 0 && used <= hint)
            break;
        if (ULONG(status) != 0xc0000004UL || used > maxSize || attempt == 2)
            return false;
        bytes.reset();
        hint = min(maxSize, max(hint + 65536, used + 65536));
    }

    FILETIME wall{};
    GetSystemTimeAsFileTime(&wall);
    frame.fileTime = fileTicks(wall);
    if (!QueryUnbiasedInterruptTime(&frame.clock))
        return false;
    U duration = frame.clock - previous.clock;
    U capacity = duration * GetActiveProcessorCount(ALL_PROCESSOR_GROUPS);
    if (groups && (!capacity || duration < 1000000 || duration > 450000000))
        return false;

    DWORD foreground = 0;
    if (groups)
        GetWindowThreadProcessId(GetForegroundWindow(), &foreground);
    for (ULONG off = 0;;)
    {
        if (used - off < sizeof(SYSTEM_PROCESS_INFORMATION))
            return false;
        auto &row = *reinterpret_cast<const SYSTEM_PROCESS_INFORMATION *>(bytes.get() + off);
        DWORD pid = HandleToULong(row.UniqueProcessId);
        if (pid)
        {
            // Windows x64 stores these three 100ns FILETIME counters immediately
            // before ImageName, inside the SDK's opaque Reserved1 prefix.
            static_assert(offsetof(SYSTEM_PROCESS_INFORMATION, ImageName) == 56);
            U times[3];
            memcpy(times, row.Reserved1 + 24, sizeof(times));
            // x64 IO_COUNTERS at the tail of SYSTEM_PROCESS_INFORMATION.
            static_assert(offsetof(SYSTEM_PROCESS_INFORMATION, Reserved7) == 208);
            IO_COUNTERS transfers{};
            static_assert(sizeof(transfers) == sizeof(row.Reserved7));
            memcpy(&transfers, row.Reserved7, sizeof(transfers));
            Counter counter{times[0], times[1] + times[2], transfers.ReadTransferCount, transfers.WriteTransferCount};
            if (counter.born && counter.born <= frame.fileTime)
            {
                frame.counters.emplace(pid, counter);
                const auto &name = row.ImageName;
                auto offset = uintptr_t(name.Buffer) - uintptr_t(bytes.get());
                if (groups && name.Length > 0 && !(name.Length % sizeof(wchar_t)) && offset < used &&
                    name.Length <= used - offset)
                {
                    Snapshot item{};
                    item.image = {W(name.Buffer, name.Length / sizeof(wchar_t)), pid, counter.born};
                    item.ram = row.WorkingSetSize;
                    item.cpu = counter.cpu / 10000;
                    item.read = counter.rd;
                    item.write = counter.wr;
                    auto before = previous.counters.find(pid);
                    if (before != previous.counters.end() && before->second.born == counter.born)
                    {
                        item.rdDelta = counter.rd - min(counter.rd, before->second.rd);
                        item.wrDelta = counter.wr - min(counter.wr, before->second.wr);
                    }
                    else if (counter.born >= previous.fileTime)
                    {
                        item.rdDelta = counter.rd;
                        item.wrDelta = counter.wr;
                    }
                    item.share = share(previous, pid, counter, capacity);
                    item.foreground = pid == foreground;
                    auto &group = (*groups)[item.image.name];
                    group.append(move(item));
                }
            }
        }
        if (!row.NextEntryOffset)
            break;
        if (row.NextEntryOffset > used - off || row.NextEntryOffset < sizeof(row) ||
            row.NextEntryOffset % alignof(SYSTEM_PROCESS_INFORMATION))
            return false;
        off += row.NextEntryOffset;
    }
    // Reject an unexpected counter layout instead of reporting invalid CPU totals.
    static const U ownBirth = []() -> U {
        FILETIME born{}, end{}, kernel{}, user{};
        return GetProcessTimes(GetCurrentProcess(), &born, &end, &kernel, &user) ? fileTicks(born) : 0;
    }();
    auto self = frame.counters.find(GetCurrentProcessId());
    return self != frame.counters.end() && self->second.born == ownBirth;
}

void enrich(Snapshot &item)
{
    sensors::Handle process{OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, item.image.pid)};
    FILETIME born, end, kernel, user;
    if (!process || !GetProcessTimes(process.h, &born, &end, &kernel, &user) || fileTicks(born) != item.image.born)
        return;
    item.image.path = executablePath(process.h);

}

// Preserve the full working set and CPU totals for browser-style applications
// while bounding storage to eight individual PIDs and one remainder per name.
vector<Snapshot> selectRows(SnapshotMap &groups, bool resolve = true)
{
    vector<SnapshotGroup *> ranked;
    for (auto &[name, group] : groups)
        ranked.push_back(&group);
    auto top = [&](size_t limit, auto key) {
        size_t n = min(limit, ranked.size());
        partial_sort(ranked.begin(), ranked.begin() + n, ranked.end(),
                     [&](auto a, auto b) { return key(*a) > key(*b); });
        return n;
    };
    vector<Snapshot> rows;
    auto append = [&](SnapshotGroup &group) {
        auto &items = group.instances;
        const size_t n = min<size_t>(8, items.size());
        partial_sort(items.begin(), items.begin() + n, items.end(), [](const Snapshot &a, const Snapshot &b) {
            return tie(a.foreground, a.share, a.ram) > tie(b.foreground, b.share, b.ram);
        });
        Snapshot extra{{items.front().image.name}};
        for (size_t i = 0; i < items.size(); ++i)
        {
            auto &item = items[i];
            if (resolve && i < n)
                enrich(item);
            if (i < n)
                rows.push_back(item);
            else
            {
                extra.share += item.share;
                extra.ram += item.ram;
                extra.cpu += item.cpu;
                extra.read += item.read;
                extra.write += item.write;
                extra.rdDelta += item.rdDelta;
                extra.wrDelta += item.wrDelta;
            }
        }
        if (items.size() > n)
            rows.push_back(move(extra));
    };
    vector<SnapshotGroup *> selected;
    auto include = [&](size_t limit, auto key) {
        const size_t n = top(limit, key);
        for (size_t i = 0; i < n; ++i)
            if (key(*ranked[i]) && find(selected.begin(), selected.end(), ranked[i]) == selected.end())
                selected.push_back(ranked[i]);
    };
    include(10, [](auto &g) { return g.ram; });
    include(5, [](auto &g) { return g.share; });
    include(5, [](auto &g) { return g.rdDelta; });
    include(5, [](auto &g) { return g.wrDelta; });
    for (auto *group : selected)
        append(*group);
    return rows;
}

// Evict whole captures, not individual processes. Age-based cleanup runs
// in small batches, including on the first sample after a long hiatus.
bool trim(time_t stamp, int limit = 500000)
{
    sqlite3_stmt *st = nullptr;
    auto run = [&](const char *statement, sqlite3_int64 arg) {
        bool ok = sqlite3_prepare_v2(db, statement, -1, &st, nullptr) == SQLITE_OK &&
                  sqlite3_bind_int64(st, 1, arg) == SQLITE_OK && sqlite3_step(st) == SQLITE_DONE;
        sqlite3_finalize(st);
        return ok;
    };
    return run("DELETE FROM replay WHERE t IN (SELECT t FROM replay WHERE t < ? ORDER BY t LIMIT 256)",
               stamp - 30 * 86400) &&
           run("DELETE FROM replay WHERE t IN (SELECT t FROM replay WHERE rowid <= "
               "(SELECT max(rowid) FROM replay) - ? LIMIT 256)", limit);
}

bool saveRows(const vector<Snapshot> &rows, time_t stamp, U span, int reason)
{
    if (rows.empty() || !sql("BEGIN IMMEDIATE"))
        return false;
    sqlite3_stmt *st = nullptr;
    bool ok = sqlite3_prepare_v2(db, "DELETE FROM replay WHERE t=?", -1, &st, nullptr) == SQLITE_OK &&
              sqlite3_bind_int64(st, 1, stamp) == SQLITE_OK && sqlite3_step(st) == SQLITE_DONE;
    sqlite3_finalize(st);
    st = nullptr;
    ok = ok && sqlite3_prepare_v2(db, "INSERT INTO replay(t,span_ms,app,pid,cpu,ram,fg,path,reason,cpu_ms,rd,wr,rd_delta,wr_delta)"
                                     " VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?)", -1, &st, nullptr) == SQLITE_OK;
    for (auto &item : rows)
    {
        if (!ok)
            break;
        auto &image = item.image;
        sqlite3_reset(st);
        ok = sqlite3_bind_int64(st, 1, stamp) == SQLITE_OK && sqlite3_bind_int64(st, 2, span) == SQLITE_OK &&
             sqlite3_bind_text16(st, 3, image.name.c_str(), -1, SQLITE_STATIC) == SQLITE_OK &&
             sqlite3_bind_int64(st, 4, image.pid) == SQLITE_OK && sqlite3_bind_int(st, 5, item.share) == SQLITE_OK &&
             sqlite3_bind_int64(st, 6, item.ram) == SQLITE_OK && sqlite3_bind_int(st, 7, item.foreground) == SQLITE_OK &&
             (image.path.empty() || image.path.size() > 1024
                  ? sqlite3_bind_null(st, 8)
                  : sqlite3_bind_text16(st, 8, image.path.c_str(), -1, SQLITE_STATIC)) == SQLITE_OK &&
             sqlite3_bind_int(st, 9, reason) == SQLITE_OK && sqlite3_bind_int64(st, 10, item.cpu) == SQLITE_OK &&
             sqlite3_bind_int64(st, 11, item.read) == SQLITE_OK && sqlite3_bind_int64(st, 12, item.write) == SQLITE_OK &&
             sqlite3_bind_int64(st, 13, item.rdDelta) == SQLITE_OK && sqlite3_bind_int64(st, 14, item.wrDelta) == SQLITE_OK &&
             sqlite3_step(st) == SQLITE_DONE;
    }
    sqlite3_finalize(st);
    if (ok && trim(stamp) && sql("COMMIT"))
        return true;
    sql("ROLLBACK");
    return false;
}

void sample(U now, int cpu, int ram)
{
    if (testing || !db || inactive() || !cfg.apps || !cfg.replayEnabled)
        return;
    auto plan = schedule(now, cpu, ram);
    if (!plan.read)
        return;

    SnapshotMap groups;
    Frame frame;
    frame.tick = now;
    bool write = plan.reason || plan.routine;
    if (!read(frame, write ? &groups : nullptr))
    {
        if (!retryAfter)
            event(L"性能回溯暂时无法读取进程");
        previous = {};
        retryAfter = now + 30000;
        return;
    }
    if (write)
    {
        const auto stamp = time_t((frame.fileTime - 116444736000000000ULL) / 10000000);
        const U span = (frame.clock - previous.clock + 5000) / 10000;
        auto rows = selectRows(groups);
        if (plan.reason)
            lastWrite = now;
        if (!saveRows(rows, stamp, span, plan.reason))
        {
            if (!retryAfter)
                event(L"性能回溯暂时无法写入");
            retryAfter = now + 30000;
        }
        else
            retryAfter = 0;
        if (plan.routine)
            lastRoutine = now;
    }
    previous = move(frame);
}
} // namespace replay
