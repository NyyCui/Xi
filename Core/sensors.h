#pragma once
// Included by the native monitor and the standalone hardware test.
// All driver queries run either on one pool work item or in a demand-driven child.
// Only the monitor thread touches configuration, SQLite and notifications.
#include <winioctl.h>
#include <nvme.h>
#include <winternl.h>
#include <pdhmsg.h>
#include <d3dkmthk.h>
#include <cstring>
#include <cstdint>
#include "temperature.h"

namespace sensors
{
struct Disk
{
    int id = -1, temperature = -1, wear = -1, warning = -1, nvme = 0;
};
struct Sample
{
    int cpuLoad = -1, cpuMHz = -1, cpuTemp = -1, cpuWatts = -1;
    int gpuLoad = -1, gpuTemp = -1, gpuWatts = -1, fan = -1;
    int vramMB = -1, capacityMB = -1, sharedMB = -1, diskTemp = -1;
    int gpuPowerTenths = -1, cpuFan = -1;
    int cpuSource = 0, sensorStatus = 0;
    Disk disks[16];
    int count = 0;
};
inline Sample latest;

struct Handle
{
    HANDLE h;
    ~Handle() { if (h && h != INVALID_HANDLE_VALUE) CloseHandle(h); }
    explicit operator bool() const { return h && h != INVALID_HANDLE_VALUE; }
};

// HWiNFO publishes packed, versioned records. Read only their fixed prefixes,
// following the actual strides (v2 adds UTF-8 fields). Never trust offsets,
// a stale snapshot, customized sensor labels or an unrecognized temperature unit.
#pragma pack(push, 1)
struct SharedHead
{
    unsigned magic, version, revision;
    int64_t updated;
    unsigned sensors, sensorSize, sensorCount, readings, readingSize, readingCount;
};
struct SensorName { unsigned id, instance; char original[128]; };
struct SensorValue
{
    unsigned type, sensor, id;
    char original[128], alias[128], unit[16];
    double value;
};
#pragma pack(pop)
static_assert(sizeof(SharedHead) == 44 && offsetof(SensorValue, value) == 284);
inline bool range(size_t size, unsigned offset, unsigned stride, unsigned count, size_t minimum)
{
    return offset >= sizeof(SharedHead) && offset <= size && stride >= minimum &&
           stride <= 4096 && count <= 8192 && count <= (size - offset) / stride;
}
inline bool decodeShared(const BYTE *base, size_t size, int64_t now, Sample &v)
{
    if (size < sizeof(SharedHead)) return false;
    SharedHead head;
    memcpy(&head, base, sizeof(head));
    if ((head.magic != 0x53695748 && head.magic != 0x48576953) ||
        (head.version != 1 && head.version != 2) || head.updated < now - 60 || head.updated > now + 5 ||
        !range(size, head.sensors, head.sensorSize, head.sensorCount, sizeof(SensorName)) ||
        !range(size, head.readings, head.readingSize, head.readingCount, sizeof(SensorValue))) return false;

    Sample candidate = v;
    int cpuRank = 0, gpuRank = 0;
    for (unsigned i = 0; i < head.readingCount; ++i)
    {
        SensorValue r{};
        memcpy(&r, base + head.readings + i * head.readingSize, sizeof(r));
        if (r.sensor >= head.sensorCount || !isfinite(r.value) || r.value < 0 || r.value > 30000) continue;
        r.original[127] = r.unit[15] = '\0';
        SensorName s{};
        memcpy(&s, base + head.sensors + r.sensor * head.sensorSize, sizeof(s));
        s.original[127] = '\0';
        bool cpu = !_strnicmp(s.original, "CPU [#", 6);
        bool gpu = !_strnicmp(s.original, "GPU [#", 6);
        auto label = [&](const char *text) { return !_stricmp(r.original, text); };
        int value = int(r.value + .5);
        if (r.type == 1 && value >= 1 && value <= 135 &&
            (strcmp(r.unit, "C") == 0 || strcmp(r.unit, "\xb0" "C") == 0 || strcmp(r.unit, "\xc2\xb0" "C") == 0))
        {
            int rank = label("CPU Package") || label("CPU (Tctl/Tdie)") ? 3 :
                       label("CPU Die (average)") || label("CPU (Tdie)") ? 2 : label("Core Max") ? 1 : 0;
            if (cpu && rank && rank >= cpuRank)
            {
                candidate.cpuTemp = rank > cpuRank ? value : max(candidate.cpuTemp, value);
                cpuRank = rank;
            }
            if (gpu && label("GPU Temperature") && v.gpuTemp < 0)
                candidate.gpuTemp = max(candidate.gpuTemp, value);
        }
        if (r.type == 3 && !_stricmp(r.unit, "RPM"))
        {
            if (label("CPU") || label("CPU Fan") || label("CPU_FAN"))
                candidate.cpuFan = max(candidate.cpuFan, value);
            if (gpu && v.fan < 0 && (label("GPU Fan") || label("GPU Fan1") || label("GPU Fan 1")))
                candidate.fan = max(candidate.fan, value);
        }
        if (r.type == 5 && !_stricmp(r.unit, "W") && value <= 2500)
        {
            if (cpu && label("CPU Package Power")) candidate.cpuWatts = max(candidate.cpuWatts, value);
            int rank = label("GPU Total Board Power") || label("GPU Power") ? 2 : label("GPU ASIC Power") ? 1 : 0;
            if (gpu && rank && rank >= gpuRank)
            {
                candidate.gpuWatts = rank > gpuRank ? value : max(candidate.gpuWatts, value);
                gpuRank = rank;
            }
        }
    }
    // Ignore a concurrent refresh or an owner marking its mapping inactive.
    if (memcmp(&head, base, sizeof(head)) != 0) return false;
    v = candidate;
    return true;
}

inline void shared(Sample &v)
{
    Handle map{OpenFileMappingW(FILE_MAP_READ, FALSE, L"Global\\HWiNFO_SENS_SM2")};
    if (!map) return;
    auto data = static_cast<const BYTE *>(MapViewOfFile(map.h, FILE_MAP_READ, 0, 0, 0));
    if (!data) return;
    MEMORY_BASIC_INFORMATION info{};
    if (VirtualQuery(data, &info, sizeof(info)) && info.RegionSize <= 32 * 1024 * 1024)
        decodeShared(data, info.RegionSize, time(nullptr), v);
    UnmapViewOfFile(data);
}

inline bool nvmeLog(const BYTE *bytes, size_t n, Disk &d)
{
    if (n < sizeof(STORAGE_PROTOCOL_DATA_DESCRIPTOR)) return false;
    STORAGE_PROTOCOL_DATA_DESCRIPTOR result{};
    memcpy(&result, bytes, sizeof(result));
    const auto &p = result.ProtocolSpecificData;
    constexpr size_t start = offsetof(STORAGE_PROTOCOL_DATA_DESCRIPTOR, ProtocolSpecificData);
    if (result.Version < sizeof(result) || result.Size < sizeof(result) ||
        p.ProtocolType != ProtocolTypeNvme || p.DataType != NVMeDataTypeLogPage ||
        p.ProtocolDataOffset < sizeof(p) || p.ProtocolDataOffset > n - start ||
        p.ProtocolDataLength < sizeof(NVME_HEALTH_INFO_LOG) || p.ProtocolDataLength > n - start - p.ProtocolDataOffset)
        return false;
    NVME_HEALTH_INFO_LOG log{};
    memcpy(&log, bytes + start + p.ProtocolDataOffset, sizeof(log));
    int temp = log.Temperature[0] + 256 * log.Temperature[1] - 273;
    if (temp > 0 && temp <= 125) d.temperature = temp;
    // Reject an empty/unsupported response. PercentageUsed is an endurance
    // estimate, not an inverted drive-health score. It can exceed 100.
    if (log.AvailableSpare > 100 || log.AvailableSpareThreshold > 100 ||
        (!log.AvailableSpare && !log.AvailableSpareThreshold && !log.PercentageUsed && !log.CriticalWarning.AsUchar))
        return false;
    d.wear = log.PercentageUsed;
    d.warning = log.CriticalWarning.AsUchar;
    return true;
}

inline void readDisk(HANDLE drive, Disk &d)
{
    alignas(8) BYTE buf[1024]{};
    DWORD n = 0;
    auto property = [&](STORAGE_PROPERTY_ID id) {
        STORAGE_PROPERTY_QUERY request{};
        request.PropertyId = id;
        return DeviceIoControl(drive, IOCTL_STORAGE_QUERY_PROPERTY, &request, sizeof(request),
                               buf, sizeof(buf), &n, nullptr);
    };
    if (property(StorageDeviceProperty) && n >= sizeof(STORAGE_DEVICE_DESCRIPTOR))
        d.nvme = reinterpret_cast<STORAGE_DEVICE_DESCRIPTOR *>(buf)->BusType == BusTypeNvme;
    if (d.nvme)
    {
        for (auto id : {StorageAdapterProtocolSpecificProperty, StorageDeviceProtocolSpecificProperty})
        {
            memset(buf, 0, sizeof(buf));
            auto *q = reinterpret_cast<STORAGE_PROPERTY_QUERY *>(buf);
            q->PropertyId = id;
            auto *p = reinterpret_cast<STORAGE_PROTOCOL_SPECIFIC_DATA *>(q->AdditionalParameters);
            p->ProtocolType = ProtocolTypeNvme;
            p->DataType = NVMeDataTypeLogPage;
            p->ProtocolDataRequestValue = NVME_LOG_PAGE_HEALTH_INFO;
            p->ProtocolDataOffset = sizeof(*p);
            p->ProtocolDataLength = sizeof(NVME_HEALTH_INFO_LOG);
            if (DeviceIoControl(drive, IOCTL_STORAGE_QUERY_PROPERTY, buf, sizeof(buf), buf, sizeof(buf), &n, nullptr)
                && n <= sizeof(buf) && nvmeLog(buf, n, d)) break;
        }
    }
    if (d.temperature < 0 && property(StorageDeviceTemperatureProperty) && n >= sizeof(STORAGE_TEMPERATURE_DATA_DESCRIPTOR))
    {
        auto *result = reinterpret_cast<STORAGE_TEMPERATURE_DATA_DESCRIPTOR *>(buf);
        int value = result->TemperatureInfo[0].Temperature;
        if (result->InfoCount && value > 0 && value <= 125) d.temperature = value;
    }
}

inline void storage(Sample &v)
{
    // Restrict reads to mounted fixed disks, deduplicating partitions. Request
    // zero access; do not elevate, wake optical devices or request raw sectors.
    DWORD drives = GetLogicalDrives();
    for (int i = 0; i < 26 && v.count < 16; ++i)
    {
        if (!(drives & (1u << i))) continue;
        wchar_t letter[] = L"A:\\";
        letter[0] += wchar_t(i);
        if (GetDriveTypeW(letter) != DRIVE_FIXED) continue;
        wchar_t path[64];
        swprintf_s(path, L"\\\\.\\%c:", letter[0]);
        constexpr DWORD share = FILE_SHARE_READ | FILE_SHARE_WRITE;
        Handle volume{CreateFileW(path, 0, share, nullptr, OPEN_EXISTING, 0, nullptr)};
        if (!volume) continue;
        STORAGE_DEVICE_NUMBER number{};
        DWORD n = 0;
        if (!DeviceIoControl(volume.h, IOCTL_STORAGE_GET_DEVICE_NUMBER, nullptr, 0, &number, sizeof(number), &n, nullptr) ||
            n < sizeof(number) || number.DeviceType != FILE_DEVICE_DISK || number.DeviceNumber > 65535) continue;
        int id = int(number.DeviceNumber);
        if (any_of(v.disks, v.disks + v.count, [id](const Disk &d) { return d.id == id; })) continue;
        swprintf_s(path, L"\\\\.\\PhysicalDrive%d", id);
        Handle physical{CreateFileW(path, 0, share, nullptr, OPEN_EXISTING, 0, nullptr)};
        if (!physical) continue;
        auto &disk = v.disks[v.count++];
        disk.id = id;
        readDisk(physical.h, disk);
        v.diskTemp = max(v.diskTemp, disk.temperature);
    }
}

inline bool display(Sample &v, LUID &luid)
{
    DISPLAY_DEVICEW screen{sizeof(screen)};
    for (DWORD i = 0; EnumDisplayDevicesW(nullptr, i, &screen, 0); ++i)
    {
        if (!(screen.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE)) continue;
        D3DKMT_OPENADAPTERFROMGDIDISPLAYNAME a{};
        wcsncpy_s(a.DeviceName, screen.DeviceName, _TRUNCATE);
        if (D3DKMTOpenAdapterFromGdiDisplayName(&a) < 0) return false;
        luid = a.AdapterLuid;
        D3DKMT_ADAPTER_PERFDATA p{};
        D3DKMT_QUERYADAPTERINFO q{a.hAdapter, KMTQAITYPE_ADAPTERPERFDATA, &p, sizeof(p)};
        if (D3DKMTQueryAdapterInfo(&q) >= 0)
        {
            if (p.Temperature >= 10 && p.Temperature <= 1350) v.gpuTemp = int((p.Temperature + 5) / 10);
            if (p.FanRPM && p.FanRPM <= 30000) v.fan = int(p.FanRPM);
            // WDDM reports tenths of a percentage, not watts.
            if (p.Power && p.Power <= 2500) v.gpuPowerTenths = int(p.Power);
        }
        D3DKMT_SEGMENTSIZEINFO mem{};
        D3DKMT_QUERYADAPTERINFO sizes{a.hAdapter, KMTQAITYPE_GETSEGMENTSIZE, &mem, sizeof(mem)};
        if (D3DKMTQueryAdapterInfo(&sizes) >= 0 && mem.DedicatedVideoMemorySize)
            v.capacityMB = int(mem.DedicatedVideoMemorySize >> 20);
        D3DKMT_CLOSEADAPTER close{a.hAdapter};
        (void)D3DKMTCloseAdapter(&close);
        return true;
    }
    return false;
}

struct Counters
{
    PDH_HQUERY handle = nullptr;
    PDH_HCOUNTER load = nullptr, dedicated = nullptr, memory = nullptr, cpu = nullptr, frequency = nullptr;
    ~Counters() { if (handle) PdhCloseQuery(handle); }
    bool start(bool gpu, bool details)
    {
        if (PdhOpenQueryW(nullptr, 0, &handle)) return false;
        auto add = [&](LPCWSTR name, PDH_HCOUNTER &value) {
            if (PdhAddEnglishCounterW(handle, name, 0, &value)) value = nullptr;
        };
        if (gpu)
        {
            add(L"\\GPU Engine(*)\\Utilization Percentage", load);
            if (details)
            {
                add(L"\\GPU Adapter Memory(*)\\Dedicated Usage", dedicated);
                add(L"\\GPU Adapter Memory(*)\\Shared Usage", memory);
            }
        }
        if (details)
        {
            add(L"\\Processor(_Total)\\% Processor Time", cpu);
            add(L"\\Processor Information(_Total)\\Processor Frequency", frequency);
        }
        return PdhCollectQueryData(handle) == ERROR_SUCCESS;
    }
    static int scalar(PDH_HCOUNTER counter, int limit)
    {
        PDH_FMT_COUNTERVALUE x{};
        if (!counter || PdhGetFormattedCounterValue(counter, PDH_FMT_DOUBLE, nullptr, &x) ||
            x.CStatus > 1 || !isfinite(x.doubleValue) || x.doubleValue < 0 || x.doubleValue > limit) return -1;
        return int(x.doubleValue + .5);
    }
    static int gpuValue(PDH_HCOUNTER counter, const wchar_t *adapter, bool usage)
    {
        if (!counter) return -1;
        DWORD size = 0, count = 0;
        if (PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, &size, &count, nullptr) != PDH_MORE_DATA ||
            !size || size > 8 * 1024 * 1024) return -1;
        vector<BYTE> buffer(size);
        auto *values = reinterpret_cast<PDH_FMT_COUNTERVALUE_ITEM_W *>(buffer.data());
        if (PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, &size, &count, values)) return -1;
        double high = -1;
        map<unsigned long, double> engines;
        for (DWORD i = 0; i < count; ++i)
        {
            const auto &item = values[i];
            double value = item.FmtValue.doubleValue;
            auto name = item.szName;
            if (!name || item.FmtValue.CStatus > 1 || !isfinite(value) || value < 0) continue;
            auto id = wcsstr(name, L"luid_");
            if (!id || _wcsnicmp(id, adapter, wcslen(adapter))) continue;
            if (usage)
            {
                auto engine = wcsstr(name, L"_eng_");
                if (!engine || !iswdigit(engine[5])) continue;
                // Add processes on one engine, then report the busiest engine.
                value = (engines[wcstoul(engine + 5, nullptr, 10)] += value);
            }
            high = max(high, value);
        }
        if (high < 0) return -1;
        return usage ? int(min(100., high) + .5) : int(high / 1048576. + .5);
    }
    void finish(Sample &v, LUID luid)
    {
        if (PdhCollectQueryData(handle)) return;
        v.cpuLoad = scalar(cpu, 100);
        v.cpuMHz = scalar(frequency, 20000);
        wchar_t id[64];
        swprintf_s(id, L"luid_0x%08x_0x%08x_", unsigned(luid.HighPart), unsigned(luid.LowPart));
        v.gpuLoad = gpuValue(load, id, true);
        v.vramMB = gpuValue(dedicated, id, false);
        v.sharedMB = gpuValue(memory, id, false);
    }
};

