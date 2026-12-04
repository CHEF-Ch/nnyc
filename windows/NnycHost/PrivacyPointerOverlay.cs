using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace NnycHost;

// The window is below every topmost curtain. It remains visible in capture
// because the curtains, and only the curtains, are excluded from capture.
internal sealed class PrivacyPointerOverlay : NativeWindow, IDisposable
{
    private const uint NoSize = 0x0001, NoActivate = 0x0010, ShowWindowFlag = 0x0040;
    private readonly nint lowestCurtain;
    private readonly System.Windows.Forms.Timer updates = new() { Interval = 16 };
    private nint shape;
    private nint foreground;
    private Point position;
    private Point hotspot;
    private bool visible;

    internal PrivacyPointerOverlay(IReadOnlyList<nint> curtains)
    {
        lowestCurtain = curtains[0];
        for (nint window = GetWindow(lowestCurtain, 2); window != 0; window = GetWindow(window, 2))
            if (curtains.Contains(window)) lowestCurtain = window;
        CreateHandle(new CreateParams
        {
            Style = unchecked((int)0x80000000), // WS_POPUP
            ExStyle = 0x08000000 | 0x00080000 | 0x00000080 | 0x00000020 // NOACTIVATE, LAYERED, TOOLWINDOW, TRANSPARENT
        });
        updates.Tick += (_, _) => Sync();
    }

    internal void Start()
    {
        Sync();
        updates.Start();
    }

    private void Sync()
    {
        var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        if (!GetCursorInfo(ref info) || (info.Flags & 1) == 0 || info.Cursor == 0)
        {
            Hide();
            return;
        }

        bool changed = info.Cursor != shape;
        if (changed && !TrySetShape(info.Cursor))
        {
            Hide();
            return;
        }

        Point topLeft = info.Position - (Size)hotspot;
        nint activeWindow = GetForegroundWindow();
        if (changed || !visible || topLeft != position || activeWindow != foreground)
        {
            visible = SetWindowPos(Handle, lowestCurtain, topLeft.X, topLeft.Y, 0, 0, NoSize | NoActivate | ShowWindowFlag);
            position = topLeft;
            foreground = activeWindow;
        }
    }

    private void Hide()
    {
        if (visible) ShowWindow(Handle, 0);
        visible = false;
    }

    private bool TrySetShape(nint cursor)
    {
        if (!GetIconInfo(cursor, out IconInfo info)) return false;
        try
        {
            using var icon = Icon.FromHandle(cursor);
            using var raw = icon.ToBitmap();
            using var bitmap = new Bitmap(raw.Width, raw.Height, PixelFormat.Format32bppPArgb);
            using (var canvas = Graphics.FromImage(bitmap)) canvas.DrawImageUnscaled(raw, 0, 0);
            if (!Upload(bitmap)) return false;
            hotspot = new Point(info.HotspotX, info.HotspotY);
            shape = cursor;
            return true;
        }
        catch (Exception error) when (error is ArgumentException or ExternalException) { return false; }
        finally
        {
            if (info.Color != 0) DeleteObject(info.Color);
            if (info.Mask != 0) DeleteObject(info.Mask);
        }
    }

    private bool Upload(Bitmap bitmap)
    {
        Size size = bitmap.Size;
        var header = new BitmapHeader { Size = 40, Width = size.Width, Height = -size.Height, Planes = 1, Bits = 32 };
        nint dc = CreateCompatibleDC(0);
        if (dc == 0) return false;
        nint dib = 0, previous = 0;
        try
        {
            dib = CreateDIBSection(dc, ref header, 0, out nint target, 0, 0);
            if (dib == 0) return false;
            var data = bitmap.LockBits(new Rectangle(Point.Empty, size), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                var row = new byte[size.Width * 4];
                for (int y = 0; y < size.Height; y++)
                {
                    Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                    Marshal.Copy(row, 0, target + y * row.Length, row.Length);
                }
            }
            finally { bitmap.UnlockBits(data); }
            previous = SelectObject(dc, dib);
            if (previous == 0) return false;
            var origin = Point.Empty;
            uint blend = 0x01FF0000; // AC_SRC_OVER, source alpha 255, AC_SRC_ALPHA
            return UpdateLayeredWindow(Handle, 0, 0, ref size, dc, ref origin, 0, in blend, 2);
        }
        finally
        {
            if (previous != 0) SelectObject(dc, previous);
            if (dib != 0) DeleteObject(dib);
            DeleteDC(dc);
        }
    }

    public void Dispose()
    {
        updates.Dispose();
        DestroyHandle();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo { public int Size, Flags; public nint Cursor; public Point Position; }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo { public int IsIcon, HotspotX, HotspotY; public nint Mask, Color; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public int Size, Width, Height;
        public ushort Planes, Bits;
        public int Compression, ImageSize, XPixels, YPixels, ColorsUsed, ImportantColors;
    }

    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(nint cursor, out IconInfo info);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(nint window, nint destDc, nint destination,
        ref Size size, nint sourceDc, ref Point origin, uint key, in uint blend, uint flags);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref BitmapHeader header, uint usage,
        out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
}
