using System.ComponentModel;
using System.Runtime.InteropServices;

namespace MascotLauncher;

/// <summary>乗算済みアルファを保ったままデスクトップへ転送し、フレームごとに GDI 資源を返す。</summary>
internal static class LayeredWindow
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(nint hwnd, nint dst, ref Point position,
        ref Size size, nint src, ref Point origin, uint key, ref uint blend, uint flags);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);

    internal static void Present(nint hwnd, Point position, Bitmap frame, byte opacity)
    {
        var bitmap = frame.GetHbitmap(Color.FromArgb(0));
        var dc = CreateCompatibleDC(0);
        var previous = SelectObject(dc, bitmap);
        try
        {
            var origin = Point.Empty;
            var size = frame.Size;
            // BLENDFUNCTION の SourceConstantAlpha と AC_SRC_ALPHA。
            uint blend = 0x01000000u | ((uint)opacity << 16);
            if (!UpdateLayeredWindow(hwnd, 0, ref position, ref size, dc, ref origin, 0, ref blend, 2))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally
        {
            SelectObject(dc, previous);
            DeleteObject(bitmap);
            DeleteDC(dc);
        }
    }
}
