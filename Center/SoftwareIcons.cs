using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Foundation;

namespace Xi;

public partial class App
{
    // The cache belongs to the statistics window. One reader serializes file
    // access and coalesces requests for the same icon across rows and charts.
    const int IconCacheLimit = 64;
    readonly SemaphoreSlim iconReader = new(1, 1);
    readonly Dictionary<(string Path, int Pixels), WriteableBitmap?> softwareIcons = new();
    readonly Queue<(string Path, int Pixels)> iconOrder = new();

    static readonly string[] IconLightTile = ["DEEBFE", "ECE5FC", "D4F1ED", "FFE9DA"];
    static readonly string[] IconDarkTile = ["283F60", "41375D", "214847", "503C30"];
    static readonly string[] IconLightInk = ["175DB6", "6543A6", "07685F", "924717"];
    static readonly string[] IconDarkInk = ["A0CCFF", "D1B8FF", "8DE0D2", "FFD0A7"];

    FrameworkElement SoftwareIcon(string? path, string label, int size = 28, bool immediate = false)
    {
        string initial = string.IsNullOrWhiteSpace(label) ? "" : StringInfo.GetNextTextElement(label.Trim()).ToUpperInvariant();
        int tint = initial.Length == 0 ? 0 : initial[0] % 4;
        var backgrounds = Dark ? IconDarkTile : IconLightTile;
        var foregrounds = Dark ? IconDarkInk : IconLightInk;
        FrameworkElement mark = initial.Length == 0 || label == Loc.T("未分类")
            ? Icon("\uE8A9", size * .55, foregrounds[tint])
            : Text(initial, size * .50, true, foregrounds[tint]);
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        mark.VerticalAlignment = VerticalAlignment.Center;
        var tile = new Border
        {
            Width = size, Height = size, Child = mark, CornerRadius = new CornerRadius(size * .27),
            Background = Brush(backgrounds[tint]), VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        if (string.IsNullOrWhiteSpace(path)) return tile;

        bool loading = false;
        int displayed = 0;
        async void Show(Border host, bool checkPosition = false)
        {
            if (closed || loading || !host.IsLoaded || host.XamlRoot is null) return;
            int pixels = Math.Clamp((int)Math.Round(size * host.XamlRoot.RasterizationScale), 16, 96);
            if (pixels == displayed) return;
            loading = true;
            try
            {
                if (checkPosition)
                {
                    var pt = host.TransformToVisual(root).TransformPoint(new Point());
                    if (pt.Y + size <= 0 || pt.Y >= root.ActualHeight) return;
                }
                var key = (path.ToUpperInvariant(), pixels);
                if (!softwareIcons.TryGetValue(key, out var bitmap))
                {
                    await iconReader.WaitAsync();
                    try
                    {
                        if (closed || !host.IsLoaded) return;
                        if (!softwareIcons.TryGetValue(key, out bitmap))
                        {
                            var bytes = await Task.Run(() => ExtractSoftwareIcon(path, pixels));
                            if (closed) return;
                            if (bytes != null)
                            {
                                bitmap = new WriteableBitmap(pixels, pixels);
                                bytes.CopyTo(bitmap.PixelBuffer);
                                bitmap.Invalidate();
                            }
                            if (iconOrder.Count == IconCacheLimit) softwareIcons.Remove(iconOrder.Dequeue());
                            softwareIcons[key] = bitmap;
                            iconOrder.Enqueue(key);
                        }
                    }
                    finally { iconReader.Release(); }
                }
                if (closed || !host.IsLoaded) return;
                displayed = pixels;
                if (bitmap == null) return;
                host.Child = new Image { Source = bitmap, Width = size, Height = size };
                host.Background = null;
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException)
            {
                // Window closed or a recycled view detached during the read.
            }
            finally { loading = false; }
        }

        // ScrollViewer can lay out hundreds of rows before they come on screen.
        // Use viewport notifications for scrolling and Loaded for short lists.
        tile.Loaded += (sender, _) => Show((Border)sender, checkPosition: !immediate);
        tile.EffectiveViewportChanged += (sender, e) =>
        {
            var visible = e.EffectiveViewport;
            if (visible.Width > 0 && visible.Height > 0 && visible.Y < size && visible.Bottom > 0)
                Show((Border)sender);
        };
        return tile;
    }

    // Read resource data only. No shell extensions or executables are launched.
    static byte[]? ExtractSoftwareIcon(string path, int pixels)
    {
        if (pixels is < 16 or > 96 || string.IsNullOrEmpty(path) || path.Length < 7 ||
            !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' ||
            path.IndexOf(':', 2) >= 0 || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        nint icon = 0;
        try
        {
            if (new DriveInfo(path[..3]).DriveType != DriveType.Fixed) return null;
            var flags = File.GetAttributes(path);
            if ((flags & (FileAttributes.Directory | FileAttributes.Offline | FileAttributes.ReparsePoint)) != 0) return null;
            if (PrivateExtractIconsW(path, 0, pixels, pixels, out icon, 0, 1, 0) != 1 || icon == 0) return null;
            return IconRaster.Draw(icon, pixels);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
        finally { if (icon != 0) DestroyIcon(icon); }
    }

    static class IconRaster
    {
        [StructLayout(LayoutKind.Sequential)]
        struct BitmapHeader
        {
            public uint Size;
            public int Width, Height;
            public ushort Planes, Depth;
            public uint Compression, ImageSize;
            public int XResolution, YResolution;
            public uint ColorsUsed, ColorsRequired;
        }

        [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
        [DllImport("gdi32.dll")] static extern nint CreateDIBSection(nint dc, ref BitmapHeader info, uint usage, out nint bits, nint section, uint offset);
        [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc, nint bitmap);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(nint bitmap);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
        [DllImport("gdi32.dll")] static extern bool GdiFlush();
        [DllImport("user32.dll")] static extern bool DrawIconEx(nint dc, int x, int y, nint icon, int w, int h, uint step, nint brush, uint flags);

        public static byte[]? Draw(nint icon, int size)
        {
            nint dc = CreateCompatibleDC(0), bitmap = 0, previous = 0;
            if (dc == 0) return null;
            try
            {
                var info = new BitmapHeader { Size = (uint)Marshal.SizeOf<BitmapHeader>(), Width = size, Height = -size, Planes = 1, Depth = 32 };
                bitmap = CreateDIBSection(dc, ref info, 0, out nint bits, 0, 0);
                if (bitmap == 0 || bits == 0) return null;
                previous = SelectObject(dc, bitmap);
                if (previous == 0 || previous == -1) return null;

                // Reconstruct premultiplied BGRA from black/white composites.
                // This covers both modern ARGB and legacy AND-mask icons.
                var black = new byte[size * size * 4];
                var white = new byte[black.Length];
                Array.Fill(white, (byte)255);
                bool Composite(byte[] buffer)
                {
                    Marshal.Copy(buffer, 0, bits, buffer.Length);
                    if (!DrawIconEx(dc, 0, 0, icon, size, size, 0, 0, 3) || !GdiFlush()) return false;
                    Marshal.Copy(bits, buffer, 0, buffer.Length);
                    return true;
                }
                if (!Composite(black) || !Composite(white)) return null;
                bool visible = false;
                for (int i = 0; i < black.Length; i += 4)
                {
                    int alpha = 255 - Math.Max(0, white[i] - black[i]);
                    black[i + 3] = (byte)Math.Max(alpha, Math.Max(black[i + 1], black[i + 2]));
                    visible |= black[i + 3] != 0;
                }
                return visible ? black : null;
            }
            finally
            {
                if (previous != 0 && previous != -1) SelectObject(dc, previous);
                DeleteDC(dc);
                if (bitmap != 0) DeleteObject(bitmap);
            }
        }
    }
}
