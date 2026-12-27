#pragma once
#include <objbase.h>
#include <uiautomationclient.h>
#include <wrl/client.h>
#include <atomic>
#pragma comment(lib, "ole32.lib")

// A separate no-activate window. Never reparent into Explorer, resize shell
// controls, inject hooks into the shell, or rely on taskbar labels or titles.
namespace Taskbar
{
using Widget::Painter;
using Widget::Surface;
using Widget::Theme;
using Microsoft::WRL::ComPtr;
constexpr UINT ready = WM_APP + 82;
constexpr UINT_PTR rescan = 7;
constexpr wchar_t className[] = L"Xi.Taskbar.v1";
constexpr int pages[]{5, 1, 1, 1, 1, 2};
struct Gap
{
    RECT bar{};
    int dpi = 96;
    bool vertical = false;
    int first = 0, last = 0;
    int px(int v) const { return MulDiv(v, dpi, 96); }
    int dip(int v) const { return MulDiv(v, 96, dpi); }
    int major(RECT r, bool end) const { return vertical ? (end ? r.bottom : r.top) : (end ? r.right : r.left); }
    int thickness() const { return vertical ? bar.right - bar.left : bar.bottom - bar.top; }

    // Reserve both extremes even when a provider omits the clock or widgets.
    // Prefer a right-hand gap on ties. A crowded or unrecognized bar gets no overlay.
    void choose(vector<pair<int, int>> &blocks)
    {
        first = last = 0;
        if (blocks.empty() || thickness() < px(23))
            return;
        int pad = px(9), start = major(bar, false) + px(60), end = major(bar, true) - px(120);
        sort(blocks.begin(), blocks.end());
        auto test = [&](int stop) {
            if (stop - start >= last - first)
            {
                first = start;
                last = stop;
            }
        };
        for (auto [l, r] : blocks)
        {
            test(min(l - pad, end));
            start = max(start, r + pad);
        }
        test(end);
    }
};
struct Probe
{
    HWND owner{}, shell{};
    unsigned generation = 0;
    Gap gap;
    bool measured = false;
};
bool inspect(Probe &job)
{
    auto &g = job.gap;
    ComPtr<IUIAutomation> api;
    ComPtr<IUIAutomationElement> root;
    ComPtr<IUIAutomationCacheRequest> cache;
    ComPtr<IUIAutomationCondition> all;
    ComPtr<IUIAutomationElementArray> tree;
    if (FAILED(CoCreateInstance(__uuidof(CUIAutomation8), nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&api))))
        return false;
    ComPtr<IUIAutomation2> limits;
    if (SUCCEEDED(api.As(&limits)))
    {
        limits->put_ConnectionTimeout(900);
        limits->put_TransactionTimeout(1200);
    }
    if (FAILED(api->ElementFromHandle(job.shell, &root)) || FAILED(api->CreateTrueCondition(&all)) ||
        FAILED(api->CreateCacheRequest(&cache)) || FAILED(cache->AddProperty(UIA_ControlTypePropertyId)) ||
        FAILED(cache->AddProperty(UIA_BoundingRectanglePropertyId)) || FAILED(cache->AddProperty(UIA_IsOffscreenPropertyId)) ||
        FAILED(cache->put_AutomationElementMode(AutomationElementMode_None)) ||
        FAILED(root->FindAllBuildCache(TreeScope_Descendants, all.Get(), cache.Get(), &tree)) || !tree)
        return false;
    int count = 0;
    if (FAILED(tree->get_Length(&count)) || count <= 0 || count > 1500)
        return false;
    vector<pair<int, int>> blocks;
    int usable = 0;
    auto reserve = [&](RECT r) {
        blocks.emplace_back(g.major(r, false), g.major(r, true));
    };
    RECT trayRect{};
    HWND trayWnd = FindWindowExW(job.shell, nullptr, L"TrayNotifyWnd", nullptr);
    if (trayWnd && IsWindowVisible(trayWnd) && GetWindowRect(trayWnd, &trayRect))
        reserve(trayRect);
    for (int i = 0; i < count; ++i)
    {
        ComPtr<IUIAutomationElement> item;
        CONTROLTYPEID type;
        RECT r{}, clip{};
        BOOL off;
        if (FAILED(tree->GetElement(i, &item)) || !item || FAILED(item->get_CachedControlType(&type)) ||
            FAILED(item->get_CachedBoundingRectangle(&r)) || FAILED(item->get_CachedIsOffscreen(&off)))
            return false;
        if (off || !IntersectRect(&clip, &g.bar, &r))
            continue;
        int width = g.major(clip, true) - g.major(clip, false);
        bool container = type == UIA_PaneControlTypeId || type == UIA_WindowControlTypeId ||
                         type == UIA_ToolBarControlTypeId || type == UIA_ListControlTypeId ||
                         type == UIA_GroupControlTypeId || type == UIA_CustomControlTypeId;
        if (container && width > g.px(330))
            continue;
        if (!container && width >= g.px(14) && !IntersectRect(&r, &clip, &trayRect))
            ++usable;
        reserve(clip);
    }
    if (usable < 2)
        return false;
    g.choose(blocks);
    job.measured = true;
    return g.last > g.first;
}
Probe request;
std::atomic<bool> complete;
bool pending, invalidated, retryMeasure;
unsigned epoch;
HWND shell, strip, fly;
Gap space;
HWINEVENTHOOK structureHook, locationHook;
U checkedAt;
DWORD WINAPI worker(void *)
{
    // The UI thread never waits for shell providers. Exactly one in-flight
    // probe, with no window handles or automation objects retained by COM.
    HRESULT hr = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    if (SUCCEEDED(hr))
    {
        try { inspect(request); }
        catch (...) { request.gap.first = request.gap.last = 0; }
        CoUninitialize();
    }
    HWND recipient = request.owner;
    complete.store(true, std::memory_order_release);
    PostMessageW(recipient, ready, 0, 0);
    return 0;
}

