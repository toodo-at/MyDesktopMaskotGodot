using Godot;
using System;
using System.IO;
using System.Linq;
using MyDesktopMaskot.Core;
using static Widgets;

/// <summary>一つの常駐ウィンドウで設定・セッション・表示の寿命を管理する。</summary>
public partial class Desktop : Node
{
    private Window window;
    private WindowsHost host;
    private SettingsStore store;
    private Preferences prefs = new();
    private Journal log;
    private OptionsWindow options;
    private DesktopSession session;
    private AvatarView avatar;
    private TextureRect model, effect;
    private SubViewport scene;
    private Sound sound;
    private Bubble bubble;
    private PanelContainer bar, composer;
    private LineEdit prompt;
    private Button sendButton;
    private StatusIndicator tray;
    private PresentationRequest current = new("Idle");
    private Chord ask, settings;
    private bool quitting, testing, loading = true;
    private double elapsed, fxAge;
    private string warning = "";
    private int modelX;
    internal static string Resolve(string path) => Path.GetFullPath(path, OS.HasFeature("editor") ?
        ProjectSettings.GlobalizePath("res://") : Path.GetDirectoryName(OS.GetExecutablePath()));

    /// <inheritdoc/>
    public override async void _Ready()
    {
        try
        {
            ReportLoading("設定と表示環境を準備しています");
            Initialize();
            if (quitting) return;
            ReportLoading("キャラクターの初期描画を確認しています");
            // 画面へ合成する前に SubViewport で初回のスキニングとシェーダー処理を済ませる。
            for (int i = 0; i < 2; i++)
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (quitting || !IsInsideTree()) return;
            loading = false;
            model.Show();
            bar.Show();
            CreateTray();
            Layout();
            session.Start();
            if (warning.Length > 0) OpenOptions();
            log.Info($"起動 透過={DisplayServer.IsWindowTransparencyAvailable()} トレイ={tray != null} 音声={AudioServer.GetDriverName()}");
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (quitting || !IsInsideTree()) return;
            ReportLoading("ready");
            if (testing) RunChecks();
        }
        catch (Exception ex)
        {
            log?.Warn("起動失敗 " + ex.Message);
            GD.PrintErr(ex);
            GetTree().Quit(1);
        }
    }

    private static void ReportLoading(string stage)
    {
        var path = System.Environment.GetEnvironmentVariable("MASCOT_READY_FILE");
        if (string.IsNullOrEmpty(path)) return;
        // 途中の文字列や書き込み中のファイルを読み手に見せない。
        var temp = path + ".tmp";
        File.WriteAllText(temp, stage);
        File.Move(temp, path, true);
    }

    private void Initialize()
    {
        testing = OS.GetCmdlineUserArgs().Contains("--smoke");
        window = GetWindow();
        window.TransparentBg = true;
        window.Transparent = true;
        GetTree().AutoAcceptQuit = false;
        window.CloseRequested += Shutdown;
        var folder = testing ? Resolve("local/smoke") : OS.GetUserDataDir();
        store = new SettingsStore(folder);
        if (testing) store.Save(new Preferences());
        log = new Journal(Path.Combine(folder, "logs"));
        host = new WindowsHost(window, log);
        scene = this.Put(new SubViewport
        {
            Size = new(360, 500),
            TransparentBg = true,
            OwnWorld3D = true,
            Msaa3D = Viewport.Msaa.Msaa4X,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always
        });
        avatar = scene.Put(new AvatarView());
        model = this.Put(new TextureRect
        {
            Texture = scene.GetTexture(),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = Control.MouseFilterEnum.Ignore
        });
        effect = this.Put(new TextureRect
        {
            Visible = false,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Size = new(40, 40),
            PivotOffset = new(20, 20),
            MouseFilter = Control.MouseFilterEnum.Ignore
        });
        sound = new Sound(this.Put(new AudioStreamPlayer()), log);
        bubble = new Bubble(this, Cancel, log);
        BuildBar();
        model.Hide();
        bar.Hide();
        window.MousePassthrough = true;
        options = new OptionsWindow(this, p => Configure(p, true), Shutdown, Center, Reload, folder);
        try { Configure(store.Read(), false); }
        catch (Exception ex)
        {
            warning = "設定を読み込めません。既定で起動しました。" + ex.Message;
            store.MarkRecovery();
            Configure(new Preferences(), false);
            log.Warn(warning);
        }
    }

