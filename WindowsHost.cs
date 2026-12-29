using Godot;
using System;
using System.Linq;
using System.Runtime.InteropServices;

/// <summary>アプリ内ショートカット。OS 全体のキーは登録しない。</summary>
internal readonly record struct Chord(Key Code, bool Ctrl, bool Shift, bool Alt)
{
    public bool Matches(InputEventKey k) => k.Keycode == Code && k.CtrlPressed == Ctrl && k.ShiftPressed == Shift && k.AltPressed == Alt && !k.MetaPressed;
    public static Chord Parse(string value)
    {
        var parts = value.Split('+', StringSplitOptions.TrimEntries);
        var mods = parts.SkipLast(1).Select(x => x.ToLowerInvariant()).ToArray();
        if (mods.Any(s => s is not ("ctrl" or "shift" or "alt")) ||
            !Enum.TryParse<Key>(parts[^1], true, out var key) || !Enum.IsDefined(key) ||
            key is Key.None or Key.Unknown or Key.Ctrl or Key.Alt or Key.Shift or Key.Escape)
            throw new ArgumentException("キーは Ctrl+Shift+Space や Ctrl+Comma の形式で指定してください。");
        return new(key, mods.Contains("ctrl"), mods.Contains("shift"), mods.Contains("alt"));
    }
}

/// <summary>ネイティブウィンドウの配置、タスクバーとドラッグの寿命を集約する。</summary>
internal sealed class WindowsHost(Window window, Journal journal)
{
    [DllImport("user32.dll", SetLastError = true)] static extern nint GetWindowLongPtrW(nint window, int index);
    [DllImport("user32.dll", SetLastError = true)] static extern nint SetWindowLongPtrW(nint window, int index, nint style);
    private Vector2I origin, anchor;
    public Vector2I Requested { get; private set; }
    public bool Pressed { get; private set; }
    private bool moved;
    public static Rect2I Area(int screen = -1) => DisplayServer.ScreenGetUsableRect(screen < 0 ? DisplayServer.GetPrimaryScreen() : screen);
    public static Vector2I Fit(Vector2I pos, Vector2I size)
    {
        var area = Area();
        long best = 0;
        for (int i = 0; i < DisplayServer.GetScreenCount(); i++)
        {
            var candidate = Area(i);
            var overlap = candidate.Intersection(new Rect2I(pos, size)).Area;
            if (overlap > best) { area = candidate; best = overlap; }
        }
        return pos.Clamp(area.Position, (area.End - size).Max(area.Position));
    }
    public void Place(Preferences p, Vector2I size, bool tray)
    {
        window.Size = size;
        window.AlwaysOnTop = p.Topmost;
        var a = Area();
        var pos = p.X.HasValue && p.Y.HasValue ? new Vector2I(p.X.Value, p.Y.Value) : a.End - size - new Vector2I(32, 32);
        window.Position = Requested = Fit(pos, size);
        if (!OperatingSystem.IsWindows() || DisplayServer.GetName() == "headless") return;
        var handle = (nint)DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle);
        const int App = 0x40000, Tool = 0x80, ExStyle = -20;
        var style = GetWindowLongPtrW(handle, ExStyle);
        if (style == 0 && Marshal.GetLastWin32Error() != 0) { journal.Warn("拡張スタイル取得失敗"); return; }
        var next = p.Taskbar || !tray ? (style | App) & ~Tool : (style | Tool) & ~App;
        if (next != style && SetWindowLongPtrW(handle, ExStyle, next) == 0 && Marshal.GetLastWin32Error() != 0)
            journal.Warn("タスクバー変更失敗 " + Marshal.GetLastWin32Error());
    }
    public void Press()
    {
        anchor = DisplayServer.MouseGetPosition();
        origin = window.Position;
        Pressed = true; moved = false;
    }
    public void Move(bool enabled, Vector2I? mouse = null)
    {
        if (!Pressed || !enabled) return;
        var offset = (mouse ?? DisplayServer.MouseGetPosition()) - anchor;
        if (offset.Length() > 4) moved = true;
        if (moved) window.Position = Requested = origin + offset;
    }
    public bool Release()
    {
        Pressed = false;
        // 配置側で吹き出しの左右を決めてから作業領域へ戻す。
        return moved;
    }
}