struct Slot
{
    int kind, x, y, w, h, part; // part 1/2 is the first/second value in a pair.
    bool alignedTemp = false;
};
struct Plan
{
    int width{}, height{}, style{}, count{};
    Slot cells[12]{};
    void add(int k, int x, int y, int w, int h, int part = 0)
    {
        cells[count++] = {k, x, y, w, h, part};
    }
    int hit(int x, int y) const
    {
        for (int i = 0; i < count; ++i)
        {
            const auto &c = cells[i];
            if (x >= c.x && x < c.x + c.w && y >= c.y && y < c.y + c.h)
                return c.kind;
        }
        return -1;
    }
};
int order[6], allOrder[6], amount;
void setOrder(int mask)
{
    int digits = cfg.taskOrder, used = 0;
    for (int i = 5; i >= 0; --i)
    {
        int k = digits % 10 - 1;
        if (k < 0 || k >= 6 || (used & (1 << k)))
            break;
        allOrder[i] = k;
        used |= 1 << k;
        digits /= 10;
    }
    amount = 0;
    for (int i = 0; i < 6; i++)
    {
        if (used != 63 || digits)
            allOrder[i] = i;
        int k = allOrder[i];
        if (mask & (1 << k))
            order[amount++] = k;
    }
}
int moveFirst(int k)
{
    int value = k + 1;
    for (int i : allOrder)
        if (i != k)
            value = value * 10 + i + 1;
    return value;
}
bool paired(int k)
{
    return k == 0 || k == 3 || k == 5;
}
Plan arrange(const Gap &g, int style)
{
    Plan p;
    int room = g.dip(g.last - g.first) - 2;
    int thick = g.dip(g.thickness()) - 4;
    if (!amount || thick < 19)
        return p;
    if (g.vertical)
    {
        if (thick < 43)
            return p;
        p.width = min(thick, 90);
        p.style = style;
        for (int i = 0; i < amount && p.height + 44 <= room; ++i)
        {
            int k = order[i];
            if (k == 3 && !cfg.taskTemperature)
            {
                int h = p.height + 88 <= room ? 44 : 22;
                p.add(k, 0, p.height, p.width, h, 1);
                p.add(k, 0, p.height + h, p.width, h, 2);
                p.height += 2 * h;
            }
            else
            {
                p.add(k, 0, p.height, p.width, 44);
                p.height += 44;
            }
        }
        return p;
    }
    if (style == 1 && thick < 30)
        style = 0;
    p.style = style;
    p.height = min(thick, style == 1 ? 38 : 32);
    int x = 1;
    for (int n = 0; n < amount; ++n)
    {
        int k = order[n];
        // Temperatures share one position in the item order. In a tight gap
        // stack the pair instead of substituting whichever sensor is online.
        if (k == 3)
        {
            bool both = cfg.taskTemperature == 0;
            bool aligned = both && style == 1 && p.count >= 2 &&
                           p.cells[p.count-2].kind == 1 && p.cells[p.count-1].kind == 2 &&
                           p.cells[p.count-2].x == p.cells[p.count-1].x;
            int available = room - x - 4;
            int w = aligned ? 52 : min(76, available);
            if (available < (aligned ? 52 : 66))
                break;
            if (both && style != 1 && available >= 144)
            {
                // Leave room for one thermometer on the leading side of
                // the pair without increasing the width of the group.
                p.add(k, x, 0, 78, p.height, 1);
                p.add(k, x + 78, 0, 66, p.height, 2);
                x += 144;
                continue;
            }
            if (both && p.height < 26)
            {
                p.add(k, x, 0, w / 2, p.height, 1);
                p.add(k, x + w / 2, 0, w - w / 2, p.height, 2);
            }
            else if (both)
            {
                int half = p.height / 2;
                p.add(k, x, 0, w, half, 1);
                p.add(k, x, half, w, p.height - half, 2);
                p.cells[p.count-1].alignedTemp = p.cells[p.count-2].alignedTemp = aligned;
            }
            else
                p.add(k, x, 0, w, p.height);
            x += w;
            continue;
        }
        bool pair = paired(k);
        // Keep the column origins fixed even as values grow from 1 to 100%.
        int w = style == 0 ? (k == 0 ? 112 : k == 5 ? 122 : 76)
                          : style == 1 ? (k == 0 ? 102 : k == 5 ? 68 : 76)
                                       : (k == 0 ? 66 : k == 5 ? 116 : 74);
        if (x + w + 4 > room)
        {
            if (!n && room >= 76)
            {
                p.style = 2;
                p.add(k, x, 0, min(room - 8, 86), p.height);
                x += p.cells[0].w;
            }
            break;
        }
        if (style == 1 && (pair || (n + 1 < amount && !paired(order[n + 1]))))
        {
            int half = p.height / 2;
            p.add(k, x, 0, w, half, pair ? 1 : 0);
            int lower = pair ? k : order[++n];
            p.add(lower, x, half, w, p.height - half, pair ? 2 : 0);
        }
        else
            p.add(k, x, 0, w, p.height);
        x += w;
    }
    p.width = x + 1;
    return p;
}
Plan visible;
struct Value
{
    W caption, value, secondary, detail;
    int fill = -1;
    DWORD ink{};
};
W compactRate(double b)
{
    if (!cfg.net)
        return L"—";
    const wchar_t *u = L"KMG";
    b /= 1024;
    while (b >= 999.5 && u[1])
    {
        b /= 1024;
        ++u;
    }
    wchar_t text[32];
    swprintf_s(text, b > 0 && b < 10 ? L"%.1f%c" : L"%.0f%c", b, *u);
    return text;
}
W compactCount(U v)
{
    if (v < 10000)
        return to_wstring(v);
    wchar_t buf[32];
    if (v < 99950) swprintf_s(buf, L"%.1fk", v / 1000.);
    else if (v < 999500) swprintf_s(buf, L"%.0fk", v / 1000.);
    else swprintf_s(buf, L"%.1fM", v / 1000000.);
    return buf;
}
Value reading(int k, Theme t, int part = 0)
{
    const auto &s = sensors::latest;
    Value v;
    v.caption = XiText::shortMetrics[k]();
    v.ink = t.accent[k % 3];
    if (k == 0)
    {
        v.value = compactRate(perf.tx);
        v.secondary = compactRate(perf.rx);
        v.detail = cfg.net ? L"↓ " + speed(perf.rx) + L"   ↑ " + speed(perf.tx) : XiText::disabled();
        v.fill = cfg.net ? min(100, int(perf.rx / 100000)) : -1;
    }
    else if (k == 5)
    {
        U keys = todayK, clicks = todayM;
        U ms = 0;
        includePending(keys, clicks, ms);
        v.value = cfg.keys ? compactCount(keys) : L"—";
        v.secondary = cfg.mouse ? compactCount(clicks) : L"—";
        v.detail = XiText::keyTotal() + (cfg.keys ? to_wstring(keys) : L"—") + XiText::clickTotal() + (cfg.mouse ? to_wstring(clicks) : L"—");
    }
    else if (k == 3)
    {
        bool gpu = (part ? part : cfg.taskTemperature) == 2;
        int temp = gpu ? s.gpuTemp : s.cpuTemp;
        v.caption = gpu ? L"GPU" : L"CPU";
        v.value = temp < 0 ? L"—" : to_wstring(temp) + L"°";
        if (!part)
        {
            auto format = [](int n) { return n < 0 ? W(L"—") : to_wstring(n) + L"°C"; };
            v.detail = cfg.taskTemperature ? v.caption + L" " + format(temp)
                                          : L"CPU " + format(s.cpuTemp) + L"    GPU " + format(s.gpuTemp);
        }
        v.fill = temp;
        bool onDark = t.bg < 0x808080;
        v.ink = temp >= 85 ? (onDark ? 0xFF9B75 : 0xBB4317) : (onDark ? 0xFFCA77 : 0xA45900);
    }
    else
    {
        int n = k == 1 ? perf.cpu : k == 2 ? s.gpuLoad : perf.ram;
        v.caption = k == 4 ? L"RAM" : XiText::shortMetrics[k]();
        v.fill = n;
        v.value = n < 0 ? L"—" : to_wstring(n) + L"%";
        v.detail = n < 0 ? XiText::missing() : v.value;
    }
    return v;
}