    private void Reload()
    {
        try { Configure(store.Read(), false); warning = ""; }
        catch { store.MarkRecovery(); throw; }
    }
    private void Configure(Preferences p, bool save)
    {
        if (save) p = p with { X = prefs.X, Y = prefs.Y };
        p.Validate();
        var a = Chord.Parse(p.RequestKey);
        var b = Chord.Parse(p.SettingsKey);
        if (a == b) throw new ArgumentException("ショートカットが重複しています。");
        // 操作・音量等の変更では進行中の通信を維持する。再読込時は外部定義も交換する。
        if (save && p.Model == prefs.Model && p.Character == prefs.Character && p.Endpoint == prefs.Endpoint &&
            p.Timeout == prefs.Timeout && !store.Recovery)
        {
            store.Save(p);
            warning = "";
            prefs = p;
            ask = a; settings = b;
            log.Configure(p);
            Layout();
            if (!p.Effects) effect.Hide();
            sound.Apply(p);
            bubble.Restyle(p);
            return;
        }
        var path = Resolve(p.Model);
        if (loading) ReportLoading("個体定義と会話機能を読み込んでいます");
        var next = new DesktopSession(Resolve(p.Character), p.Endpoint, p.Timeout, Show, Clear,
            () => !sound.Playing && bubble.Done, s => { if (s.StartsWith("機能進捗")) log.Info(s); else log.Warn(s); }, finish: bubble.Finish, exitComplete: () => bubble.Exited);
        try { if (save) { store.Save(p); warning = ""; } } catch { next.Dispose(); throw; }
        session?.Dispose();
        Clear();
        session = next;
        ask = a; settings = b;
        prefs = p;
        log.Configure(p);
        if (loading) ReportLoading("画像と音声を読み込んでいます");
        Preload(p, log);
        sound.Preload(p);
        if (loading) ReportLoading("VRM の姿勢と表情を準備しています");
        avatar.LoadModel(path);
        if (avatar.Loaded) log.Info(avatar.Status); else log.Warn(avatar.Status);
        if (!avatar.Loaded) bar.TooltipText = avatar.Status;
        else bar.TooltipText = "";
        if (loading) return;
        Layout();
        session.Start();
    }

