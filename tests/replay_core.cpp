// In-memory, synthetic tests. --live additionally compares our own clock
// identity and working set with a pair of native bulk reads, without saving them.
#define wWinMain XiUnusedMain
#include "../Core/main.cpp"
#undef wWinMain
#include <stdexcept>

void check(bool value, const char *msg)
{
    if (!value)
        throw runtime_error(msg);
}

sqlite3_int64 scalar(const char *query)
{
    sqlite3_stmt *stmt = nullptr;
    check(sqlite3_prepare_v2(db, query, -1, &stmt, nullptr) == SQLITE_OK, "query prepare");
    check(sqlite3_step(stmt) == SQLITE_ROW, "query step");
    auto result = sqlite3_column_int64(stmt, 0);
    sqlite3_finalize(stmt);
    return result;
}

void timings()
{
    using namespace replay;
    reset();
    check(schedule(1000, 40, 20).read && !schedule(1000, 100, 95).reason, "must prime first");
    previous.tick = 1000;
    previous.fileTime = 50000;
    previous.counters.emplace(1, Counter{100, 3000});
    check(share(previous, 1, {100, 4000}, 2000) == 5000, "50% delta");
    check(share(previous, 1, {100, 1000}, 2000) == 0, "counter reset");
    check(share(previous, 1, {60000, 200}, 2000) == 1000, "PID reused after baseline");
    check(share(previous, 2, {40000, 200}, 2000) == 0, "missing baseline");
    check(schedule(3000, 0, 0).routine, "first valid pair");
    lastRoutine = 3000;
    check(!schedule(4000, 79, 84).read, "idle");
    check(schedule(4000, 80, 84).reason == 1, "CPU onset");
    check(schedule(4000, 79, 85).reason == 2, "RAM onset");
    check(schedule(4000, 80, 85).reason == 3, "both thresholds");
    lastWrite = previous.tick = 4000;
    check(!schedule(5000, 95, 95).read, "throttle");
    check(schedule(14000, 95, 95).read && !schedule(14000, 95, 95).reason, "baseline only");
    check(schedule(19000, 90, 0).reason == 1, "high interval");
    cfg.low = true;
    check(!schedule(19000, 90, 0).read && schedule(34000, 90, 0).reason == 1, "power saver");
    cfg.low = false;
    check(!schedule(302000, 100, 0).reason, "long gap");
    previous.tick = 300000;
    check(!schedule(302000, 60, 0).read && schedule(303000, 60, 0).routine, "5 minute routine");
    reset();
    check(!previous.tick && previous.counters.empty() && !lastWrite, "clear baseline");
}

void persistence()
{
    check(sqlite3_open(":memory:", &db) == SQLITE_OK, "memory DB");
    check(sql("CREATE TABLE replay(t,span_ms,app,pid,cpu,ram,fg,path,reason);"
              "CREATE INDEX replay_t ON replay(t);"
              "CREATE TABLE snapshot(t); INSERT INTO snapshot VALUES(123);"), "schema");

    check(ensureReplaySchema() && ensureReplaySchema(), "upgrade replay twice");
    SnapshotMap groups;
    for (DWORD i = 1; i <= 12; ++i)
    {
        W name = i % 2 ? L"Browser.exe" : L"browser.exe";
        Snapshot s{{name, i, 1, L"C:\\Browser.exe"}, 200};
        s.share = 5;
        s.foreground = i == 11;
        groups[name].append(move(s));
    }
    for (DWORD i = 1; i <= 10; ++i)
    {
        W name = L"task" + to_wstring(i);
        Snapshot s{{name, 100 + i, 1}, (11 - i) * 100};
        s.share = i * 100;
        groups[name].append(move(s));
    }
    for (int repeat = 0; repeat < 2; ++repeat)
    {
        auto rows = replay::selectRows(groups, false);
        check(rows.size() == 19, "union, no duplicates, overflow");
        check(replay::saveRows(rows, 3000000, 2200, 3), "bounded save");
        check(scalar("SELECT count(*) FROM replay") == 19, "deduplicate same timestamp");
        check(scalar("SELECT count(*) FROM replay WHERE span_ms=2200 AND reason=3 AND t=3000000") == 19,
              "sample metadata");
        check(scalar("SELECT sum(cpu) FROM replay WHERE app LIKE 'browser.exe'") == 60, "group CPU");
        check(scalar("SELECT sum(ram) FROM replay WHERE app LIKE 'browser.exe'") == 2400, "group working sets");
        check(scalar("SELECT count(*) FROM replay WHERE pid=11 AND fg AND path IS NOT NULL") == 1, "foreground");
        check(scalar("SELECT count(*) FROM replay WHERE pid=0 AND cpu=20 AND ram=800 AND path IS NULL") == 1,
              "bounded PID details");
        check(scalar("SELECT count(*) FROM replay WHERE pid BETWEEN 106 AND 110") == 5, "CPU top 5");
        check(scalar("SELECT count(*) FROM replay WHERE pid BETWEEN 101 AND 109") == 9, "RAM top 10");
    }
    auto rows = replay::selectRows(groups, false);
    Snapshot disk{{L"Writer", 501, 1}};
    disk.wrDelta = 4224;
    groups[disk.image.name].append(disk);
    auto ioRows = replay::selectRows(groups, false);
    check(ioRows.size() == 20 && ioRows.back().wrDelta == 4224, "I/O-only process selected");
    check(sql("CREATE TRIGGER fail BEFORE INSERT ON replay WHEN new.pid=0 BEGIN SELECT RAISE(ABORT,'reject'); END"),
          "abort fixture");
    check(!replay::saveRows(rows, 3000000, 4000, 0) && scalar("SELECT count(*) FROM replay WHERE span_ms=2200") == 19,
          "atomic rollback");
    check(sql("DROP TRIGGER fail"), "remove fixture");
    check(replay::saveRows(rows, 3000020, 2100, 1), "second capture");
    check(replay::trim(3000020, 30) && scalar("SELECT count(*) FROM replay WHERE t=3000000") == 0 &&
              scalar("SELECT count(*) FROM replay WHERE t=3000020") == 19, "whole-capture eviction");
    check(replay::trim(3000020 + 31 * 86400) && !scalar("SELECT count(*) FROM replay") &&
              scalar("SELECT count(*) FROM snapshot") == 1, "30-day TTL independent of legacy");
    check(sqlite3_close(db) == SQLITE_OK, "no leaked statements");
    db = nullptr;
}

