using System.Runtime.InteropServices;

namespace Xi;
public partial class App
{
    // Only the latest sample holds process names or per-processor data.
    readonly record struct LivePoint(long Tick, double Cpu, double Ram, double Gpu,
        double Read, double Write, double Down, double Up);
    readonly record struct LiveApp(string Name, int Count, double Cpu, long Memory, double Read, double Write);
    sealed record LiveSample(LivePoint Point, long Total, long Used, string Engine,
        (int Id, double Load)[] Cores, LiveApp[] Apps, bool Warming);

    // A single worker owns one query with a bounded buffer for the
    // lifetime of the visible view. No timers, disk writes or helper processes.
    sealed class LiveSampler(bool network) : IDisposable
    {
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
        [DllImport("kernel32.dll")] static extern uint GetActiveProcessorCount(ushort group);

        [DllImport("iphlpapi.dll")] static extern uint GetIfTable2(out nint table);
        [DllImport("iphlpapi.dll")] static extern void FreeMibTable(nint table);

        [StructLayout(LayoutKind.Explicit, Size = 64)]
        struct MemoryStatus
        {
            [FieldOffset(0)] public int Length;
            [FieldOffset(8)] public long Total;
            [FieldOffset(16)] public long Available;
        }

        // MIB_IF_TABLE2 starts with a DWORD count and alignment padding. Only
        // physical interfaces count, as in Core's historical network totals.
        [StructLayout(LayoutKind.Explicit, Size = 1352)]
        struct Adapter
        {
            [FieldOffset(0)] public long Id;
            [FieldOffset(1128)] public int Type;
            [FieldOffset(1152)] public byte Flags;
            [FieldOffset(1156)] public int Status;
            [FieldOffset(1208)] public ulong Received;
            [FieldOffset(1280)] public ulong Sent;
        }

        readonly SoftwareCatalog catalog = new();
        readonly Dictionary<string, LiveApp> groups = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, int> previous = new(), current = new();
        nint processCpu, processMemory, processRead, processWrite, processId;
        bool processV2;
        Dictionary<long,(ulong Rx, ulong Tx)> links = new(), nextLinks = new();
        readonly int processors = Math.Max(1, (int)GetActiveProcessorCount(ushort.MaxValue));
        nint buffer, query, gpuCounter, coresCounter, diskRead, diskWrite;
        int capacity;
        long lastTotal, lastIdle, lastTick;
        bool initialized;

        public void Dispose()
        {
            if (query != 0) PdhCloseQuery(query);
            if (buffer != 0) Marshal.FreeHGlobal(buffer);
            query = buffer = 0;
        }

        void Initialize()
        {
            initialized = true;
            if (PdhOpenQuery(null, 0, out query) != 0) { query = 0; return; }
            nint AddCounter(string path) => PdhAddEnglishCounter(query, path, 0, out var c) == 0 ? c : 0;
            // Windows 11 distinguishes duplicate image names with a PID.
            // Older systems enumerate foo, foo#1 etc. Track those PIDs so
            // reordered instances never inherit another process's rate.
            processV2 = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621);
            string process = processV2 ? @"\Process V2(*)\" : @"\Process(*)\";
            processId = AddCounter(process + (processV2 ? "Process ID" : "ID Process"));
            if (processV2 && processId == 0)
            {
                processV2 = false;
                process = @"\Process(*)\";
                processId = AddCounter(process + "ID Process");
            }
            processMemory = AddCounter(process + "Working Set");
            processCpu = AddCounter(process + "% Processor Time");
            processRead = AddCounter(process + "IO Read Bytes/sec");
            processWrite = AddCounter(process + "IO Write Bytes/sec");
            gpuCounter = AddCounter(@"\GPU Engine(*)\Utilization Percentage");
            coresCounter = AddCounter(@"\Processor(*)\% Processor Time");
            diskRead = AddCounter(@"\PhysicalDisk(*)\Disk Read Bytes/sec");
            diskWrite = AddCounter(@"\PhysicalDisk(*)\Disk Write Bytes/sec");
        }

        double CpuLoad(bool valid)
        {
            if (!GetSystemTimes(out long idle, out long kernel, out long user))
            {
                lastTotal = 0;
                return double.NaN;
            }
            long total = kernel + user, elapsed = total - lastTotal, wait = idle - lastIdle;
            bool ok = valid && lastTotal != 0 && elapsed > 0 && wait >= 0 && wait <= elapsed;
            (lastTotal, lastIdle) = (total, idle);
            return ok ? 100d * (elapsed - wait) / elapsed : double.NaN;
        }

        // An engine is shared by many processes. Sum those instances before
        // selecting the busiest engine, keeping adapters and engine IDs apart.
        public static (string, double) Busiest(IEnumerable<(string key, double value)> rows)
        {
            Dictionary<string,double> totals = new();
            double peak = double.NaN;
            string name = "";
            foreach (var (key, value) in rows)
            {
                int start = key.IndexOf("_luid_", StringComparison.Ordinal);
                int type = key.IndexOf("_engtype_", StringComparison.Ordinal);
                if (start < 0 || type <= start || !double.IsFinite(value) || value < 0) continue;
                if (value == 0 && peak >= 0) continue;
                string id = key[start..type];
                double load = totals[id] = totals.GetValueOrDefault(id) + value;
                if (load <= peak) continue;
                peak = load;
                name = key[(type + 9)..];
            }
            return (name, Math.Min(100, peak));
        }