    private void Layout(int screen = -1)
    {
        if (screen < 0 && prefs.X.HasValue && prefs.Y.HasValue)
            screen = DisplayServer.GetScreenFromRect(new Rect2I(prefs.X.Value, prefs.Y.Value, 100, 100));
        var area = WindowsHost.Area(screen);
        float scale = Math.Min(prefs.Scale / 100f, Math.Min((area.Size.Y - 80) / 500f, (area.Size.X - 324) / 360f));
        scale = Math.Max(.4f, scale);
        int w = Math.Max(230, (int)(360 * scale)), h = (int)(500 * scale);
        int width = Math.Min(prefs.BubbleWidth, area.Size.X - w - 40);
        var size = new Vector2I(w + width + 36, h + 64);
        host.Place(prefs, size, tray != null);
        bool left = !prefs.BubbleRight;
        modelX = left ? width + 28 : 8;
        int textX = left ? 10 : w + 26;
        model.Position = new(modelX, 4); model.Size = new(w, h);
        bar.Position = new(modelX + (w - 214) / 2, h + 6);
        bar.Size = new(214, 46);
        bubble.Root.Position = new(textX, 18);
        bubble.Layout(width, h - 4, left);
        composer.Position = new(textX, h + 4);
        composer.Size = new(width, 48);
    }
    private void BuildBar()
    {
        bar = this.Put(new PanelContainer());
        bar.AddThemeStyleboxOverride("panel", Box(Colors.White, 7, 15));
        var buttons = bar.Put(new HBoxContainer());
        foreach (var btn in new[]{buttons.ActionButton("話す",Compose,true),buttons.ActionButton("時計",()=>session.Clock()),
            buttons.ActionButton("設定",OpenOptions)})
            btn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        composer = this.Put(new PanelContainer { Visible = false });
        composer.AddThemeStyleboxOverride("panel", Box(Colors.White, 7, 14));
        var row = composer.Put(new HBoxContainer());
        prompt = row.Put(new LineEdit { MaxLength = 3500, PlaceholderText = "質問を入力", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill }).Font(15, Ink);
        prompt.AddThemeStyleboxOverride("normal", Box(new Color("edf3ff"), 6, 8));
        prompt.AddThemeColorOverride("font_placeholder_color", new Color("607598"));
        prompt.AddThemeColorOverride("caret_color", Blue);
        prompt.TextSubmitted += _ => Send();
        sendButton = row.ActionButton("送信", Send, true);
        row.ActionButton("閉じる", () => composer.Hide());
    }
    private void Compose()
    {
        if (quitting) return;
        options.Hide();
        composer.Show(); window.GrabFocus(); prompt.GrabFocus();
    }
    private void Send()
    {
        if (session.IsRequesting) return;
        if (session.Request(prompt.Text.Trim())) { prompt.Clear(); composer.Hide(); }
    }
    private void CreateTray()
    {
        if (!DisplayServer.HasFeature(DisplayServer.Feature.StatusIndicator)) return;
        var icon = Picture("Media/windows_tray_icon.png");
        if (icon == null) return;
        var menu = this.Put(new PopupMenu { Name = "TrayMenu", PreferNativeMenu = true });
        string[] labels = ["話す", "時計", "設定", "画面中央へ", "終了"];
        Action[] actions = [Compose, () => session.Clock(), OpenOptions, Center, Shutdown];
        foreach (var label in labels) menu.AddItem(label);
        menu.IndexPressed += index => actions[index]();
        tray = this.Put(new StatusIndicator { Icon = icon, Tooltip = "デスクトップマスコット", Menu = new NodePath("../TrayMenu") });
    }
    private void OpenOptions()
    {
        if (quitting) return;
        options.Open(prefs, session.Providers, id => { if (!quitting) session.Execute(id); }, warning + " " + avatar.Status,
            window.Position + window.Size / 2, window.CurrentScreen);
    }
    private void Center()
    {
        var area = WindowsHost.Area(window.CurrentScreen);
        var pos = area.Position + (area.Size - window.Size) / 2;
        window.Position = pos;
        SavePosition(pos);
    }
    private void SavePosition(Vector2I pos)
    {
        prefs = prefs with { X = pos.X, Y = pos.Y };
        if (!store.Recovery)
            try { store.Save(prefs); } catch (Exception e) { log.Warn(e.Message); }
    }
    private void Show(PresentationRequest next)
    {
        Clear();
        current = next;
        if (!string.IsNullOrEmpty(next.Text) || !string.IsNullOrEmpty(next.Payload?.ImageId) || next.Payload?.TableRows.Count > 0) bubble.Show(next, prefs);
        sound.Start(next, prefs);
        if (prefs.Effects && prefs.Media.TryGetValue(next.Effect, out string path))
        {
            effect.Texture = Picture(path);
            effect.Visible = effect.Texture != null;
            fxAge = 0;
        }
    }
    private void Clear()
    {
        current = new("Idle");
        sound.Stop(); effect.Hide(); bubble.Hide();
    }
    private void Cancel() { session.Cancel(); Clear(); }
    private void Shutdown()
    {
        if (quitting) return;
        quitting = true;
        if (loading) { GetTree().Quit(); return; }
        options.Hide(); composer.Hide();
        session.BeginShutdown();
    }