// Mode 0 is shared memory only, 1 auto with ADL fallback, 2 forced ADL.
inline void resolveCpu(Sample &v, int mode, xiTemp::Adl *local = nullptr)
{
    if (v.cpuTemp >= 0 && mode != 2)
    {
        v.cpuSource = 1;
        v.sensorStatus = xiTemp::Ready;
        if (!local) xiTemp::worker.stop();
        return;
    }
    if (!mode) return;
    auto result = local ? local->read() : xiTemp::worker.read();
    v.cpuTemp = result.cpu;
    v.sensorStatus = result.status;
    v.cpuSource = result.status == xiTemp::Ready ? 2 : 0;
}
inline Sample collect(bool gpu, bool temperatures, bool disks, bool details, int mode = 0, xiTemp::Adl *local = nullptr)
{
    Sample v;
    LUID id{};
    bool primary = display(v, id);
    Counters c;
    bool measure = (gpu || details) && c.start(gpu && primary, details);
    ULONGLONG start = GetTickCount64();
    if (temperatures || details)
    {
        shared(v);
        resolveCpu(v, mode, local);
    }
    if (disks) storage(v);
    if (measure)
    {
        auto duration = GetTickCount64() - start;
        if (duration < 400) Sleep(DWORD(400 - duration));
        c.finish(v, id);
    }
    return v;
}

