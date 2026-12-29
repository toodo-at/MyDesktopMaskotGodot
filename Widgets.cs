using Godot;
using System.Collections.Generic;
using System;

internal static class Widgets
{
    internal static readonly Color Ink = new("1c304b"), Blue = new("315ec1"), Mint = new("117c78");
    internal static readonly SystemFont Japanese = new() { FontNames = ["Yu Gothic UI", "Meiryo", "Segoe UI"] };
    internal static T Put<T>(this Node parent, T child) where T : Node { parent.AddChild(child); return child; }
    internal static StyleBoxFlat Box(Color color, int padding = 10, int radius = 12)
    {
        var box = new StyleBoxFlat { BgColor = color };
        box.SetCornerRadiusAll(radius);
        box.SetContentMarginAll(padding);
        return box;
    }
    internal static T Font<T>(this T control, int size, Color color) where T : Control
    {
        control.AddThemeFontOverride("font", Japanese);
        control.AddThemeFontSizeOverride("font_size", size);
        control.AddThemeColorOverride("font_color", color);
        return control;
    }
    internal static Label LabelOf(string text, int size = 15, bool wrap = false) =>
        new Label
        {
            Text = text,
            AutowrapMode = wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        }.Font(size, Ink);
    internal static Button ActionButton(this Node parent, string title, Action click, bool accent = false)
    {
        var btn = parent.Put(new Button
        {
            Text = title,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand,
            FocusMode = Control.FocusModeEnum.None,
            CustomMinimumSize = new Vector2(0, 32)
        }).Font(14, accent ? Colors.White : Blue);
        btn.AddThemeStyleboxOverride("normal", Box(accent ? Blue : new Color("edf3ff"), 6, 9));
        btn.AddThemeStyleboxOverride("hover", Box(new Color("4678d8"), 6, 9));
        btn.AddThemeStyleboxOverride("pressed", Box(Ink, 6, 9));
        btn.AddThemeColorOverride("font_hover_color", Colors.White);
        btn.AddThemeColorOverride("font_pressed_color", Colors.White);
        btn.Pressed += click;
        return btn;
    }
    private static readonly System.Collections.Generic.Dictionary<string, Texture2D> Pictures = new();
    internal static void ReleasePictures() => Pictures.Clear();
    internal static void Preload(Preferences config, Journal log)
    {
        ReleasePictures();
        foreach (string path in new[] { "Media/windows_tray_icon.png", config.Media.GetValueOrDefault("shared.clock"), config.Media.GetValueOrDefault("Star") })
        {
            if (string.IsNullOrEmpty(path)) continue;
            var image = Picture(path);
            if (image != null) Pictures[path] = image;
            else log.Warn("初期画像を読み込めません " + path);
        }
    }
    internal static Texture2D Picture(string relative)
    {
        if (string.IsNullOrWhiteSpace(relative)) return null;
        if (Pictures.TryGetValue(relative, out var loaded)) return loaded;
        string path;
        try { path = Desktop.Resolve(relative); }
        catch (ArgumentException) { return null; }
        if (!System.IO.File.Exists(path) || new System.IO.FileInfo(path).Length > 16777216) return null;
        using var image = Image.LoadFromFile(path);
        return image == null || image.IsEmpty() ? null : ImageTexture.CreateFromImage(image);
    }
}