    /// <inheritdoc/>
    public override void _Input(InputEvent e)
    {
        if (loading || quitting || options.Visible) return;
        if (e is InputEventKey { Pressed: true, Echo: false } k)
        {
            if (settings.Matches(k)) OpenOptions();
            else if (ask.Matches(k)) session.Request();
            else if (k.Keycode == Key.Escape) { if (composer.Visible) composer.Hide(); else Cancel(); }
            else return;
            GetViewport().SetInputAsHandled();
        }
        if (e is not InputEventMouseButton m) return;
        if (m.ButtonIndex == MouseButton.Left && !m.Pressed && host.Pressed) { Release(); return; }
        if (!m.Pressed || !HitAvatar(m.Position)) return;
        if (m.ButtonIndex == MouseButton.Right) OpenOptions();
        if (m.ButtonIndex == MouseButton.Left) host.Press();
    }
    private void Release()
    {
        if (host.Release())
        {
            var pos = host.Requested;
            var avatarLeft = pos.X + modelX;
            int screen = DisplayServer.GetScreenFromRect(new Rect2I(avatarLeft, pos.Y, (int)model.Size.X, (int)model.Size.Y));
            var area = WindowsHost.Area(screen);
            bool right = avatarLeft + model.Size.X / 2 < area.GetCenter().X;
            if (right != prefs.BubbleRight || window.Size.X > area.Size.X || window.Size.Y > area.Size.Y)
            {
                prefs = prefs with { BubbleRight = right, X = avatarLeft - (right ? 8 : window.Size.X - (int)model.Size.X - 8), Y = pos.Y };
                Layout(screen);
            }
            var actual = WindowsHost.Fit(host.Requested, window.Size);
            window.Position = actual;
            SavePosition(actual);
        }
        else if (!session.IsRequesting) session.Interact();
    }
    private bool HitAvatar(Vector2 pos)
    {
        if (!model.GetRect().HasPoint(pos)) return false;
        var point = (Vector2I)((pos - model.Position) / model.Size * scene.Size);
        using var frame = scene.GetTexture().GetImage();
        return frame != null && frame.GetPixelv(point.Clamp(Vector2I.Zero, scene.Size - Vector2I.One)).A > .05f;
    }
    private void HitTest()
    {
        // Windows ではポリゴン外の描画も切れるため、カーソル直下だけを判定する。
        var point = DisplayServer.MouseGetPosition() - window.Position;
        bool pass = !host.Pressed && new Rect2I(Vector2I.Zero, window.Size).HasPoint(point)
            && !bar.GetRect().HasPoint(point) && !(composer.Visible && composer.GetRect().HasPoint(point))
            && !bubble.Contains(point) && !HitAvatar(point);
        if (window.MousePassthrough != pass) window.MousePassthrough = pass;
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        if (loading || session == null) return;
        elapsed += delta;
        if (host.Pressed)
        {
            host.Move(prefs.Drag);
            if (!Input.IsMouseButtonPressed(MouseButton.Left)) Release();
        }
        if (elapsed > .030) { HitTest(); elapsed = 0; }
        sendButton.Disabled = session.IsRequesting;
        session.Tick(prefs.AutoTalk, prefs.Interval, options.Visible || composer.Visible);
        if (quitting && session.IsShutdownComplete) { GetTree().Quit(); return; }
        bubble.Update(delta, prefs);
        avatar.Animate(host.Pressed ? "Touch" : current.Action, current.Expression, sound.Mouth(), delta);
        if (effect.Visible)
        {
            fxAge += delta;
            effect.Position = model.Position + new Vector2(model.Size.X * .71f, model.Size.Y * .21f - 44 * (float)fxAge);
            effect.Rotation = (float)fxAge;
            effect.Modulate = new Color(1, 1, 1, Math.Max(0, 1 - (float)fxAge));
            if (fxAge >= 1) effect.Hide();
        }
    }
    /// <inheritdoc/>
    public override void _ExitTree()
    {
        session?.Dispose();
        ReleasePictures();
        if (tray != null) tray.Visible = false;
        log?.Info("終了");
    }
}