// Small versioned, numeric-only reply. This path runs before the single-instance
// lock, storage setup, input handling or the normal UI.
inline int query(bool includeDisks = true, int mode = 0, xiTemp::Adl *local = nullptr)
{
    auto output = GetStdHandle(STD_OUTPUT_HANDLE);
    if (!output || output == INVALID_HANDLE_VALUE) return 1;
    auto v = collect(true, true, includeDisks, true, mode, local);
    char buf[2048];
    int length = sprintf_s(buf, "XI3 %d %d %d %d %d %d %d %d %d %d %d %d %d %d %d %d\n",
        v.cpuLoad, v.cpuMHz, v.cpuTemp, v.cpuWatts, v.gpuLoad, v.gpuTemp, v.gpuWatts, v.fan,
        v.vramMB, v.capacityMB, v.sharedMB, v.gpuPowerTenths, v.cpuFan, v.count, v.cpuSource, v.sensorStatus);
    for (int i = 0; i < v.count; ++i)
    {
        auto &d = v.disks[i];
        length += sprintf_s(buf + length, sizeof(buf) - length, "%d %d %d %d %d\n",
                            d.id, d.nvme, d.temperature, d.wear, d.warning);
    }
    DWORD n = 0;
    return WriteFile(output, buf, DWORD(length), &n, nullptr) && n == DWORD(length) ? 0 : 2;
}

