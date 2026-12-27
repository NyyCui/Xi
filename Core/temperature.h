#pragma once
#include <cstdlib>

// AMD ADL public ABI, see GPUOpen-LibrariesAndSDKs/display-library,
// adl_defines.h and adl_structures.h. No driver installation or tuning APIs.
// Only the isolated sensor worker loads the optional system driver.
namespace xiTemp
{
enum Status { Off, Ready, Unsupported, NoReading, Timeout, Missing };
struct Result { int cpu = -1, status = NoReading; };
struct Sensor { int supported, value; };
struct Log { int size; Sensor sensors[256]; };

inline Result decode(const Log &log)
{
    // ADL_PMLOG_TEMPERATURE_CPU. Never substitute edge, hotspot, SoC or ACPI.
    const Sensor &cpu = log.sensors[32];
    if (cpu.supported != 1) return {-1, Unsupported};
    if (cpu.value < 1 || cpu.value > 135) return {};
    return {cpu.value, Ready};
}

class Adl
{
    using Allocate = void *(__stdcall *)(int);
    using Open = int (*)(Allocate, int, void **);
    using Count = int (*)(void *, int *);
    using List = int (*)(void *, void *, int);
    using Query = int (*)(void *, int, Log *);
    using Destroy = int (*)(void *);
    struct Adapter
    {
        int size, index;
        char udid[256];
        int bus, device, function, vendor;
        char name[256], display[256];
        int present, exists;
        char driver[256], extension[256], pnp[256];
        int osIndex;
    };
    static_assert(sizeof(Adapter) == 1572 && sizeof(Log) == 2052);
    HMODULE dll = nullptr;
    void *context = nullptr;
    Query query = nullptr;
    Destroy destroy = nullptr;
    int selected = -1;
    Result lastFailure;
    bool attempted = false;
    static void *__stdcall allocate(int bytes) { return bytes > 0 ? malloc(bytes) : nullptr; }
    Result sample(int index)
    {
        Log log{};
        log.size = sizeof(log);
        if (query(context, index, &log) != 0) return {};
        return decode(log);
    }
public:
    ~Adl()
    {
        if (destroy && context) destroy(context);
        if (dll) FreeLibrary(dll);
    }
    Result read()
    {
        if (selected >= 0) return sample(selected);
        if (attempted) return lastFailure;
        attempted = true;
        return lastFailure = initialize();
    }
private:
    Result initialize()
    {
        dll = LoadLibraryExW(L"atiadlxx.dll", nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (!dll) return {-1, Missing};
        auto open = reinterpret_cast<Open>(GetProcAddress(dll, "ADL2_Main_Control_Create"));
        auto count = reinterpret_cast<Count>(GetProcAddress(dll, "ADL2_Adapter_NumberOfAdapters_Get"));
        auto list = reinterpret_cast<List>(GetProcAddress(dll, "ADL2_Adapter_AdapterInfo_Get"));
        destroy = reinterpret_cast<Destroy>(GetProcAddress(dll, "ADL2_Main_Control_Destroy"));
        query = reinterpret_cast<Query>(GetProcAddress(dll, "ADL2_New_QueryPMLogData_Get"));
        if (!open || !count || !list || !destroy || !query) return {-1, Unsupported};
        int n = 0;
        if (open(allocate, 1, &context) != 0 || !context || count(context, &n) != 0 || n < 1 || n > 128) return {};
        std::vector<Adapter> adapters(n);
        if (list(context, adapters.data(), int(n * sizeof(Adapter))) != 0) return {};
        Result last{-1, Unsupported};
        for (auto &a : adapters)
        {
            if (a.index < 0) continue;
            Result value = sample(a.index);
            if (value.status == Ready)
            {
                selected = a.index;
                return value;
            }
            if (value.status == NoReading) last = value;
        }
        return last;
    }
};

// One reusable helper for taskbar, alerts and history. Only the pool thread
// touches the pipes during a job. The child exits on stdin EOF (including a
// parent crash). A slow or broken driver cannot block the tray message loop.
class Worker
{
    HANDLE input = nullptr, output = nullptr, process = nullptr;
    ULONGLONG retry = 0;
    int failure = Off;
    bool start()
    {
        wchar_t exe[32768];
        DWORD size = GetModuleFileNameW(nullptr, exe, _countof(exe));
        if (!size || size >= _countof(exe)) return false;
        SECURITY_ATTRIBUTES sa{sizeof(sa), nullptr, TRUE};
        struct Ends
        {
            HANDLE childIn = nullptr, childOut = nullptr;
            ~Ends() { if (childIn) CloseHandle(childIn); if (childOut) CloseHandle(childOut); }
        } ends;
        if (!CreatePipe(&ends.childIn, &input, &sa, 0) ||
            !SetHandleInformation(input, HANDLE_FLAG_INHERIT, 0) ||
            !CreatePipe(&output, &ends.childOut, &sa, 0) ||
            !SetHandleInformation(output, HANDLE_FLAG_INHERIT, 0)) return false;
        STARTUPINFOEXW si{};
        si.StartupInfo.cb = sizeof(si);
        si.StartupInfo.dwFlags = STARTF_USESTDHANDLES;
        si.StartupInfo.hStdInput = ends.childIn;
        si.StartupInfo.hStdOutput = si.StartupInfo.hStdError = ends.childOut;
        SIZE_T bytes = 0;
        InitializeProcThreadAttributeList(nullptr, 1, 0, &bytes);
        if (!bytes) return false;
        std::vector<BYTE> data(bytes);
        si.lpAttributeList = reinterpret_cast<LPPROC_THREAD_ATTRIBUTE_LIST>(data.data());
        if (!InitializeProcThreadAttributeList(si.lpAttributeList, 1, 0, &bytes)) return false;
        HANDLE inherited[]{ends.childIn, ends.childOut};
        PROCESS_INFORMATION pi{};
        wchar_t cmd[] = L"Xi.exe --sensor-stream";
        bool ok = UpdateProcThreadAttribute(si.lpAttributeList, 0, PROC_THREAD_ATTRIBUTE_HANDLE_LIST,
                    inherited, sizeof(inherited), nullptr, nullptr) &&
                  CreateProcessW(exe, cmd, nullptr, nullptr, TRUE, CREATE_NO_WINDOW | EXTENDED_STARTUPINFO_PRESENT,
                                 nullptr, nullptr, &si.StartupInfo, &pi);
        DeleteProcThreadAttributeList(si.lpAttributeList);
        if (!ok) return false;
        CloseHandle(pi.hThread);
        process = pi.hProcess;
        return true;
    }
    Result fail(int reason)
    {
        stop();
        failure = reason;
        retry = GetTickCount64() + (reason == Unsupported || reason == Missing ? 300000 : 60000);
        return {-1, failure};
    }
public:
    void stop()
    {
        if (input) CloseHandle(input);
        if (output) CloseHandle(output);
        if (process) CloseHandle(process);
        process = input = output = nullptr;
        retry = 0;
    }
    Result read()
    {
        if (retry && GetTickCount64() < retry) return {-1, failure};
        if (!process && !start()) return fail(NoReading);
        DWORD written = 0;
        if (!WriteFile(input, "T", 1, &written, nullptr) || written != 1) return fail(NoReading);
        Result result;
        auto startTime = GetTickCount64();
        for (;;)
        {
            DWORD available = 0;
            if (!PeekNamedPipe(output, nullptr, 0, nullptr, &available, nullptr)) return fail(NoReading);
            if (available >= sizeof(result)) break;
            if (GetTickCount64() - startTime > 4000)
            {
                TerminateProcess(process, Timeout);
                return fail(Timeout);
            }
            if (WaitForSingleObject(process, 10) != WAIT_TIMEOUT) return fail(NoReading);
        }
        DWORD received = 0;
        if (!ReadFile(output, &result, sizeof(result), &received, nullptr) || received != sizeof(result)) return fail(NoReading);
        if (result.status != Ready || result.cpu < 1 || result.cpu > 135)
            return fail(result.status == Missing || result.status == Unsupported ? result.status : NoReading);
        return result;
    }
};
inline Worker worker;
} // namespace xiTemp
