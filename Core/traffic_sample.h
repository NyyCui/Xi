#pragma once
#include <evntrace.h>
#include <evntcons.h>
#include <memory>
#include <process.h>

// One bounded, explicitly requested measurement in a disposable process.
// Only the first two UInt32 fields (PID, size) of send/receive events are read.
// Never open packet sockets or persist network addresses or payloads.
namespace TrafficSample
{
constexpr GUID provider{0x7dd42a49, 0x5329, 0x4832, {0x8d, 0xfd, 0x43, 0xd9, 0x79, 0x15, 0x3a, 0x88}};
struct Bucket
{
    ULONG pid = 0;
    ULONGLONG received = 0, sent = 0;
};
struct Stats
{
    TRACEHANDLE reader = INVALID_PROCESSTRACE_HANDLE;
    ULONG status = ERROR_SUCCESS;
    bool overflow = false;
    Bucket table[4096]{};
    static void WINAPI count(EVENT_RECORD *e)
    {
        if (e->UserDataLength < 8 || !IsEqualGUID(e->EventHeader.ProviderId, provider))
            return;
        auto id = e->EventHeader.EventDescriptor.Id;
        switch (id)
        {
        case 10:
        case 11:
        case 26:
        case 27:
        case 42:
        case 43:
        case 58:
        case 59:
            break;
        default:
            return;
        }
        ULONG fields[2];
        memcpy(fields, e->UserData, sizeof(fields));
        auto pid = fields[0];
        if (!pid || pid == MAXDWORD || !fields[1])
            return;
        auto &s = *static_cast<Stats *>(e->UserContext);
        for (ULONG i = 0; i < 32; i++)
        {
            auto &b = s.table[((pid >> 2) + i) & 4095];
            if (b.pid && b.pid != pid)
                continue;
            b.pid = pid;
            (id & 1 ? b.received : b.sent) += fields[1];
            return;
        }
        s.overflow = true;
    }
    static unsigned __stdcall consume(void *p)
    {
        auto s = static_cast<Stats *>(p);
        s->status = ProcessTrace(&s->reader, 1, nullptr, nullptr);
        return 0;
    }
};
struct Session
{
    EVENT_TRACE_PROPERTIES props{};
    wchar_t space[256]{};
    TRACEHANDLE trace{};
    ULONG stop()
    {
        if (!trace)
            return 0;
        ULONG status = ControlTraceW(trace, nullptr, &props, EVENT_TRACE_CONTROL_STOP);
        if (status == ERROR_SUCCESS || status == ERROR_WMI_INSTANCE_NOT_FOUND)
            trace = 0;
        return status;
    }
    ~Session()
    {
        stop();
    }
};
} // namespace TrafficSample
inline int sampleTraffic(const wchar_t *args)
{
    using namespace TrafficSample;
    HANDLE output = GetStdHandle(STD_OUTPUT_HANDLE);
    // The optional UAC path has a fixed local pipe prefix and a 32-hex nonce.
    // No file name is accepted and the pipe server cannot impersonate us.
    if (args[16] == L'=')
    {
        const wchar_t *nonce = args + 17;
        if (wcslen(nonce) != 32 || wcsspn(nonce, L"0123456789abcdef") != 32)
            return ERROR_INVALID_PARAMETER;
        auto pipe = wstring(L"\\\\.\\pipe\\Xi.Net.") + nonce;
        output = CreateFileW(pipe.c_str(), GENERIC_WRITE, 0, nullptr, OPEN_EXISTING,
                             SECURITY_SQOS_PRESENT | SECURITY_IDENTIFICATION, nullptr);
        if (output == INVALID_HANDLE_VALUE)
            return int(GetLastError());
    }
    if (GetFileType(output) != FILE_TYPE_PIPE)
        return ERROR_INVALID_HANDLE;
    auto data = make_unique<Stats>();
    Session session;
    wchar_t name[80]{};
    swprintf_s(name, L"Xi.Network.%lu.%llu", GetCurrentProcessId(), GetTickCount64());
    auto &p = session.props;
    p.Wnode.BufferSize = sizeof(session);
    p.Wnode.Flags = WNODE_FLAG_TRACED_GUID;
    p.Wnode.ClientContext = 1;
    p.LogFileMode = EVENT_TRACE_REAL_TIME_MODE;
    p.LoggerNameOffset = sizeof(EVENT_TRACE_PROPERTIES);
    p.BufferSize = 32;
    p.FlushTimer = 1;
    TRACEHANDLE owned = 0;
    auto status = StartTraceW(&owned, name, &p);
    if (status != ERROR_SUCCESS)
        return int(status);
    session.trace = owned;
    EVENT_TRACE_LOGFILEW log{};
    log.LoggerName = name;
    log.ProcessTraceMode = PROCESS_TRACE_MODE_REAL_TIME | PROCESS_TRACE_MODE_EVENT_RECORD;
    log.EventRecordCallback = Stats::count;
    log.Context = data.get();
    data->reader = OpenTraceW(&log);
    if (data->reader == INVALID_PROCESSTRACE_HANDLE)
        return int(GetLastError());
    auto worker = reinterpret_cast<HANDLE>(_beginthreadex(nullptr, 0, Stats::consume, data.get(), 0, nullptr));
    if (!worker)
    {
        CloseTrace(data->reader);
        return ERROR_OUTOFMEMORY;
    }
    auto begin = GetTickCount64();
    status =
        EnableTraceEx2(owned, &provider, EVENT_CONTROL_CODE_ENABLE_PROVIDER, TRACE_LEVEL_VERBOSE, 0, 0, 1000, nullptr);
    if (!status)
        WaitForSingleObject(worker, 3000);
    auto elapsed = GetTickCount64() - begin;
    auto stop = session.stop();
    if (WaitForSingleObject(worker, 2500) != WAIT_OBJECT_0)
    {
        CloseTrace(data->reader);
        // Do not free the callback context while the consumer is still using it.
        if (WaitForSingleObject(worker, 1000) != WAIT_OBJECT_0)
        {
            data.release();
            CloseHandle(worker);
            return ERROR_TIMEOUT;
        }
    }
    else
        CloseTrace(data->reader);
    CloseHandle(worker);
    if (status || stop || data->status)
        return int(status ? status : stop ? stop : data->status);
    if (elapsed < 2500)
        return ERROR_CANCELLED;
    char line[128]{};
    DWORD bytes{};
    int n = sprintf_s(line, "%llu %d\n", elapsed, int(data->overflow || p.EventsLost || p.RealTimeBuffersLost));
    WriteFile(output, line, n, &bytes, nullptr);
    for (auto &b : data->table)
        if (b.pid)
        {
            n = sprintf_s(line, "%lu %llu %llu\n", b.pid, b.received, b.sent);
            if (!WriteFile(output, line, n, &bytes, nullptr))
                break;
        }
    return 0;
}