// Each byte requests one measurement. No timer or background samples.
inline int stream()
{
    SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX);
    HANDLE in = GetStdHandle(STD_INPUT_HANDLE), out = GetStdHandle(STD_OUTPUT_HANDLE);
    if (GetFileType(in) != FILE_TYPE_PIPE || GetFileType(out) != FILE_TYPE_PIPE) return 1;
    xiTemp::Adl adl;
    char cmd;
    DWORD n;
    while (ReadFile(in, &cmd, 1, &n, nullptr) && n == 1)
    {
        if (cmd == 'T')
        {
            auto result = adl.read();
            if (!WriteFile(out, &result, sizeof(result), &n, nullptr) || n != sizeof(result)) return 2;
        }
        else if (cmd >= '0' && cmd <= '5')
        {
            if (query(cmd >= '3', (cmd - '0') % 3, &adl)) return 2;
        }
        else return 3;
    }
    return 0;
}

struct Peak
{
    int cpu = -1, gpu = -1, disk = -1;
    time_t stamp = 0;
    void add(const Sample &v, time_t when, bool includeDisk)
    {
        cpu = max(cpu, v.cpuTemp);
        gpu = max(gpu, v.gpuTemp);
        if (includeDisk) disk = max(disk, v.diskTemp);
        if (v.cpuTemp >= 0 || v.gpuTemp >= 0 || (includeDisk && v.diskTemp >= 0)) stamp = when;
    }
};
inline Peak pending;
inline bool historyEnabled = false, alertEnabled = false, benchmark = false;
inline int limit = 85, flags = 0, cpuMode = 0;
inline ULONGLONG nextSample = 0, nextDisk = 0, lastResult = 0, lastAlert = 0;
inline unsigned generation = 0;
inline bool schema(sqlite3 *connection)
{
    return sqlite3_exec(connection, "CREATE TABLE IF NOT EXISTS thermal(t INTEGER PRIMARY KEY,cpu INTEGER,gpu INTEGER,disk INTEGER)",
                        nullptr, nullptr, nullptr) == SQLITE_OK;
}
// Use the monitor's current transaction. Discard peaks only after a successful
// commit; a missing reading is SQL NULL and never a fabricated zero.
inline bool write(sqlite3 *connection)
{
    if (!historyEnabled || !pending.stamp) return true;
    sqlite3_stmt *s = nullptr;
    if (sqlite3_prepare_v2(connection, "INSERT OR REPLACE INTO thermal(t,cpu,gpu,disk) VALUES(?,?,?,?)",
                           -1, &s, nullptr)) return false;
    sqlite3_bind_int64(s, 1, pending.stamp);
    int index = 2;
    for (int value : {pending.cpu, pending.gpu, pending.disk})
    {
        if (value >= 0) sqlite3_bind_int(s, index, value);
        ++index;
    }
    bool ok = sqlite3_step(s) == SQLITE_DONE;
    sqlite3_finalize(s);
    return ok;
}
inline void committed() { pending = {}; }

