using Godot;
using System;
using System.Linq;

/// <summary>実モデルの姿勢・表情・再読込を独立シーンで確認する。未指定の場合は local 内の検証素材を使用する。</summary>
public partial class AvatarCheck : Node
{
    private readonly AvatarView view = new();
    private string path;
    private int frame;
    private Quaternion[] initial;
    private SubViewport viewport;

    /// <inheritdoc/>
    public override void _Ready()
    {
        path = OS.GetCmdlineUserArgs().FirstOrDefault() ?? ProjectSettings.GlobalizePath("res://local/AliciaSolid.vrm");
        viewport = new SubViewport
        {
            Size = new Vector2I(360, 500),
            TransparentBg = true,
            Msaa3D = Viewport.Msaa.Msaa4X,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always
        };
        AddChild(viewport);
        viewport.AddChild(view);
        view.LoadModel(path);
        GD.Print(view.Status);
    }

    private Quaternion[] Rotations() => view.FindChildren("*", "Skeleton3D", true, false).Cast<Skeleton3D>()
        .SelectMany(sk => Enumerable.Range(0, sk.GetBoneCount()).Select(sk.GetBonePoseRotation)).ToArray();

    private bool HasExpression() => view.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>()
        .Any(m => Enumerable.Range(0, m.GetBlendShapeCount()).Any(i => m.GetBlendShapeValue(i) > 0.2f));

    private void CheckPixels()
    {
        if (DisplayServer.GetName() == "headless") return;
        using var image = viewport.GetTexture().GetImage();
        if (image == null || image.GetUsedRect().Size.Y < 300 || image.GetPixel(0, 0).A > 0.1f)
            throw new InvalidOperationException("透過またはモデルの表示範囲を確認してください。");
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        try
        {
            frame++;
            if (frame <= 5) view.Animate("Idle", "neutral", 0, 1d / 30);
            else if (frame <= 25) view.Animate("Wave", "happy", 0, 1d / 30);
            if (frame == 5)
            {
                if (!view.Loaded) throw new InvalidOperationException(view.Status);
                CheckPixels();
                initial = Rotations();
                view.Animate("Talk", "neutral", 0.85f, 1d / 30);
                if (!HasExpression()) throw new InvalidOperationException("開口に未対応です。");
            }
            if (frame == 25)
            {
                if (initial.SequenceEqual(Rotations()) || !HasExpression()) throw new InvalidOperationException("姿勢か表情に変化がありません。");
                CheckPixels();
                view.LoadModel("");
                if (view.Loaded) throw new InvalidOperationException("代替表示への切り替えに失敗しました。");
            }
            if (frame == 30)
            {
                CheckPixels();
                view.LoadModel(path);
                if (!view.Loaded) throw new InvalidOperationException("再読み込みに失敗しました。");
                GD.Print("AvatarCheck OK ", DisplayServer.GetName());
                GetTree().Quit();
            }
        }
        catch (Exception e)
        {
            GD.PushError(e.ToString());
            GetTree().Quit(1);
        }
    }
}
