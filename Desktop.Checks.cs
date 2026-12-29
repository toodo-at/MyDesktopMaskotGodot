using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using MyDesktopMaskot.Core;

public partial class Desktop
{
    // --smoke は専用の保存領域を使い、利用者の会話・設定を参照しない。
    private async void RunChecks()
    {
        async Task Wait(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
        void Check(bool ok, string name)
        {
            GD.Print(name, " = ", ok);
            if (!ok) throw new Exception(name);
        }
        async Task Shot(string name, Window target = null)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = (target ?? window).GetTexture().GetImage();
            if (target == null) Check(image.GetPixel(0, 0).A == 0, name+" 背景アルファ");
            Check(image.SavePng(Resolve("local/" + name + ".png")) == Error.Ok, name);
        }
        try
        {
            Check(avatar.Loaded, "VRM");
            Check(sound.Playing, "AudioStreamPlayer");
            float peak = -100;
            float mouth = 0;
            for (int i = 0; i < 9; i++)
            {
                await Wait(.03);
                peak = Math.Max(peak, AudioServer.GetBusPeakVolumeLeftDb(0, 0));
                mouth = Math.Max(mouth, sound.Mouth());
            }
            GD.Print("Master dB=", peak, " mouth=", mouth);
            Check(peak > -70 && mouth > .01f, "音声バスと口の同期");
            await Shot("hello");
            Check(window.Transparent && DisplayServer.IsWindowTransparencyAvailable(), "透明");
            Check(window.AlwaysOnTop && tray != null && tray.GetRect().Size.X > 0, "最前面・トレイ");
            Check(tray.Menu.ToString().Length > 0, "トレイメニュー");
            GetNode<PopupMenu>("TrayMenu").EmitSignal(PopupMenu.SignalName.IndexPressed, 1);
            Check(session.IsBusy, "トレイからの時計要求");
            await Wait(.55);
            await Shot("clock");
            Check(current.Payload?.TableRows.Count > 0, "表");
            _Input(new InputEventKey { Pressed = true, CtrlPressed = true, Keycode = Key.Comma });
            Check(options.Visible, "設定ショートカット");
            await Wait(.45);
            await Shot("options", options.Dialog);
            options.Hide();
            var original = prefs;
            var area = WindowsHost.Area(window.CurrentScreen);
            Check(HitAvatar(model.Position + model.Size * new Vector2(.50f, .3f)) && !HitAvatar(model.Position), "モデルと背景の入力判定");
            GD.Print("drag origin=", window.Position, " area=", area);
            host.Press();
            host.Move(true, DisplayServer.MouseGetPosition() + area.Position - window.Position - new Vector2I(modelX, 0));
            Release();
            await Wait(.3);
            GD.Print("drag result=", window.Position, " config=", prefs.X, " right=", prefs.BubbleRight);
            Check(prefs.BubbleRight && store.Read().X == window.Position.X, "左端・位置復元");
            await Shot("left");
            if (DisplayServer.GetScreenCount() > 1)
            {
                var target = WindowsHost.Area((window.CurrentScreen + 1) % DisplayServer.GetScreenCount());
                host.Press();
                host.Move(true, DisplayServer.MouseGetPosition() + target.End - window.Size - window.Position);
                Release();
                await Wait(.3);
                Check(target.Encloses(new Rect2I(window.Position, window.Size)) && !prefs.BubbleRight, "別画面の右端");
            }
            Configure(original with { Volume = 0 }, false);
            Check(!sound.Playing, "消音");
            Configure(original, false);
            Cancel();
            Show(new PresentationRequest("Talk", text: string.Concat(Enumerable.Repeat("長文の折り返しとスクロールを確認します。", 70)) + "末尾"));
            await Wait(.45);
            await Shot("long");
            Check(bubble.Overflow, "長文");
            await Wait(1.3);
            Check(bubble.Offset > 0, "自動スクロール");
            bubble.Bottom();
            await Wait(.25);
            await Shot("end");
            await Wait(2);
            Check(bubble.Done, "長文の末尾で完了");
            Cancel();
            Compose();
            prompt.Text = "3と6を足すと？数字のみで答えてください。";
            await Wait(.3);
            await Shot("compose");
            Send();
            for (int i = 0; i < 450 && session.IsRequesting; i++) await Wait(.1);
            await Wait(.5);
            GD.Print("検証用応答 ", current.Text);
            await Shot("answer");
            if (OS.GetCmdlineUserArgs().Contains("--live"))
            {
                Check(current.Text.Contains('9') && current.Presentation == "result", "実モデル");
                Check(session.Request("植物について長い説明をしてください。"), "生成開始");
                await Wait(.15);
                Check(session.IsRequesting, "生成待ち");
                Configure(original with { Volume = 0 }, true);
                Check(session.IsRequesting, "音量変更時の通信継続");
                _Input(new InputEventKey { Pressed = true, Keycode = Key.Escape });
                Check(!session.IsRequesting && !bubble.Root.Visible, "Esc取消");
            }
            Check(WindowsHost.Fit(window.Position, window.Size) == window.Position, "画面内");
            Configure(original with { Endpoint = "http://127.0.0.1:1/chat" }, false);
            _Input(new InputEventKey { Pressed = true, CtrlPressed = true, ShiftPressed = true, Keycode = Key.Space });
            for (int i = 0; i < 60 && session.IsRequesting; i++) await Wait(.1);
            Check(current.Text.Contains("Python"), "接続失敗・会話ショートカット");
            Check(session.Clock(), "障害後の時計");
            await Wait(.35);
            Check(current.Payload?.TableRows.Count > 0, "オフライン時刻");
            var corrupt = "{broken";
            System.IO.File.WriteAllText(store.FileName, corrupt);
            try { Reload(); throw new Exception("設定破損を受理"); }
            catch (System.Text.Json.JsonException) { Check(store.Recovery && System.IO.File.ReadAllText(store.FileName) == corrupt, "設定破損の保護"); }
            store.Save(original);
            Check(store.Read().Endpoint == original.Endpoint, "保存・再読込");
            GD.Print("SMOKE PASS");
            Shutdown();
        }
        catch (Exception e) { GD.PrintErr(e); GetTree().Quit(1); }
    }
}
