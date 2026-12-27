#pragma once
#include <charconv>
#include <string_view>

namespace xiShared
{
// AIDA64 external applications export is a NUL-terminated sequence of tags.
// Temperature values are in Celsius. Do not use a motherboard's generic TCPU
// reading as a package, or confuse a power reading with a temperature.
inline int aidaCpu(std::string_view data)
{
    using View = std::string_view;
    auto field = [](View item, View head, View tail) -> View {
        auto pos = item.find(head);
        if (pos == View::npos) return {};
        item.remove_prefix(pos + head.size());
        auto end = item.find(tail);
        return end == View::npos ? View{} : item.substr(0, end);
    };
    auto coreKey = [](View id) {
        if (!id.starts_with("TCC-")) return false;
        id.remove_prefix(4);
        auto sep = id.find('-');
        if (sep == View::npos || !sep || sep+1 >= id.size()) return false;
        return id.substr(0,sep).find_first_not_of("0123456789") == View::npos &&
               id.substr(sep+1).find_first_not_of("0123456789") == View::npos;
    };
    int package = -1, core = -1;
    while (!data.empty())
    {
        auto begin = data.find("<temp>");
        if (begin == View::npos) break;
        data.remove_prefix(begin + 6);
        auto end = data.find("</temp>");
        if (end == View::npos) return -1;
        View item = data.substr(0,end);
        data.remove_prefix(end+7);
        if (item.find("<temp>") != View::npos) return -1;
        View id = field(item,"<id>","</id>");
        bool cpu = id == "TCPUPKG";
        if (!cpu && !coreKey(id)) continue;
        View raw = field(item,"<value>","</value>");
        if (raw.empty() || raw.size() > 10) continue;
        double degrees = 0;
        auto [ptr,ec] = std::from_chars(raw.data(),raw.data()+raw.size(),degrees,std::chars_format::fixed);
        if (ec != std::errc{} || ptr != raw.data()+raw.size() || !(degrees >= 1 && degrees <= 135)) continue;
        int &best = cpu ? package : core;
        best = std::max(best,int(degrees + .5));
    }
    return package >= 0 ? package : core;
}

inline int readAida(HANDLE handle)
{
    if (!handle) return -1;
    auto data = static_cast<const char *>(MapViewOfFile(handle, FILE_MAP_READ, 0, 0, 0));
    CloseHandle(handle);
    if (!data) return -1;
    struct Mapping { const char *base; ~Mapping() { UnmapViewOfFile(base); } } mapping{data};
    MEMORY_BASIC_INFORMATION info{};
    if (!VirtualQuery(data,&info,sizeof(info)) || info.RegionSize > 1024*1024 ||
        info.State != MEM_COMMIT || info.Protect != PAGE_READONLY) return -1;
    size_t n = strnlen_s(data,info.RegionSize);
    if (!n || n == info.RegionSize) return -1;
    std::string snapshot(data,n);
    if (memcmp(data,snapshot.c_str(),n+1)) return -1;
    return aidaCpu(snapshot);
}
inline int aida()
{
    return readAida(OpenFileMappingW(FILE_MAP_READ, FALSE, L"AIDA64_SensorValues"));
}
} // namespace xiShared
