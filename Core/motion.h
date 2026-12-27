#pragma once
// The widget is a premultiplied BGRA layer. GDI rasterizes the text at the
// monitor's physical resolution. No bitmap stretching or live blur.
namespace Widget
{
struct Surface
{
    HDC dc = nullptr;
    HBITMAP bmp = nullptr;
    HGDIOBJ original = nullptr;
    DWORD *pixel = nullptr;
    int w = 0, h = 0;
    Surface() = default;
    Surface(const Surface &) = delete;
    ~Surface()
    {
        reset();
    }
    void reset()
    {
        if (bmp)
        {
            SelectObject(dc, original);
            DeleteObject(bmp);
        }
        if (dc)
        {
            DeleteDC(dc);
            dc = nullptr;
        }
        bmp = nullptr;
        pixel = nullptr;
        w = h = 0;
    }
    bool ensure(int width, int height)
    {
        if (width <= 0 || height <= 0)
            return false;
        if (w == width && h == height && pixel)
            return true;
        if (bmp)
        {
            SelectObject(dc, original);
            DeleteObject(bmp);
            bmp = nullptr;
            pixel = nullptr;
        }
        if (!dc)
            dc = CreateCompatibleDC(nullptr);
        if (!dc)
            return false;
        BITMAPINFO info{};
        info.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
        info.bmiHeader.biWidth = width;
        info.bmiHeader.biHeight = -height;
        info.bmiHeader.biPlanes = 1;
        info.bmiHeader.biBitCount = 32;
        bmp = CreateDIBSection(dc, &info, DIB_RGB_COLORS, reinterpret_cast<void **>(&pixel), nullptr, 0);
        if (!bmp)
            return false;
        original = SelectObject(dc, bmp);
        w = width;
        h = height;
        return true;
    }
};
Surface canvas, source, target;
struct Theme
{
    DWORD bg, fg, muted, edge, control, tint, accent[3];
};
Theme palette(bool darkTheme = dark)
{
    if (darkTheme)
        return {0x1F2632, 0xF4F8FF, 0xBDC8DB, 0x4A5362, 0x131B26, 0x354254, {0x74C6FF, 0xBEAAFF, 0x50DBC9}};
    return {0xF8FAFF, 0x152238, 0x51637F, 0xC7D3E7, 0xE6ECF8, 0xFFFFFF, {0x0067C6, 0x7041BA, 0x007969}};
}
DWORD mix(DWORD a, DWORD b, int amount)
{
    constexpr DWORD rb = 0xFF00FF, g = 0x00FF00;
    DWORD i = 256 - amount;
    return ((((a & rb) * i + (b & rb) * amount) >> 8) & rb) | ((((a & g) * i + (b & g) * amount) >> 8) & g);
}
COLORREF color(DWORD v)
{
    return RGB((v >> 16) & 255, (v >> 8) & 255, v & 255);
}
int hot = -1, pressed = -1;
enum Hit
{
    None = -1,
    Pin = 3,
    Center = 4,
    Mode = 5,
    Preferences = 6,
    Body = 7
};
int hit(int x, int y)
{
    if (!expanded)
        return Body;
    if (y < 42)
    {
        if (x >= 12 && x < 204 && y >= 9 && y < 40)
            return (x - 12) / 64;
        if (x >= 251 && x < 293)
            return Pin;
    }
    else if (y >= 193 && y < 234)
    {
        if (x >= 10 && x < 145)
            return Center;
        if (x >= 151 && x < 244)
            return Mode;
        if (x >= 249 && x < 290)
            return Preferences;
    }
    return Body;
}
int hit(LPARAM position)
{
    return hit(MulDiv((short)LOWORD(position), 96, dpi), MulDiv((short)HIWORD(position), 96, dpi));
}
struct Painter
{
    Surface &s;
    Theme t = palette();
    int scaleDpi = dpi;
    int px(int v) const { return MulDiv(v, scaleDpi, 96); }
    void pill(int x, int y, int width, int height, double radius, DWORD c)
    {
        // Coverage is evaluated in device pixels. Keep small gauges clearly
        // separated even at fractional monitor scale factors.
        int l = px(x), top = px(y), r = px(x + width), bt = px(y + height);
        double d = min(radius * scaleDpi / 96., min(r - l, bt - top) / 2.);
        for (int j = max(0, top); j < min(bt, s.h); ++j)
        {
            double dy = max(0., d - (min(j - top, bt - j - 1) + .5));
            double cut = d - sqrt(max(0., d * d - dy * dy));
            int a = max(0, l + (int)cut), b = min(s.w, r - (int)cut);
            if (a >= b)
                continue;
            auto *row = s.pixel + j * s.w;
            int k = int((1. + floor(cut) - cut) * 256);
            row[a] = mix(row[a], c, k);
            row[b - 1] = mix(row[b - 1], c, k);
            if (b > a + 2)
                fill(row + a + 1, row + b - 1, c);
        }
    }
    void text(const W &v, int x, int y, int w, int h, int size, DWORD c, int weight = 400, UINT align = DT_CENTER,
              const wchar_t *family = L"Segoe UI")
    {
        RECT box{px(x), px(y), px(x + w), px(y + h)};
        auto font =
            CreateFontW(-px(size), 0, 0, 0, weight, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, 0, family);
        auto old = SelectObject(s.dc, font);
        SetTextColor(s.dc, color(c));
        SetBkMode(s.dc, TRANSPARENT);
        DrawTextW(s.dc, v.c_str(), -1, &box, align | DT_SINGLELINE | DT_VCENTER | DT_END_ELLIPSIS | DT_NOPREFIX);
        SelectObject(s.dc, old);
        DeleteObject(font);
    }
    void cn(const W &v, int x, int y, int w, int h, int size, DWORD c, int weight = 400, UINT align = DT_CENTER)
    {
        text(v, x, y, w, h, size, c, weight, align, XiText::english ? L"Segoe UI" : L"Microsoft YaHei UI");
    }
    void icon(const W &v, int x, int y, int w, int h, int size, DWORD c)
    {
        text(v, x, y, w, h, size, c, 400, DT_CENTER, L"Segoe MDL2 Assets");
    }
    void button(int id, int x, int y, int width, int height)
    {
        if (hot == id || pressed == id)
            pill(x, y, width, height, 7, mix(t.bg, t.accent[0], pressed == id ? 45 : 24));
    }
    void segment(double x0, double y0, double x1, double y1, double thickness, DWORD ink)
    {
        double scale = scaleDpi / 96.;
        x0 *= scale;
        y0 *= scale;
        x1 *= scale;
        y1 *= scale;
        double vx = x1 - x0, vy = y1 - y0, d = max(.001, vx * vx + vy * vy), r = thickness * scale * .5;
        for (int y = max(0, int(min(y0, y1) - r - 1)); y < min(s.h, int(max(y0, y1) + r + 2)); y++)
        {
            for (int x = max(0, int(min(x0, x1) - r - 1)); x < min(s.w, int(max(x0, x1) + r + 2)); x++)
            {
                double ax = x + .5 - x0, ay = y + .5 - y0, k = clamp((ax * vx + ay * vy) / d, 0., 1.);
                double a = clamp(r + .5 - hypot(ax - k * vx, ay - k * vy), 0., 1.);
                DWORD &p = s.pixel[y * s.w + x];
                p = mix(p, ink, int(a * 256));
            }
        }
    }
    void mark(int left = 16, int mid = 214)
    {
        double yprev = 0;
        for (int n = 0; n <= 24; n++)
        {
            double y = mid - 2.65 * sin(n * 6.2831853 / 24 - .48);
            if (n)
                for (int i : {-2, 2})
                    segment(left + (n - 1) * .87, yprev + i, left + n * .87, y + i, 2.4,
                            i < 0  ? 0x48AFF5
                            : dark ? 0x80C5FF
                                   : 0x2369EF);
            yprev = y;
        }
    }
    void spark(int j, int top)
    {
        auto c = t.accent[j];
        if (j == 2)
        {
            auto sample = [&](int a) { return top + 31. - clamp(history[j][(idx + 12 + a) % 36], 0, 100) * .24; };
            double last = sample(0);
            for (int n = 1; n <= 92; n++)
            {
                int a = (n - 1) / 4;
                double t = (n - 4 * a) / 4.;
                double y = sample(a) + (sample(a + 1) - sample(a)) * t * t * (3 - 2 * t);
                segment(175 + n - 1, last, 175 + n, y, 1.55, c);
                last = y;
            }
            return;
        }
        for (int a = 0; a < 24; a++)
        {
            int n = history[j][(idx + 12 + a) % 36];
            int h = clamp(n * 26 / 100, 2, 26);
            pill(175 + a * 4, top + 34 - h, 3, h, 1.5, mix(t.bg, c, (n ? 115 : 34) + (n ? a * 5 : 0)));
        }
    }
    void compose()
    {
        fill(s.pixel, s.pixel + s.w * s.h, t.bg);
        if (!expanded && mode == 2)
        {
            // Preserve a full six-DIP target even with low load or paused collection.
            for (int j = 0; j < 2; j++)
            {
                int p = j ? perf.ram : perf.cpu, h = max(3, p * 45 / 100);
                int track = 4 + j * 49;
                pill(1, track, 4, 45, 2, mix(t.bg, t.accent[j], 69));
                pill(1, track + 45 - h, 4, h, 2, paused ? t.muted : t.accent[j]);
                if (!paused && h > 5)
                    pill(1, track + 45 - h, 4, 3, 1.5, mix(t.accent[j], 0xFFFFFF, 63));
            }
            return;
        }
        U k = todayK, m = todayM, ms = todayMs;
        if (page)
            includePending(k, m, ms);
        W labels[] = {L"CPU", L"RAM", XiText::download()};
        auto percent = [](int n) { return n < 0 ? W(L"—") : to_wstring(n) + L"%"; };
        W values[] = {percent(perf.cpu), percent(perf.ram), cfg.net ? speed(perf.rx) : L"—"};
        const wchar_t *glyphs[][3] = {
            {L"\uE950", L"\uE964", L"\uE896"}, {L"\uE765", L"\uE962", L"\uE823"}, {L"\uE8BF", L"\uE917", L"\uE8A9"}};
        if (page == 1)
        {
            labels[0] = XiText::keyboard();
            labels[1] = XiText::mouse();
            labels[2] = XiText::active();
            values[0] = cfg.keys ? to_wstring(k) : L"—";
            values[1] = cfg.mouse ? to_wstring(m) : L"—";
            values[2] = to_wstring(ms / 60000) + XiText::minutes();
        }
        if (page == 2)
        {
            labels[0] = XiText::today();
            labels[1] = XiText::session();
            labels[2] = XiText::foreground();
            values[0] = to_wstring(ms / 60000) + XiText::minutes();
            values[1] = to_wstring(activeMs / 60000) + XiText::minutes();
            values[2] = current.name.empty() ? L"—" : current.name;
        }
        if (paused && !expanded)
        {
            if (mode == 0)
                cn(XiText::pausedBar(), 0, 0, 302, 42, 14, t.muted);
            else
            {
                icon(L"\uE769", 0, 45, 76, 40, 19, t.muted);
                cn(XiText::paused(), 0, 85, 76, 28, 13, t.muted);
            }
            return;
        }
        if (!expanded)
        {
            if (mode == 1)
            {
                for (int i = 0; i < 3; i++)
                {
                    int y = i * 55 + 5;
                    auto c = t.accent[i];
                    cn(labels[i], 4, y + 1, 68, 21, 12, c, 600);
                    cn(values[i], 2, y + 20, 72, 28, i == 2 ? 12 : 16, t.fg, 600);
                    GdiFlush();
                    if (!page && i < 2)
                    {
                        pill(15, y + 49, 46, 3, 1.5, mix(t.bg, c, 36));
                        int length = (i ? perf.ram : perf.cpu) * 46 / 100;
                        if (length > 0)
                            pill(15, y + 49, length, 3, 1.5, c);
                    }
                    else if (i != 2)
                        pill(18, y + 54, 40, 1, .5, t.edge);
                }
            }
            else
            {
                for (int i = 0; i < 3; i++)
                {
                    int x = i == 0 ? 10 : i == 1 ? 102 : 194;
                    icon(glyphs[page][i], x, 0, 20, 42, 16, t.accent[i]);
                    if (i < 2 && !page)
                    {
                        text(labels[i], x + 20, 0, 28, 42, 12, t.muted, 500);
                        text(values[i], x + 48, 0, 40, 42, 14, t.fg, 600);
                    }
                    else
                        cn(values[i], x + 24, 0, i == 2 ? 78 : 60, 42, 13, t.fg, 600);
                    if (i < 2)
                    {
                        GdiFlush();
                        if (!page)
                        {
                            pill(x + 5, 34, 76, 2, 1, mix(t.bg, t.accent[i], 35));
                            int len = (i ? perf.ram : perf.cpu) * 76 / 100;
                            if (len)
                                pill(x + 5, 34, len, 2, 1, t.accent[i]);
                        }
                        pill(x + 88, 13, 1, 16, .5, t.edge);
                    }
                }
            }
            return;
        }
        pill(12, 9, 192, 31, 8, t.control);
        for (int i = 0; i < 3; i++)
        {
            int x = 12 + i * 64;
            if (i == page)
                pill(x + 2, 11, 60, 27, 6, t.tint);
            else
                button(i, x + 2, 11, 60, 27);
            cn(XiText::tabs[i](), x, 9, 64, 31, 13, i == page ? t.accent[0] : t.muted, i == page ? 600 : 400);
        }
        button(Pin, 253, 9, 34, 31);
        icon(pinned ? L"\uE77A" : L"\uE718", 253, 9, 34, 31, 15, pinned ? t.accent[0] : t.muted);
        if (paused)
            cn(XiText::pausedShort(), 209, 9, 43, 31, 12, t.muted);
        for (int i = 0; i < 3; i++)
        {
            int y = 48 + i * 46;
            icon(glyphs[page][i], 16, y, 23, 43, 17, t.accent[i]);
            cn(labels[i], 48, y, page ? 52 : 36, 43, 13, t.muted, 500, DT_LEFT);
            if (page == 0)
            {
                text(values[i], 90, y, 82, 43, i == 2 ? 14 : 16, t.fg, 600, DT_LEFT);
                GdiFlush();
                spark(i, y);
            }
            else
                cn(values[i], 104, y, 170, 43, 15, t.fg, 600, DT_RIGHT);
        }
        GdiFlush();
        pill(15, 189, 270, 1, .5, t.edge);
        button(Center, 10, 196, 130, 36);
        button(Mode, 155, 196, 85, 36);
        button(Preferences, 251, 196, 36, 36);
        mark();
        cn(XiText::statistics(), 41, 195, 64, 38, 14, t.fg, 600);
        icon(L"\uE8A7", 104, 195, 22, 38, 12, t.muted);
        cn(mode == 2 ? XiText::normalMode() : XiText::stripMode(), 155, 195, 85, 38, 13, t.muted);
        icon(L"\uE713", 251, 195, 36, 38, 16, t.muted);
    }
};
struct Bounds
{
    int left, top, w, h;
    double r;
};
Bounds actual{}, from{}, to{};
U started = 0;
int duration = 0;
bool drawing = false;

bool skipMotion = false;
bool enabled()
{
    BOOL on = FALSE;
    return !skipMotion && !cfg.low && SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, &on, 0) && on;
}
Bounds destination()
{
    RECT a = work();
    int w = px(expanded    ? 300
               : mode == 2 ? 6
               : mode == 1 ? 76
                           : 302),
        h = px(expanded    ? 242
               : mode == 2 ? 102
               : mode == 1 ? 176
                           : 42);
    int x = axis < 0 ? a.left : axis > 0 ? a.right - w : clamp(freeX, int(a.left), max(int(a.left), int(a.right) - w));
    int y = clamp(yPos, int(a.top), max(int(a.top), int(a.bottom) - h));
    return {x, y, w, h, double(px(!expanded && mode == 2 ? min(3, cfg.corners) : cfg.corners))};
}
void corners(Surface &s, double radius, DWORD border)
{
    GdiFlush();
    for (int y = 0; y < s.h; y++)
    {
        auto *p = s.pixel + s.w * y;
        double dy = max(0., radius - min(y + .5, s.h - y - .5));
        int side = int(radius - sqrt(max(0., radius * radius - dy * dy)));
        for (int x = 0; x < s.w; x++)
        {
            int dx = min(x, s.w - x - 1);
            if (dx < side)
            {
                p[x] = 0;
                continue;
            }
            auto c = p[x] & 0xFFFFFF;
            if (radius < .5)
            {
                bool edge = !dx || y == 0 || y == s.h - 1;
                p[x] = 0xFF000000 | (edge ? mix(c, border, 178) : c);
                continue;
            }
            if (dx < radius + 1 || y == 0 || y == s.h - 1)
            {
                double dd = radius - sqrt(dy * dy + pow(max(0., radius - dx - .5), 2));
                if (dx > radius && dy == 0)
                    dd = min(y + .5, s.h - y - .5);
                int a = clamp(int((dd + .5) * 255 + .5), 0, 255);
                c = mix(c, border, clamp(int((1.5 - dd) * 178), 0, 178));
                c = mix(0, c, a + 1);
                p[x] = (DWORD(a) << 24) | c;
            }
            else
                p[x] = 0xFF000000 | c;
        }
    }
}
void present(Surface &s, Bounds b)
{
    SIZE sz{b.w, b.h};
    POINT src{}, dst{b.left, b.top};
    BLENDFUNCTION alpha{AC_SRC_OVER, 0, BYTE(MulDiv(cfg.opacity, 255, 100)), AC_SRC_ALPHA};
    drawing = true;
    if (UpdateLayeredWindow(wnd, nullptr, &dst, &sz, s.dc, &src, 0, &alpha, ULW_ALPHA))
        actual = b;
    drawing = false;
}
void finish()
{
    KillTimer(wnd, 6);
    duration = 0;
    source.reset();
    target.reset();
}
void render()
{
    if (duration)
        return;
    auto b = destination();
    if (dragging)
    {
        RECT r;
        GetWindowRect(wnd, &r);
        b.left = r.left;
        b.top = r.top;
    }
    if (!canvas.ensure(b.w, b.h))
        return;
    Painter{canvas}.compose();
    corners(canvas, b.r, palette().edge);
    present(canvas, b);
}
double smooth(double x)
{
    x = clamp(x, 0., 1.);
    return x * x * (3 - 2 * x);
}
void frame(U now)
{
    if (!duration)
        return;
    if (now >= started + duration)
    {
        finish();
        render();
        return;
    }
    double p = now <= started ? 0 : double(now - started) / duration;
    bool opening = to.w * to.h > from.w * from.h;
    // Let text leave before the card folds. Keep the last few pixels of travel slow.
    double f = opening ? 1 - pow(1 - p, 5) * (1 + 3.6 * p) : smooth((p - .09) / .91);
    auto tween = [&](int a, int b) { return int(round(a + (b - a) * f)); };
    // Interpolate both edges, so a docked side cannot drift a pixel.
    int x = tween(from.left, to.left), y = tween(from.top, to.top);
    Bounds b{x, y, tween(from.left + from.w, to.left + to.w) - x, tween(from.top + from.h, to.top + to.h) - y,
             from.r + (to.r - from.r) * f};
    if (!canvas.ensure(b.w, b.h))
    {
        finish();
        render();
        return;
    }
    DWORD bg = palette().bg;
    fill(canvas.pixel, canvas.pixel + b.w * b.h, bg);
    // Expose complete groups from the docked side: sparklines, values and icons.
    // Each group uses the original native pixels, never a scaled text bitmap.
    auto metrics = [&](const Surface &s, double visibility) {
        if (visibility <= 0 || s.w != px(300) || s.h != px(242))
            return;
        int dx = axis > 0 ? b.w - s.w : 0, dy = (b.h - s.h) / 2;
        auto group = [&](int l, int r, int top) {
            int x1 = px(l) + dx, x2 = px(r) + dx;
            int y1 = px(top) + dy, y2 = px(top + 43) + dy;
            int spare = min({x1, b.w - x2, y1, b.h - y2});
            if (spare < 0)
                return;
            int opacity = int(visibility * 256 * smooth(double(spare) / px(10)));
            for (int row = y1; row < y2; ++row)
            {
                auto *src = s.pixel + (row - dy) * s.w;
                auto *dst = canvas.pixel + row * b.w;
                for (int col = x1; col < x2; ++col)
                    dst[col] = mix(dst[col], src[col - dx], opacity);
            }
        };
        for (int top : {48, 94, 140})
        {
            group(12, 43, top);
            group(43, 84, top);
            if (page == 0)
            {
                group(84, 172, top);
                group(172, 272, top);
            }
            else
                group(84, 286, top);
        }
    };
    auto blend = [&](const Surface &other, int opacity, int dy) {
        if (opacity <= 0)
            return;
        int x0 = (b.w - other.w) / 2, y0 = (b.h - other.h) / 2 + dy;
        if (other.w == px(300) && other.h == px(242))
        {
            x0 = axis > 0 ? b.w - other.w : 0;
            y0 = (b.h - other.h) / 2;
        }
        // The two meters are the edge handle. They do not travel across the card.
        if (other.w == px(6) && axis)
            x0 = axis < 0 ? 0 : b.w - other.w;
        int left = max(0, x0), right = min(b.w, x0 + other.w);
        for (int j = max(0, y0); j < min(b.h, y0 + other.h); j++)
        {
            auto *src = other.pixel + (j - y0) * other.w;
            auto *out = canvas.pixel + j * b.w;
            for (int i = left; i < right; i++)
            {
                DWORD c = src[i - x0];
                if (&other == &source)
                {
                    int coverage = c >> 24;
                    if (coverage == 0)
                        continue;
                    if (coverage < 255)
                        c = (c & 0xFFFFFF) + mix(0, bg, 255 - coverage);
                }
                out[i] = mix(out[i], c, opacity);
            }
        }
    };
    bool swap = to.w == from.w && to.h == from.h;
    // Same-sized views share chrome. Crossfade in place to keep it perfectly still.
    if (swap)
    {
        blend(source, 256, 0);
        blend(target, int(256 * smooth(p)), 0);
    }
    else
    {
        bool fromRail = from.w == px(6), toRail = to.w == px(6);
        // A wide label must fit at its native scale before it becomes visible.
        auto fits = [&](const Surface &s) {
            int marginX = s.w <= px(76) ? px(2) : px(12);
            int marginY = s.h <= px(42) ? px(3) : px(10);
            return smooth(1.0 - double(max(0, s.w - b.w)) / marginX) *
                   smooth(1.0 - double(max(0, s.h - b.h)) / marginY);
        };
        double out = fromRail ? 1 - smooth((p - .20) / .44) : (1 - smooth(p / .30)) * fits(source);
        double in = toRail ? smooth((p - .27) / .55) : smooth((p - .38) / .55) * fits(target);
        if (fromRail)
            metrics(target, smooth((p - .06) / .49));
        if (toRail)
            metrics(source, 1 - smooth((p - .13) / .47));
        blend(source, int(256 * out), 0);
        blend(target, int(256 * in), toRail ? 0 : int((1 - in) * px(2)));
    }
    corners(canvas, b.r, palette().edge);
    present(canvas, b);
}
void begin(bool animate)
{
    if (drawing)
        return;
    Bounds b = destination();
    if (!animate || !actual.w || !IsWindowVisible(wnd) || !enabled() || abs(b.left - actual.left) > px(320) ||
        abs(b.top - actual.top) > px(260))
    {
        finish();
        render();
        return;
    }
    if (!source.ensure(canvas.w, canvas.h) || !target.ensure(b.w, b.h))
    {
        finish();
        render();
        return;
    }
    from = actual;
    to = b;
    copy(canvas.pixel, canvas.pixel + canvas.w * canvas.h, source.pixel);
    Painter{target}.compose();
    GdiFlush();
    duration = b.w == from.w && b.h == from.h ? 125 : expanded ? 225 : 180;
    started = GetTickCount64();
    if (!SetTimer(wnd, 6, 15, nullptr))
    {
        finish();
        render();
    }
}
} // namespace Widget