inline void configure(int taskbar, int taskTemperature = 0)
{
    int requested = taskbar & 12;
    bool enabled = !testing && opt(L"SensorHistory") != 0;
    bool alert = !testing && opt(L"ThermalAlert") != 0;
    int threshold = clamp(opt(L"ThermalLimit", 85), 55, 105);
    int source = opt(L"TempSource");
    bool wantCpu = enabled || alert || ((requested & 8) && taskTemperature != 2);
    int mode = wantCpu && opt(L"EnhancedTemp") && source != 1 ? (source == 2 ? 2 : 1) : 0;
    if (mode == cpuMode && flags == requested && enabled == historyEnabled && alert == alertEnabled && limit == threshold) return;
    if (mode != cpuMode)
    {
        latest.cpuTemp = -1;
        cpuMode = mode;
    }
    flags = requested;
    if (!enabled) pending = {};
    if (!alert || limit != threshold) lastAlert = 0;
    if (alert != alertEnabled || enabled != historyEnabled) nextDisk = 0;
    historyEnabled = enabled;
    alertEnabled = alert;
    limit = threshold;
    ++generation;
    nextSample = 0;
    if (!(flags || alert || enabled)) latest = {};
}
inline void checkAlert(const Sample &v, ULONGLONG now)
{
    if (!alertEnabled || (lastAlert && now - lastAlert < 15 * 60000ULL)) return;
    int peak = max(v.cpuTemp, max(v.gpuTemp, v.diskTemp));
    if (peak < limit) return;
    const wchar_t *device = peak == v.cpuTemp ? L"CPU" : peak == v.gpuTemp ? L"GPU" : L"磁盘";
    wchar_t message[100];
    swprintf_s(message, L"高温提醒 · %s %d°C，已达到设置的 %d°C。", device, peak, limit);
    lastAlert = now;
    event(message);
    notify(message);
}