Surface railPixels, cardPixels;
RECT placement, card;
int hot = -1, hoverLine = -1, pressed = -1;
bool showing, wantCard, systemDark;
HWND trackingHost;
U began;
double fromAlpha, currentAlpha;
constexpr UINT_PTR enter = 1, leave = 2, fade = 3;
Theme colors()
{
    return Widget::palette(cfg.taskBackground != 2 || !cfg.theme ? systemDark : dark);
}
// The rail composites premultiplied pixels directly. A small reusable
// grayscale glyph mask keeps the text opaque on every background.
struct StripInk
{
    Surface mask;
    HFONT fonts[6]{};
    int scale{};
    ~StripInk() { reset(); }
    void reset()
    {
        mask.reset();
        for (auto &font : fonts)
        {
            if (font) DeleteObject(font);
            font = nullptr;
        }
        scale = 0;
    }
    bool prepare()
    {
        if (space.dpi != scale)
        {
            reset();
            scale = space.dpi;
        }
        return mask.ensure(space.px(112), space.px(48));
    }
    HFONT get(int index)
    {
        auto &f = fonts[index];
        if (!f)
        {
            const int sizes[]{12,11,11,11,12,10};
            f = CreateFontW(-space.px(sizes[index]),0,0,0,index == 2 ? 400 : 600,0,0,0,DEFAULT_CHARSET,
                0,0,ANTIALIASED_QUALITY,0,index == 2 ? L"Segoe MDL2 Assets" :
                index == 3 || index == 4 ? L"Microsoft YaHei UI" : L"Segoe UI Variable Text");
        }
        return f;
    }
} stripInk;
struct Rail
{
    Surface &s;
    Theme t;
    static void over(DWORD &dst, DWORD rgb, int a)
    {
        if (a <= 0) return;
        if (a >= 255) { dst = rgb | 0xff000000; return; }
        const DWORD b = 255 - a;
        auto channel = [&](int shift) {
            return ((((rgb >> shift) & 255) * a + ((dst >> shift) & 255) * b + 127) / 255) << shift;
        };
        dst = ((a + ((dst >> 24) * b + 127) / 255) << 24) | channel(16) | channel(8) | channel(0);
    }
    void rect(int x, int y, int w, int h, double radius, DWORD rgb, int alpha)
    {
        int l = space.px(x), r = space.px(x+w), top = space.px(y), bottom = space.px(y+h);
        double d = min(radius * space.dpi / 96., min(r-l,bottom-top) / 2.);
        for (int j=max(0,top); j<min(s.h,bottom); ++j)
        {
            auto *row = s.pixel + j*s.w;
            double dy = max(0., d - (min(j-top,bottom-1-j) + .5));
            double cut = d - sqrt(max(0., d*d - dy*dy));
            for (int i=max(l+int(cut),0); i<min(r-int(cut),s.w); ++i)
            {
                int a = min(i-l,r-1-i) == int(cut) ? int(alpha * (1.+int(cut)-cut)) : alpha;
                over(row[i],rgb,a);
            }
        }
    }
    void text(const W &v, int x, int y, int w, int h, int font, DWORD color, UINT align=DT_LEFT)
    {
        auto &m = stripInk.mask;
        int l=space.px(x), top=space.px(y);
        int width=min({space.px(x+w)-l, s.w-l, m.w}), height=min({space.px(y+h)-top, s.h-top, m.h});
        if (width<=0 || height<=0 || l<0 || top<0) return;
        RECT box{0,0,width,height};
        auto old=SelectObject(m.dc,stripInk.get(font));
        SIZE measured{};
        if (font<=1 && GetTextExtentPoint32W(m.dc,v.c_str(),int(v.size()),&measured) && measured.cx>width)
            SelectObject(m.dc,stripInk.get(5));
        SetBkMode(m.dc,TRANSPARENT);
        SetTextColor(m.dc,RGB(255,255,255));
        PatBlt(m.dc,0,0,width,height,BLACKNESS);
        DrawTextW(m.dc,v.c_str(),-1,&box,DT_SINGLELINE|DT_VCENTER|DT_NOPREFIX|align);
        SelectObject(m.dc,old);
        GdiFlush();
        for (int j=0; j<height; ++j)
        {
            auto *row=s.pixel+(top+j)*s.w+l, *src=m.pixel+j*m.w;
            for (int i=0; i<width; ++i)
                if (src[i] & 255) over(row[i],color,src[i]&255);
        }
    }
};
constexpr UINT_PTR glow = 4;
double highlight[6]{}, initialLight[6]{};
int targetLight = -1;
U lightStart;
void paintStrip();
void lightFrame(bool finish=false)
{
    double t = finish ? 1. : min(1., (GetTickCount64()-lightStart)/150.);
    for (int i=0;i<6;++i)
        highlight[i]=initialLight[i]+((i==targetLight?1.:0.)-initialLight[i])*Widget::smooth(t);
    if (t>=1 && strip) KillTimer(strip,glow);
    paintStrip();
}
void changeLight()
{
    int next = hot>=0 ? hot : hoverLine;
    if (next==targetLight) { paintStrip(); return; }
    targetLight=next;
    copy_n(highlight,6,initialLight);
    lightStart=GetTickCount64();
    if (!strip || !Widget::enabled() || !SetTimer(strip,glow,16,nullptr)) lightFrame(true);
}
void clearLight()
{
    if (strip) KillTimer(strip,glow);
    targetLight=-1;
    fill_n(highlight,6,0.);
}
// One warm group, even if either sensor is unavailable. Reuse the
// existing MDL2 glyph mask and keep the load columns' hit areas separate.
void drawTemperature(Rail &p, const Slot &c, const Value &v)
{
    const int x=c.x, y=c.y, w=c.w, h=c.h;
    const bool dark = p.t.bg < 0x808080;
    const DWORD ink = dark ? 0xFFCA77 : 0xA45900;
    const DWORD number = v.fill < 0 ? p.t.muted :
        v.fill >= 85 ? (dark ? 0xFFA493 : 0xBA311B) : ink;
    const bool stacked = c.part && h < visible.height && !space.vertical;
    const bool gauge = visible.style==2 && !stacked && !space.vertical;
    W value = v.value;
    if (space.vertical || w < 44 || (!c.part && visible.style == 1))
    {
        int half = h/2;
        int marker = w>=42 && h>=28 ? 12 : 0;
        int left = x + max(0,(w-24-marker)/2);
        if (marker) p.text(L"\uE9CA",left,y,marker,half,2,ink,DT_CENTER);
        p.text(v.caption,left+marker,y,24,half,h<30 ? 5 : 1,ink,DT_CENTER);
        if (w>=44 && v.fill>=0) value+=L"C";
        p.text(value,x,y+half,w,h-half,h<30 ? 5 : 0,number,DT_CENTER);
        return;
    }
    int line = gauge ? h-6 : h;
    // A two-line pair shares one icon. Draw it after the lower hover fill.
    bool lead = stacked || c.part != 2;
    if (lead && (!stacked || c.part==2))
        p.text(L"\uE9CA",x+3,stacked ? 0 : y,13,stacked ? visible.height : line,2,ink,DT_CENTER);
    if (c.alignedTemp)
    {
        if (v.fill>=0) value+=L"C";
        p.text(value,x+16,y,w-17,h,0,number,DT_CENTER);
        return;
    }
    int label = lead ? 17 : 5;
    // Retain the degree symbol even in the narrow fallback. Use the full
    // unit where three digits and the suffix fit without moving the label.
    if (w-label-28>=31 && v.fill>=0) value+=L"C";
    p.text(v.caption,x+label,y,24,line,1,ink,DT_CENTER);
    p.text(value,x+label+27,y,w-label-28,line,1,number);
    if (gauge)
    {
        int row=y+h-6, length=w-label-6;
        p.rect(x+label,row,length,3,1.5,p.t.fg,32);
        if (v.fill>0) p.rect(x+label,row,clamp(v.fill*length/100,1,length),3,1.5,number,255);
    }
}
void drawSlot(Rail &p, const Slot &c)
{
    const int k=c.kind, x=c.x, y=c.y, w=c.w, h=c.h;
    auto v=reading(k,p.t,c.part);
    DWORD ink=Widget::mix(p.t.muted,v.ink, k==0?220:136);
    if (highlight[k]>0 || pressed==k)
        p.rect(x+1,y+1,w-2,h-2,5,p.t.fg,pressed==k?44:int(24*highlight[k]));
    if (k==3) return drawTemperature(p,c,v);
    if (space.vertical)
    {
        int half = h / 2;
        p.text(W(XiText::shortMetrics[k]()),x,y,w,half,h < 44 ? 5 : 3,ink,DT_CENTER);
        p.text(v.value,x,y+half,w,h-half,h < 44 ? 5 : 0,p.t.fg,DT_CENTER);
        return;
    }
    bool gauge=visible.style==2 && h==visible.height;
    if (gauge && k!=5)
    {
        int length=w-16, row=y+h-6;
        p.rect(x+8,row,length,3,1.5,p.t.fg,32);
        if (v.fill>0) p.rect(x+8,row,clamp(v.fill*length/100,1,length),3,1.5,ink,255);
    }
    if (k==5 || (k==0 && !gauge))
    {
        int step=c.part?w:w/2;
        for (int j=0;j<2;j++)
        {
            if (c.part && c.part!=j+1) continue;
            int l=x+step*(c.part?0:j)+6;
            p.text(k ? (j?L"\uE962":L"\uE765") : (j?L"\uE896":L"\uE898"),
                   l,y,13,h,2,p.t.accent[j?2:0],DT_CENTER);
            W value=j?v.secondary:v.value;
            if (!k && c.part && cfg.net)
            {
                double rate=j?perf.rx:perf.tx;
                value=rate>=999.95*1048576 ? compactRate(rate)+L"/s" : speed(rate);
            }
            p.text(value,l+16,y,step-23,h,c.part && !k?1:0,p.t.fg);
        }
        return;
    }
    W title=k==0?L"↓":v.caption;
    W value=k==0?v.secondary:v.value;
    if (visible.style==1 && h==visible.height)
    {
        p.text(title,x,y,w,h/2,1,ink,DT_CENTER);
        p.text(value,x,y+h/2-1,w,h/2+1,0,p.t.fg,DT_CENTER);
        return;
    }
    int field=k==0?13:25, line=gauge?h-6:h;
    p.text(title,x+7,y,field,line,1,ink,DT_CENTER);
    p.text(value,x+7+field+4,y,w-field-13,line,gauge?1:0,p.t.fg);
}
void showLayer(HWND h, Surface &s, RECT r, int opacity)
{
    POINT dst{r.left, r.top}, zero{};
    SIZE size{s.w, s.h};
    BLENDFUNCTION blend{AC_SRC_OVER, 0, BYTE(clamp(opacity, 0, 255)), AC_SRC_ALPHA};
    if (!UpdateLayeredWindow(h, nullptr, &dst, &size, s.dc, &zero, 0, &blend, ULW_ALPHA))
        return;
    // Do not raise a refresh above an open system flyout or context menu.
    POINT mid{dst.x + size.cx / 2, dst.y + size.cy / 2};
    if (!IsWindowVisible(h) || (h == strip && GetAncestor(WindowFromPoint(mid), GA_ROOT) == shell))
        SetWindowPos(h, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
}
void paintStrip()
{
    if (!visible.count)
        return;
    auto &s = railPixels;
    if (!s.ensure(space.px(visible.width), space.px(visible.height)))
        return;
    Theme t = colors();
    if (!stripInk.prepare()) return;
    Rail p{s,t};
    // Alpha 1 keeps gaps clickable in a layered window. No panel fill or stroke.
    fill_n(s.pixel,s.w*s.h,systemDark ? 0x01000000u : 0x01010101u);
    if (cfg.taskBackground)
        p.rect(0,0,visible.width,visible.height,cfg.taskBackground==1?7:10,t.bg,
               cfg.taskBackground==1?64:MulDiv(cfg.taskOpacity,255,100));
    if (paused)
        p.text(XiText::paused(),0,0,visible.width,visible.height,4,t.muted,DT_CENTER);
    else
        for (int i=0; i<visible.count; ++i)
        {
            const Slot &c=visible.cells[i];
            if (cfg.taskSeparators && i && c.y==0 && !(c.kind==3 && c.part==2))
                p.rect(c.x,(visible.height-14)/2,1,14,.5,t.fg,47);
            drawSlot(p,c);
        }
    if (strip) showLayer(strip,s,placement,255);
}
constexpr int cardW = 290, rowH = 36, firstRow = 42;
int cardHeight() { return firstRow + amount * rowH + 35; }
void paintCard()
{
    auto &s = cardPixels;
    if (!s.ensure(space.px(cardW), space.px(cardHeight())))
        return;
    Theme t = colors();
    Painter p{s, t, space.dpi};
    fill_n(s.pixel, s.w * s.h, t.bg);
    p.mark(15, 21);
    p.pill(209, 18, 6, 6, 3, paused ? t.muted : t.accent[2]);
    p.cn(XiText::overview(), 45, 7, 110, 28, 14, t.fg, 600, DT_LEFT);
    p.cn(paused ? XiText::paused() : XiText::recording(), 221, 7, 55, 28, 12, t.muted, 400, DT_LEFT);
    for (int i = 0; i < amount; ++i)
    {
        int k = order[i], top = firstRow + rowH * i;
        Value v = reading(k, t);
        GdiFlush();
        if (hoverLine == k || (hoverLine < 0 && hot == k))
            p.pill(7, top, cardW - 14, rowH - 1, 7, Widget::mix(t.bg, v.ink, 23));
        p.pill(17, top + 12, 3, 12, 1.5, v.ink);
        p.cn(XiText::shortMetrics[k](), 29, top, 50, rowH, 12, t.muted, 500, DT_LEFT);
        if ((k == 1 || k == 2 || k == 4) && v.fill >= 0)
        {
            GdiFlush();
            p.pill(93, top + 16, 98, 4, 2, Widget::mix(t.bg, v.ink, 40));
            if (v.fill)
                p.pill(93, top + 16, clamp(v.fill * 98 / 100, 1, 98), 4, 2, v.ink);
        }
        p.cn(v.detail, 73, top, 198, rowH, 12, t.fg, 600, DT_RIGHT);
    }
    p.cn(XiText::taskbarHint(), 8, cardHeight() - 32, cardW - 16, 27, 11, t.muted);
    Widget::corners(s, space.px(cfg.corners), t.edge);
}
void showCardFrame()
{
    if (!fly || !cardPixels.bmp || currentAlpha <= 0)
        return;
    RECT pos = card;
    int d = int((1 - currentAlpha) * space.px(6));
    if (space.vertical)
        pos.left += pos.left > placement.left ? -d : d;
    else
        pos.top += pos.top > placement.top ? -d : d;
    showLayer(fly, cardPixels, pos, int(255 * currentAlpha));
}
void hideCard()
{
    if (strip)
    {
        KillTimer(strip, enter);
        KillTimer(strip, leave);
        KillTimer(strip, fade);
    }
    wantCard = false;
    currentAlpha = 0;
    hoverLine = -1;
    if (fly)
        ShowWindow(fly, SW_HIDE);
    cardPixels.reset();
}
void animateCard(bool open)
{
    if (open == wantCard || !strip)
        return;
    if (open)
    {
        MONITORINFO mi{sizeof(mi)};
        if (!GetMonitorInfoW(MonitorFromWindow(strip, MONITOR_DEFAULTTONEAREST), &mi))
            return;
        auto a = mi.rcWork;
        int w = space.px(cardW), h = space.px(cardHeight()), margin = space.px(8);
        if (a.right - a.left < w + margin * 2 || a.bottom - a.top < h + margin * 2)
            return;
        int x = (placement.left + placement.right - w) / 2;
        int y = (placement.top + placement.bottom - h) / 2;
        if (space.vertical)
            x = x < a.left ? space.bar.right + margin : space.bar.left - w - margin;
        else
            y = y < a.top ? space.bar.bottom + margin : space.bar.top - h - margin;
        x = clamp(x, int(a.left + margin), int(a.right - margin - w));
        y = clamp(y, int(a.top + margin), int(a.bottom - margin - h));
        card = {x, y, x + w, y + h};
        paintCard();
    }
    wantCard = open;
    fromAlpha = currentAlpha;
    began = GetTickCount64();
    if (Widget::enabled() && SetTimer(strip, fade, 15, nullptr))
        return;
    if (!open)
        hideCard();
    else
    {
        currentAlpha = 1;
        showCardFrame();
    }
}
void hide()
{
    hideCard();
    if (strip)
        ShowWindow(strip, SW_HIDE);
    clearLight();
    hot = pressed = -1;
    trackingHost = nullptr;
    showing = false;
    visible = {};
}
// Transient overlays can cover every monitor. Test only a foreground
// candidate covering this surface's own display, and never inspect its title.
constexpr UINT_PTR confirmFull = 8;
bool captureOverlay(const W &name, const wchar_t *exe, LONG_PTR ex)
{
    if (ex & (WS_EX_NOACTIVATE | WS_EX_TRANSPARENT))
        return true;
    if ((ex & WS_EX_LAYERED) && (ex & WS_EX_TOOLWINDOW))
        return true;
    W cls = name;
    if (!cls.empty())
        CharLowerBuffW(cls.data(), DWORD(cls.size()));
    for (auto part : {L"screensnip", L"snipping", L"screenshot", L"screencapture", L"screencut",
                      L"snapshotwnd", L"captureoverlay", L"snapwindow"})
        if (cls.find(part) != W::npos)
            return true;
    for (auto app : {L"ScreenClippingHost.exe", L"SnippingTool.exe", L"ScreenSketch.exe",
                     L"Snipaste.exe", L"ShareX.exe", L"PixPin.exe", L"QQScreenShot.exe",
                     L"WeChatScreenshot.exe", L"ScreenCapture.exe"})
        if (!_wcsicmp(app, exe))
            return true;
    if (ex & (WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_TOPMOST))
        for (auto app : {L"WeChat.exe", L"Weixin.exe", L"WeChatAppEx.exe", L"QQ.exe", L"TIM.exe"})
            if (!_wcsicmp(app, exe))
                return true;
    return false;
}
struct FullGate
{
    HWND candidate{};
    U since{};
    bool ready(HWND h, U now)
    {
        if (candidate != h)
        {
            candidate = h;
            since = now;
        }
        return h && now - since >= 380;
    }
} gate;
bool coversBarDisplay(RECT frame, RECT monitor, bool sameMonitor)
{
    return sameMonitor && frame.left <= monitor.left && frame.right >= monitor.right &&
           frame.top <= monitor.top && frame.bottom >= monitor.bottom;
}
HWND fullscreenCandidate(HWND host)
{
    HWND h = GetForegroundWindow();
    if (!host || !h || h == shell || h == wnd || h == GetDesktopWindow() || h == GetShellWindow() ||
        !IsWindowVisible(h) || IsIconic(h))
        return nullptr;
    auto monitor = MonitorFromWindow(host, MONITOR_DEFAULTTONEAREST);
    MONITORINFO m{sizeof(m)};
    RECT r{};
    if (!GetMonitorInfoW(monitor, &m) || !GetWindowRect(h, &r) ||
        !coversBarDisplay(r, m.rcMonitor, MonitorFromWindow(h, MONITOR_DEFAULTTONULL) == monitor))
        return nullptr;
    wchar_t cls[128]{};
    GetClassNameW(h, cls, 128);
    if (!wcscmp(cls, L"WorkerW") || !wcscmp(cls, L"Progman"))
        return nullptr;
    // Resolve the executable once per process while it remains foreground.
    static DWORD previous;
    static W image;
    DWORD id = 0;
    GetWindowThreadProcessId(h, &id);
    if (previous != id)
    {
        previous = id;
        image.clear();
        if (HANDLE proc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, id))
        {
            wchar_t path[1024];
            DWORD n = ARRAYSIZE(path);
            if (QueryFullProcessImageNameW(proc, 0, path, &n))
            {
                auto base = wcsrchr(path, L'\\');
                image = base ? base + 1 : path;
            }
            CloseHandle(proc);
        }
    }
    return captureOverlay(cls, image.c_str(), GetWindowLongPtrW(h, GWL_EXSTYLE)) ? nullptr : h;
}
bool shouldHide()
{
    HWND h = cfg.taskHide ? fullscreenCandidate(shell) : nullptr;
    bool changed = h != gate.candidate;
    bool result = gate.ready(h, GetTickCount64());
    if (changed && wnd)
    {
        KillTimer(wnd, confirmFull);
        if (h)
            SetTimer(wnd, confirmFull, 400, nullptr);
    }
    return result;
}
bool createHost();
void redraw()
{
    if (locked || asleep || screenOff || space.last <= space.first)
    {
        if (showing)
            hide();
        return;
    }
    auto p = arrange(space, cfg.taskStyle);
    if (!p.count || !createHost())
    {
        hide();
        return;
    }
    int w = space.px(p.width), h = space.px(p.height);
    int x = space.vertical ? space.bar.left + (space.thickness() - w) / 2 : space.last - w;
    int y = space.vertical ? space.last - h : space.bar.top + (space.thickness() - h) / 2;
    if (taskBenchmark)
        x = GetSystemMetrics(SM_XVIRTUALSCREEN) + GetSystemMetrics(SM_CXVIRTUALSCREEN) + 128;
    RECT next{x, y, x + w, y + h};
    if (!EqualRect(&next, &placement))
    {
        hideCard();
        clearLight();
        hot = -1;
    }
    placement = next;
    visible = p;
    showing = true;
    paintStrip();
    if (wantCard)
    {
        paintCard();
        showCardFrame();
    }
}

