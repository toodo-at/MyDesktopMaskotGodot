using Godot;
using System;
using System.Collections.Generic;
using static Widgets;

/// <summary>編集値を保存時にまとめて検証する。機能一覧は確定済みのセッションを使う。</summary>
internal sealed class OptionsWindow
{
    private readonly Window dialog;
    private readonly VBoxContainer content;
    private readonly Label error;
    private readonly ScrollContainer scroller;
    private readonly Action<Preferences> commit;
    private Func<Preferences> collect;
    internal Window Dialog => dialog;
    public bool Visible => dialog.Visible;

    public OptionsWindow(Node parent, Action<Preferences> apply, Action quit, Action reset, Action reload, string folder)
    {
        commit = apply;
        dialog = parent.Put(new Window
        {
            Title = "マスコットの設定",
            Visible = false,
            ForceNative = true,
            Transient = false,
            Size = new(510, 630),
            MinSize = new(440, 360),
            AlwaysOnTop = true,
            Unresizable = false
        });
        dialog.CloseRequested += dialog.Hide;
        dialog.WindowInput += e => { if (e is InputEventKey { Pressed: true, Keycode: Key.Escape }) dialog.Hide(); };
        var surface = dialog.Put(new PanelContainer());
        surface.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        surface.AddThemeStyleboxOverride("panel", Box(new Color("f6f9ff"), 18, 0));
        var stack = surface.Put(new VBoxContainer());
        stack.AddThemeConstantOverride("separation", 9);
        var top = stack.Put(new HBoxContainer());
        top.Put(LabelOf("設定", 23));
        top.ActionButton("保存先", () => OS.ShellOpen(folder));
        top.ActionButton("中央へ", reset);
        top.ActionButton("終了", quit);
        scroller = stack.Put(new ScrollContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true
        });
        content = scroller.Put(new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        content.AddThemeConstantOverride("separation", 7);
        error = stack.Put(LabelOf("", 14, true)).Font(14, new Color("aa3540"));
        var buttons = stack.Put(new HBoxContainer());
        buttons.ActionButton("再読込", () => { try { reload(); dialog.Hide(); } catch (Exception e) { error.Text = e.Message; } });
        buttons.Put(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        buttons.ActionButton("キャンセル", dialog.Hide);
        buttons.ActionButton("  保存して適用  ", () =>
        {
            try { commit(collect()); dialog.Hide(); }
            catch (Exception e) { error.Text = e.Message; }
        }, true);
    }
    private void Heading(string title) => content.Put(LabelOf(title, 16)).Font(16, Blue);
    private HBoxContainer Row(string title)
    {
        var row = content.Put(new HBoxContainer());
        var label = row.Put(LabelOf(title, 14));
        label.SizeFlagsHorizontal = Control.SizeFlags.Fill;
        label.CustomMinimumSize = new(154, 30);
        label.VerticalAlignment = VerticalAlignment.Center;
        return row;
    }
    private LineEdit Edit(string title, string value) =>
        StyleEdit(Row(title).Put(new LineEdit { Text = value, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill }));
    private static LineEdit StyleEdit(LineEdit field)
    {
        field.AddThemeStyleboxOverride("normal", Box(new Color("e4edfc"), 7, 7));
        field.AddThemeColorOverride("caret_color", Blue);
        return field.Font(15, Ink);
    }
    private Func<int> Number(string title, int value, int min, int max)
    {
        var spin = Row(title).Put(new SpinBox { MinValue = min, MaxValue = max, Value = value, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        StyleEdit(spin.GetLineEdit());
        return () => { spin.Apply(); return (int)spin.Value; };
    }
    private CheckBox Toggle(string title, bool value) =>
        Row(title).Put(new CheckBox { ButtonPressed = value });
    private Func<string> Choice(string title, string value, params string[] options)
    {
        var menu = Row(title).Put(new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        menu.AddThemeStyleboxOverride("normal", Box(new Color("e4edfc"), 7, 7));
        menu.Font(15, Ink);
        foreach (var s in options) menu.AddItem(s);
        menu.Select(Array.IndexOf(options, value));
        return () => options[menu.Selected];
    }
    public void Hide() => dialog.Hide();
    public void Open(Preferences p, IEnumerable<KeyValuePair<string, string>> providers, Action<string> run,
        string status, Vector2I center, int screen)
    {
        if (Visible) { dialog.GrabFocus(); return; }
        foreach (Node n in content.GetChildren()) { content.RemoveChild(n); n.QueueFree(); }
        error.Text = "";
        scroller.ScrollVertical = 0;
        Heading("機能を実行");
        var list = content.Put(new HBoxContainer());
        foreach (var entry in providers)
            list.ActionButton(entry.Value, () => { dialog.Hide(); run(entry.Key); });
        Heading("キャラクター");
        content.Put(LabelOf(status, 14, true));
        var model = Edit("VRM ファイル", p.Model);
        var browse = (HBoxContainer)model.GetParent();
        browse.ActionButton("選択", () =>
        {
            var picker = dialog.Put(new FileDialog
            {
                Access = FileDialog.AccessEnum.Filesystem,
                FileMode = FileDialog.FileModeEnum.OpenFile,
                Filters = ["*.vrm ; VRM"],
                UseNativeDialog = true,
                Title = "モデルを選択"
            });
            picker.FileSelected += s => { model.Text = s; picker.QueueFree(); };
            picker.Canceled += picker.QueueFree;
            picker.PopupCenteredRatio();
        });
        var data = Edit("個体定義 JSON", p.Character);
        var scale = Number("表示倍率 (%)", p.Scale, 60, 160);
        var width = Number("吹き出し幅", p.BubbleWidth, 280, 600);
        var font = Number("文字サイズ", p.FontSize, 13, 28);
        var speed = Number("スクロール (px/秒)", p.ScrollSpeed, 0, 160);
        var fx = Toggle("エフェクト", p.Effects);
        var sound = Choice("音声", p.AudioMode, "ClipThenProcedural", "ClipOnly", "Off");
        var volume = Number("音量 (%)", p.Volume, 0, 100);
        Heading("会話と操作");
        var url = Edit("Python 接続先", p.Endpoint);
        var timeout = Number("応答期限 (秒)", p.Timeout, 1, 600);
        var auto = Toggle("自律発話", p.AutoTalk);
        var interval = Number("間隔 (秒)", p.Interval, 1, 86400);
        var top = Toggle("最前面", p.Topmost);
        var task = Toggle("タスクバーに表示", p.Taskbar);
        var drag = Toggle("ドラッグ移動", p.Drag);
        var ask = Edit("会話キー", p.RequestKey);
        var settings = Edit("設定キー", p.SettingsKey);
        Heading("診断");
        var level = Choice("ログレベル", p.Level, "Information", "Warning", "Off");
        var file = Toggle("ログを保存", p.FileLog);
        var days = Number("保持日数", p.RetentionDays, 1, 365);
        collect = () => p with
        {
            Model = model.Text.Trim(),
            Character = data.Text.Trim(),
            Endpoint = url.Text.Trim(),
            Timeout = timeout(),
            Scale = scale(),
            BubbleWidth = width(),
            FontSize = font(),
            ScrollSpeed = speed(),
            Effects = fx.ButtonPressed,
            Volume = volume(),
            AudioMode = sound(),
            AutoTalk = auto.ButtonPressed,
            Interval = interval(),
            Topmost = top.ButtonPressed,
            Taskbar = task.ButtonPressed,
            Drag = drag.ButtonPressed,
            RequestKey = ask.Text,
            SettingsKey = settings.Text,
            Level = level(),
            FileLog = file.ButtonPressed,
            RetentionDays = days()
        };
        dialog.Size = new Vector2I(510, 630).Min(WindowsHost.Area(screen).Size - new Vector2I(36, 72));
        dialog.Position = WindowsHost.Fit(center - dialog.Size / 2, dialog.Size);
        dialog.Show();
        dialog.GrabFocus();
    }
}