// Single producer / single consumer. A completed worker never writes into the
// UI snapshot, and the IO thread never accesses SQLite or window state.
struct Job
{
    LONG state = 0;
    bool gpu = false, temperature = false, disks = false;
    int mode = 0;
    unsigned version = 0;
    ULONGLONG started = 0;
    time_t stamp = 0;
    Sample value;
};
inline Job job;
inline void CALLBACK run(PTP_CALLBACK_INSTANCE, void *)
{
    try { job.value = collect(job.gpu, job.temperature, job.disks, false, job.mode); }
    catch (...) { job.value = {}; }
    job.stamp = time(nullptr);
    InterlockedExchange(&job.state, 2);
}
inline void tick()
{
    bool idle = (testing && !benchmark) || inactive() || !(flags || historyEnabled || alertEnabled);
    if ((idle || !cpuMode) && InterlockedCompareExchange(&job.state, 0, 0) != 1) xiTemp::worker.stop();
    if (idle)
    {
        if (InterlockedCompareExchange(&job.state, 0, 2) == 2) nextSample = 0;
        return;
    }
    ULONGLONG now = GetTickCount64();
    if (lastResult && now - lastResult > 120000) latest = {};
    LONG state = InterlockedCompareExchange(&job.state, 0, 2);
    if (state == 1) return;
    if (state == 2 && job.version == generation && now - job.started < 60000)
    {
        latest = job.value;
        lastResult = now;
        if (historyEnabled) pending.add(latest, job.stamp, job.disks);
        checkAlert(latest, now);
    }
    if (now < nextSample) return;
    bool slow = cfg.low || perf.ac == 0;
    job.mode = cpuMode;
    job.gpu = (flags & 4) != 0;
    job.temperature = (flags & 8) || historyEnabled || alertEnabled;
    job.disks = (historyEnabled || alertEnabled) && now >= nextDisk;
    if (job.disks) nextDisk = now + (slow ? 60000 : 30000);
    auto interval = flags ? (slow ? 15000 : 5000) : alertEnabled ? (slow ? 30000 : 15000) : (slow ? 60000 : 30000);
    nextSample = now + interval;
    job.started = now;
    job.version = generation;
    InterlockedExchange(&job.state, 1);
    if (!TrySubmitThreadpoolCallback(run, nullptr, nullptr)) InterlockedExchange(&job.state, 0);
}
} // namespace sensors