        (double, double) Throughput(double seconds)
        {
            if (!network || !Environment.Is64BitProcess || GetIfTable2(out var table) != 0)
            {
                links.Clear();
                return (double.NaN, double.NaN);
            }
            try
            {
                nextLinks.Clear();
                double down = 0, up = 0;
                bool measured = false;
                int count = Marshal.ReadInt32(table);
                for (int i = 0; i < count; i++)
                {
                    var row = Marshal.PtrToStructure<Adapter>(table + 8 + i * Marshal.SizeOf<Adapter>());
                    if ((row.Flags & 1) == 0 || row.Type == 24 || row.Status != 1) continue;
                    nextLinks[row.Id] = (row.Received, row.Sent);
                    if (seconds <= 0 || !links.TryGetValue(row.Id, out var last)) continue;
                    measured = true;
                    if (row.Received >= last.Rx) down += row.Received - last.Rx;
                    if (row.Sent >= last.Tx) up += row.Sent - last.Tx;
                }
                (links, nextLinks) = (nextLinks, links);
                return measured ? (down / seconds, up / seconds) : (double.NaN, double.NaN);
            }
            finally { FreeMibTable(table); }
        }

        // Keep the same unmanaged buffer for all five wildcard arrays.
        // NOCAP100 allows multicore CPU load before normalising to the machine.
        IEnumerable<(string Key, double Value)> Processes(nint counter)
        {
            if (counter == 0) yield break;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                uint bytes = (uint)capacity;
                uint status = PdhGetFormattedCounterArray(counter, 0x200 | 0x8000, ref bytes, out uint count, buffer);
                if (status == 0)
                {
                    int size = Marshal.SizeOf<Item>();
                    if (count > capacity / size) yield break;
                    for (int i = 0; i < count; i++)
                    {
                        var row = Marshal.PtrToStructure<Item>(buffer + size * i);
                        if (row.name != 0 && row.status <= 1 && row.value >= 0 && double.IsFinite(row.value))
                            yield return (Marshal.PtrToStringUni(row.name)!, row.value);
                    }
                    yield break;
                }
                if (bytes <= capacity || bytes > 16000000) yield break;
                int next = Math.Min(16000000, (int)bytes + 16384);
                var replacement = Marshal.AllocHGlobal(next);
                if (buffer != 0) Marshal.FreeHGlobal(buffer);
                (capacity, buffer) = (next, replacement);
            }
        }

        public static string ImageName(string instance, bool v2)
        {
            int split = instance.LastIndexOf(v2 ? ':' : '#');
            string name = split > 0 && int.TryParse(instance.AsSpan(split + 1), out _) ? instance[..split] : instance;
            return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : name + ".exe";
        }

        LiveApp[] Rankings(bool valid)
        {
            current.Clear();
            names.Clear();
            groups.Clear();
            foreach (var (key, id) in Processes(processId))
            {
                if (id <= 0 || key == "_Total") continue;
                var software = catalog.Identify(id == 4 ? "System" : ImageName(key, processV2), null);
                var item = groups.GetValueOrDefault(software.Key);
                current[key] = (int)id;
                names[key] = software.Key;
                groups[software.Key] = item with { Name = software.Title, Count = item.Count + 1 };
            }
            void Collect(nint counter)
            {
                foreach (var (key, value) in Processes(counter))
                {
                    if (!names.TryGetValue(key, out string? group)) continue;
                    var item = groups[group];
                    if (counter == processMemory)
                        groups[group] = item with { Memory = item.Memory + (long)value };
                    else if (valid && previous.TryGetValue(key, out int before) && current[key] == before)
                    {
                        if (counter == processCpu) groups[group] = item with { Cpu = Math.Min(100, item.Cpu + value / processors) };
                        else if (counter == processRead) groups[group] = item with { Read = item.Read + value };
                        else groups[group] = item with { Write = item.Write + value };
                    }
                }
            }
            Collect(processMemory);
            if (valid) { Collect(processCpu); Collect(processRead); Collect(processWrite); }
            (previous, current) = (current, previous);
            return groups.Values.ToArray();
        }
        public LiveSample Read()
        {
            if (!initialized) Initialize();
            bool perfOk = query != 0 && PdhCollectQueryData(query) == 0;
            long tick = Environment.TickCount64;
            double seconds = lastTick > 0 && tick - lastTick is > 0 and <= 12000 ? (tick - lastTick) / 1000d : 0;
            lastTick = tick;
            bool valid = seconds > 0;
            double cpu = CpuLoad(valid);
            var memory = new MemoryStatus { Length = Marshal.SizeOf<MemoryStatus>() };
            double ram = GlobalMemoryStatusEx(ref memory) && memory.Total > 0 && memory.Available <= memory.Total
                ? 100d * (memory.Total - memory.Available) / memory.Total : double.NaN;
            var (down, up) = Throughput(seconds);
            if (!perfOk) previous.Clear();
            var apps = perfOk ? Rankings(valid) : [];
            var (engine, gpu) = valid && perfOk ? Busiest(PerfArray(gpuCounter)) : ("", double.NaN);
            var cores = valid && perfOk ? PerfArray(coresCounter)
                .Where(x => int.TryParse(x.key, out _) && double.IsFinite(x.value))
                .Select(x => (Id: int.Parse(x.key), Load: Math.Clamp(x.value, 0, 100)))
                .OrderBy(x => x.Id).ToArray() : [];
            double Rate(nint counter) => valid && perfOk
                ? PerfArray(counter).Where(x => x.key == "_Total" && x.value >= 0 && double.IsFinite(x.value))
                    .Select(x => x.value).FirstOrDefault(double.NaN) : double.NaN;
            return new(new(tick, cpu, ram, gpu, Rate(diskRead), Rate(diskWrite), down, up),
                memory.Total, memory.Total - memory.Available, engine, cores, apps, !valid);
        }
    }
}