void schedule()
{
    if (!cfg.taskbar || (testing && !taskBenchmark) || invalidated)
        return;
    invalidated = true;
    ++epoch;
    // Keep the last valid frame until the replacement gap is available.
    // Real geometry changes and auto-hide still take effect in update().
    if (!SetTimer(wnd, rescan, 160, nullptr))
    {
        invalidated = false;
        checkedAt = 0;
    }
}
void CALLBACK shellChange(HWINEVENTHOOK, DWORD, HWND h, LONG, LONG, DWORD, DWORD)
{
    if (h && (h == shell || IsChild(shell, h)))
        schedule();
}
void unhook()
{
    if (structureHook)
        UnhookWinEvent(structureHook);
    if (locationHook)
        UnhookWinEvent(locationHook);
    structureHook = locationHook = nullptr;
}
void bindShell(HWND next)
{
    unhook();
    shell = next;
    retryMeasure = false;
    space = {};
    ++epoch;
    checkedAt = 0;
    if (showing)
        hide();
    DWORD pid = 0;
    if (shell && GetWindowThreadProcessId(shell, &pid) && pid)
    {
        constexpr DWORD flags = WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS;
        structureHook = SetWinEventHook(EVENT_OBJECT_CREATE, EVENT_OBJECT_REORDER, nullptr, shellChange, pid, 0, flags);
        locationHook = SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, nullptr, shellChange,
                                       pid, 0, flags);
    }
}
bool geometry(HWND bar, RECT &r)
{
    if (!bar || !IsWindowVisible(bar) || !GetWindowRect(bar, &r))
        return false;
    MONITORINFO m{sizeof(m)};
    RECT visiblePart{};
    if (!GetMonitorInfoW(MonitorFromWindow(bar, MONITOR_DEFAULTTONEAREST), &m) ||
        !IntersectRect(&visiblePart, &m.rcMonitor, &r))
        return false;
    return visiblePart.right - visiblePart.left >= r.right - r.left - 3 &&
           visiblePart.bottom - visiblePart.top >= r.bottom - r.top - 3;
}
void update(bool force = false)
{
    if (!cfg.taskbar || (testing && !taskBenchmark))
        return;
    if (!IsWindow(shell))
        bindShell(FindWindowW(L"Shell_TrayWnd", nullptr));
    RECT rect;
    if (!geometry(shell, rect) || locked || asleep || screenOff || shouldHide())
    {
        if (showing)
            hide();
        return;
    }
    if (!EqualRect(&rect, &space.bar) && space.last > space.first)
    {
        space = {};
        ++epoch;
        checkedAt = 0;
        hide();
    }
    if (invalidated)
        return;
    U now = GetTickCount64();
    if (pending && complete.load(std::memory_order_acquire))
    {
        pending = false;
        if (request.generation == epoch && request.shell == shell && EqualRect(&rect, &request.gap.bar))
        {
            // An unavailable automation tree during a shell transition is not
            // evidence the gap closed. Retry once; a measured full bar wins.
            if (!request.measured && showing && !retryMeasure)
            {
                retryMeasure = true;
                schedule();
                return;
            }
            retryMeasure = false;
            space = request.gap;
        }
        else
            force = true;
    }
    // Structural changes trigger an immediate refresh. A much slower check
    // handles shell versions that do not expose every XAML layout event.
    if (!pending && (force || !checkedAt || now - checkedAt >= (cfg.low ? 30000 : 10000)))
    {
        checkedAt = now;
        request = {wnd, shell, epoch};
        request.gap.bar = rect;
        request.gap.vertical = rect.bottom - rect.top > rect.right - rect.left;
        request.gap.dpi = max(96, int(GetDpiForWindow(shell)));
        complete.store(false, std::memory_order_relaxed);
        pending = QueueUserWorkItem(worker, nullptr, WT_EXECUTEDEFAULT) != FALSE;
        if (pending && taskBenchmark)
        {
            static ULONG_PTR probes;
            SetPropW(wnd, L"Xi.Taskbar.Probes", reinterpret_cast<HANDLE>(++probes));
        }
    }
    redraw();
}
void shutdown()
{
    KillTimer(wnd, confirmFull);
    gate = {};
    KillTimer(wnd, rescan);
    invalidated = false;
    bindShell(nullptr);
    hide();
    if (fly)
        DestroyWindow(fly);
    if (strip)
        DestroyWindow(strip);
    strip = fly = nullptr;
    railPixels.reset();
    stripInk.reset();
}
void configure()
{
    if (!cfg.taskbar)
    {
        if (strip || shell || invalidated)
            shutdown();
        return;
    }
    DWORD light = 1, size = sizeof(light);
    RegGetValueW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize",
                 L"SystemUsesLightTheme", RRF_RT_REG_DWORD, nullptr, &light, &size);
    systemDark = !light;
    clearLight();
    hot = pressed = -1;
    setOrder(cfg.taskItems);
    hideCard();
    update(true);
}
void command(int id)
{
    if (id == 20)
        save(L"Taskbar", !cfg.taskbar);
    else if (id >= 21 && id <= 23)
        save(L"TaskStyle", id - 21);
    else if (id >= 24 && id < 30)
    {
        int items = cfg.taskItems ^ (1 << (id - 24));
        if (!items)
            return;
        save(L"TaskItems", items);
    }
    else if (id >= 31 && id <= 36)
        save(L"TaskOrder", moveFirst(id - 31));
    else if (id == 37)
        save(L"TaskOrder", 123456);
    else if (id >= 38 && id <= 40)
        save(L"TaskTemperature", id - 38);
    else if (id == 30)
        save(L"TaskHideFullscreen", !cfg.taskHide);
    else
        return;
    PostMessageW(wnd, reload, 0, 0);
}
void appendMenu(HMENU parent)
{
    HMENU m = CreatePopupMenu();
    if (!m)
        return;
    AppendMenuW(m, cfg.taskbar ? MF_CHECKED : 0, 20, XiText::showTaskbar());
    AppendMenuW(m, MF_SEPARATOR, 0, nullptr);
    for (int i = 0; i < 3; i++)
        AppendMenuW(m, i == cfg.taskStyle ? MF_CHECKED : 0, 21 + i, XiText::styles[i]());
    AppendMenuW(m, MF_SEPARATOR, 0, nullptr);
    for (int i = 0; i < 6; i++)
    {
        UINT flags = cfg.taskItems & (1 << i) ? MF_CHECKED : 0;
        AppendMenuW(m, flags | (cfg.taskItems == (1 << i) ? MF_GRAYED : 0), 24 + i, XiText::metrics[i]());
    }
    if (HMENU temperature = CreatePopupMenu())
    {
        for (int i = 0; i < 3; ++i)
            AppendMenuW(temperature, i == cfg.taskTemperature ? MF_CHECKED : 0, 38 + i, XiText::temperatureOptions[i]());
        AppendMenuW(m, MF_POPUP | ((cfg.taskItems & 8) ? 0 : MF_GRAYED), (UINT_PTR)temperature, XiText::temperatureDisplay());
    }
    HMENU sortMenu = CreatePopupMenu();
    if (sortMenu)
    {
        setOrder(cfg.taskItems);
        for (int k : allOrder)
            AppendMenuW(sortMenu, k == allOrder[0] ? MF_CHECKED : 0, 31 + k, XiText::metrics[k]());
        AppendMenuW(sortMenu, MF_SEPARATOR, 0, nullptr);
        AppendMenuW(sortMenu, 0, 37, XiText::resetOrder());
        AppendMenuW(m, MF_POPUP, (UINT_PTR)sortMenu, XiText::moveFirst());
    }
    AppendMenuW(m, MF_SEPARATOR, 0, nullptr);
    AppendMenuW(m, cfg.taskHide ? MF_CHECKED : 0, 30, XiText::hideFullscreen());
    AppendMenuW(parent, MF_POPUP | (storageBusy() ? MF_GRAYED : 0), (UINT_PTR)m, XiText::taskbar());
}
int hit(HWND h, LPARAM l)
{
    int x = space.dip((short)LOWORD(l)), y = space.dip((short)HIWORD(l));
    if (h == strip)
        return visible.hit(x, y);
    int i = (y - firstRow) / rowH;
    return y >= firstRow && i < amount ? order[i] : -1;
}
LRESULT CALLBACK hostProc(HWND h, UINT msg, WPARAM wp, LPARAM lp)
{
    if (msg == WM_MOUSEACTIVATE)
        return MA_NOACTIVATE;
    if (msg == WM_ERASEBKGND)
        return 1;
    if (!showing || !cfg.taskbar)
        return DefWindowProcW(h, msg, wp, lp);
    switch (msg)
    {
    case WM_SETCURSOR:
        if (LOWORD(lp)==HTCLIENT)
        {
            POINT p{};
            GetCursorPos(&p);
            ScreenToClient(h,&p);
            SetCursor(LoadCursorW(nullptr,hit(h,MAKELPARAM(p.x,p.y))>=0 ? IDC_HAND : IDC_ARROW));
            return TRUE;
        }
        return DefWindowProcW(h,msg,wp,lp);
    case WM_MOUSEMOVE:
    {
        KillTimer(strip, leave);
        int k = hit(h, lp);
        if (trackingHost != h)
        {
            if (h == strip && !wantCard)
                SetTimer(strip, enter, 260, nullptr);
            TRACKMOUSEEVENT e{sizeof(e), TME_LEAVE, h, 0};
            if (TrackMouseEvent(&e))
                trackingHost = h;
        }
        int &slot = h == strip ? hot : hoverLine;
        if (slot != k)
        {
            slot = k;
            changeLight();
            if (wantCard)
            {
                paintCard();
                showCardFrame();
            }
        }
        return 0;
    }
    case WM_MOUSELEAVE:
        if (trackingHost == h)
            trackingHost = nullptr;
        if (h == strip)
            KillTimer(strip, enter);
        if (h == strip)
            hot = -1;
        else
            hoverLine = -1;
        pressed = -1;
        changeLight();
        SetTimer(strip, leave, 230, nullptr);
        return 0;
    case WM_LBUTTONDOWN:
        pressed = hit(h, lp);
        paintStrip();
        return 0;
    case WM_LBUTTONUP:
    {
        int k = pressed;
        pressed = -1;
        paintStrip();
        if (k >= 0 && k == hit(h, lp) && !storageBusy())
        {
            hideCard();
            center(pages[k]);
        }
        return 0;
    }
    case WM_RBUTTONUP:
        hideCard();
        menu();
        return 0;
    case WM_TIMER:
        if (wp == enter || wp == leave)
        {
            KillTimer(strip, wp);
            POINT pos{};
            HWND target = GetCursorPos(&pos) ? WindowFromPoint(pos) : nullptr;
            if (wp == enter && target == strip)
                animateCard(true);
            else if (wp == leave && target != strip && target != fly)
                animateCard(false);
        }
        if (wp == glow) lightFrame();
        if (wp == fade)
        {
            double t = clamp(double(GetTickCount64() - began) / (wantCard ? 155 : 115), 0., 1.);
            currentAlpha = fromAlpha + ((wantCard ? 1. : 0.) - fromAlpha) * Widget::smooth(t);
            if (t >= 1)
            {
                KillTimer(strip, fade);
                if (!wantCard)
                    hideCard();
            }
            showCardFrame();
        }
        return 0;
    }
    return DefWindowProcW(h, msg, wp, lp);
}
bool createHost()
{
    if (strip && fly)
        return true;
    WNDCLASSW wc{};
    wc.hInstance = GetModuleHandleW(nullptr);
    wc.hCursor = LoadCursor(nullptr, IDC_ARROW);
    wc.lpfnWndProc = hostProc;
    wc.lpszClassName = className;
    if (!RegisterClassW(&wc) && GetLastError() != ERROR_CLASS_ALREADY_EXISTS)
        return false;
    auto create = [&]() {
        return CreateWindowExW(WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOPMOST,
                               className, L"", WS_POPUP, 0, 0, 1, 1, nullptr, nullptr, wc.hInstance, nullptr);
    };
    if (!strip)
        strip = create();
    if (!fly)
        fly = create();
    return strip && fly;
}
} // namespace Taskbar