void liveSample()
{
    replay::reset();
    check(sqlite3_open(":memory:", &db) == SQLITE_OK, "isolated live DB");
    check(sql("CREATE TABLE replay(t,span_ms,app,pid,cpu,ram,fg,path,reason);"
              "CREATE INDEX replay_t ON replay(t);"), "live schema");
    check(ensureReplaySchema(), "live schema upgrade");
    cfg.apps = true;
    replay::sample(GetTickCount64(), 100, 100);
    check(!replay::previous.tick, "replay off by default");
    cfg.replayEnabled = true;
    paused = true;
    replay::sample(GetTickCount64(), 100, 100);
    check(!replay::previous.tick, "pause gate");
    paused = false;
    cfg.apps = false;
    replay::sample(GetTickCount64(), 100, 100);
    check(!replay::previous.tick, "app consent gate");
    cfg.apps = true;
    replay::sample(GetTickCount64(), 0, 0);
    check(replay::previous.tick && !scalar("SELECT count(*) FROM replay"), "live baseline");
    Sleep(250);
    LARGE_INTEGER start{}, finish{}, frequency{};
    QueryPerformanceFrequency(&frequency);
    QueryPerformanceCounter(&start);
    replay::sample(GetTickCount64(), 90, 86);
    QueryPerformanceCounter(&finish);
    check(scalar("SELECT count(*) FROM replay WHERE reason=3 AND span_ms>100 AND ram>0") > 0,
          "forced threshold stores PID details in memory");
    check(scalar("SELECT count(*) FROM replay") <= 225, "bounded record count");
    printf("One high-load capture with memory SQLite: %.3f ms\n",
           1000. * (finish.QuadPart - start.QuadPart) / frequency.QuadPart);
    check(sqlite3_close(db) == SQLITE_OK, "live DB close");
    db = nullptr;
    replay::reset();
}

void live()
{
    DWORD pid = GetCurrentProcessId();
    FILETIME born, end, kernel, user;
    check(GetProcessTimes(GetCurrentProcess(), &born, &end, &kernel, &user), "self process");
    check(replay::read(replay::previous, nullptr), "bulk read");
    check(replay::previous.counters.at(pid).born == fileTicks(born), "creation time ABI");
    Sleep(180);
    SnapshotMap groups;
    replay::Frame frame;
    check(replay::read(frame, &groups), "paired bulk read");
    check(GetProcessTimes(GetCurrentProcess(), &born, &end, &kernel, &user), "self process recheck");
    auto self = frame.counters.at(pid);
    IO_COUNTERS io{};
    check(GetProcessIoCounters(GetCurrentProcess(), &io) && self.rd == io.ReadTransferCount &&
          self.wr == io.WriteTransferCount, "I/O counter ABI");
    check(self.cpu >= replay::previous.counters.at(pid).cpu && self.cpu <= fileTicks(kernel) + fileTicks(user),
          "CPU counter ABI");
    for (auto &[_, group] : groups)
        for (auto &item : group.instances)
            if (item.image.pid == pid)
            {
                check(item.ram > 0 && item.share <= 10000, "working set ABI");
                LARGE_INTEGER start{}, finish{}, frequency{};
                QueryPerformanceFrequency(&frequency);
                QueryPerformanceCounter(&start);
                for (int n = 0; n < 30; ++n)
                {
                    replay::Frame sample;
                    check(replay::read(sample, nullptr), "baseline cost");
                }
                QueryPerformanceCounter(&finish);
                printf("30 baseline reads, mean wall time %.3f ms/read\n",
                       1000. * (finish.QuadPart - start.QuadPart) / frequency.QuadPart / 30);
                return;
            }
    throw runtime_error("test process missing");
}

int main(int argc, char **argv)
{
    try
    {
        timings();
        persistence();
        if (argc > 1 && string(argv[1]) == "--live")
        {
            live();
            liveSample();
            puts("PASS native bulk counter checks");
        }
        puts("PASS replay deltas, PID reuse, adaptive schedule, foreground, rankings, rollback and retention");
        return 0;
    }
    catch (const exception &e)
    {
        puts(e.what());
        return 1;
    }
}
