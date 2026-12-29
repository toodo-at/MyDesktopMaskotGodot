using System;
using Godot;
using MyDesktopMaskot.Core;
using static Widgets;

/// <summary>本文・画像・表を独立して配置する。読んでいる間は自動消去を保留する。</summary>
internal sealed class Bubble
{
    internal readonly Control Root = new() { Visible = false };
    private readonly PanelContainer panel;
    private readonly VBoxContainer body;
    private readonly ScrollContainer scroll;
    private readonly Label title;
    private readonly Polygon2D tail;
    private readonly Button pin;
    private readonly Journal log;
    private int limit;
    private double age, atEnd, scrollY;
    private bool pinned;
    private Label textLabel;
    private Tween fade;
    internal int Offset => scroll.ScrollVertical;
    internal bool Overflow => scroll.GetVScrollBar().Visible;
    internal void Bottom() => scroll.ScrollVertical = (int)scroll.GetVScrollBar().MaxValue;
    public bool Done => !Root.Visible || (!pinned && atEnd > 1.8);
    public bool Exited => !Root.Visible || fade == null || !fade.IsRunning();
    public Bubble(Node parent, Action close, Journal journal)
    {
        log = journal;
        parent.AddChild(Root);
        tail = Root.Put(new Polygon2D { Color = Colors.White });
        panel = Root.Put(new PanelContainer());
        var style = Box(Colors.White, 16, 20);
        style.ShadowColor = new Color("20345c30"); style.ShadowSize = 6;
        panel.AddThemeStyleboxOverride("panel", style);
        var column = panel.Put(new VBoxContainer());
        column.AddThemeConstantOverride("separation", 10);
        var header = column.Put(new HBoxContainer());
        title = header.Put(LabelOf(""));
        pin = header.ActionButton("固定", () => SetPinned(!pinned));
        header.ActionButton("閉じる", close);
        scroll = column.Put(new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled });
        body = scroll.Put(new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        body.AddThemeConstantOverride("separation", 10);
        scroll.GetVScrollBar().GuiInput += e => { if (e is InputEventMouseButton { Pressed: true }) SetPinned(true); };
        scroll.GuiInput += e =>
        {
            if (e is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown }) SetPinned(true);
        };
    }
    private void SetPinned(bool next) { scrollY = scroll.ScrollVertical; atEnd = 0; pinned = next; pin.Text = next ? "解除" : "固定"; }
    public void Layout(int width, int height, bool left)
    {
        Root.Size = new(width, height);
        limit = Math.Max(48, height - 100);
        panel.CustomMinimumSize = new(width, 0);
        panel.Size = new(width, 0);
        float x = left ? width : 0;
        tail.Polygon = [new(x, 45), new(x + (left ? 18 : -18), 62), new(x, 68)];
    }
    public bool Contains(Vector2 pos) => Root.Visible && panel.GetGlobalRect().HasPoint(pos);
    public void Restyle(Preferences p)
    {
        if (textLabel != null && GodotObject.IsInstanceValid(textLabel)) textLabel.Font(p.FontSize, Ink);
    }
    public void Hide() { fade?.Kill(); fade = null; Root.Hide(); }
    public void Finish()
    {
        if (!Root.Visible) return;
        fade?.Kill();
        fade = Root.CreateTween();
        fade.TweenProperty(Root, "modulate:a", 0f, 0.16);
    }
    public void Show(PresentationRequest request, Preferences p)
    {
        Hide();
        foreach (Node child in body.GetChildren()) { body.RemoveChild(child); child.QueueFree(); }
        SetPinned(false);
        age = atEnd = scrollY = 0;
        scroll.ScrollVertical = 0;
        var payload = request.Payload;
        bool progress = request.Presentation == "progress";
        bool result = request.Presentation == "result";
        var box = (StyleBoxFlat)panel.GetThemeStylebox("panel");
        box.BgColor = tail.Color = progress ? new Color("edf3ff") : result ? new Color("f8fffe") : Colors.White;
        title.Text = progress ? "応答を待っています" : result ? "お知らせ" : "メッセージ";
        title.Font(14, result ? Mint : Blue);
        pin.Visible = !progress;
        textLabel = null;
        if (!string.IsNullOrEmpty(request.Text))
        {
            textLabel = body.Put(LabelOf(request.Text, p.FontSize, true));
            textLabel.AddThemeConstantOverride("line_spacing", 4);
        }
        if (!string.IsNullOrEmpty(payload?.ImageId))
        {
            p.Media.TryGetValue(payload.ImageId, out var path);
            var texture = Picture(path);
            if (texture == null) { log.Warn("画像なし " + payload.ImageId); body.Put(LabelOf("画像を表示できません")); }
            else body.Put(new TextureRect
            {
                Texture = texture,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                CustomMinimumSize = new Vector2(0, Math.Min(texture.GetHeight(), payload.TableRows.Count > 0 ? 66 : 160))
            });
        }
        if (payload != null && payload.TableRows.Count > 0)
        {
            var cols = payload.TableColumns;
            var rows = payload.TableRows;
            int n = Math.Max(cols.Count, rows[0].Length);
            for (int row = -1; row < rows.Count; row++)
            {
                if (row < 0 && cols.Count == 0) continue;
                var band = body.Put(new PanelContainer());
                band.AddThemeStyleboxOverride("panel", Box(row < 0 ? new Color("d9f3ef") : new Color("f2f6fb"), 5, 6));
                var line = band.Put(new HBoxContainer());
                for (int j = 0; j < n; j++)
                {
                    string value = row < 0 ? (j < cols.Count ? cols[j].title : "") : (j < rows[row].Length ? rows[row][j] : "");
                    var cell = line.Put(LabelOf(value, Math.Max(13, p.FontSize - 2), true));
                    cell.SizeFlagsStretchRatio = j < cols.Count ? Math.Clamp(cols[j].width, 0.1f, 10f) : 1;
                }
            }
        }
        Root.Show();
        Root.Modulate = new Color(1, 1, 1, 0);
        fade = Root.CreateTween();
        fade.TweenProperty(Root, "modulate:a", 1f, 0.18);
    }
    public void Update(double dt, Preferences p)
    {
        if (!Root.Visible) return;
        float desired = Math.Clamp(body.GetCombinedMinimumSize().Y + 2, 32, limit);
        if (scroll.CustomMinimumSize.Y != desired)
        {
            scroll.CustomMinimumSize = new Vector2(0, desired);
            panel.Size = new Vector2(Root.Size.X, 0);
        }
        age += dt;
        if (pinned || age < 1) return;
        var bar = scroll.GetVScrollBar();
        if (bar.MaxValue - bar.Page <= scroll.ScrollVertical + 1) atEnd += dt;
        else
        {
            atEnd = 0;
            scrollY = Math.Max(scrollY, scroll.ScrollVertical) + p.ScrollSpeed * dt;
            scroll.ScrollVertical = (int)scrollY;
        }
    }
}
