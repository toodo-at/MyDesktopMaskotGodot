using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

/// <summary>VRM 表示の所有者。親が管理する SubViewport 内でモデルと撮影環境を交換する。</summary>
public partial class AvatarView : Node3D
{
    /// <summary>代替表示・設定エラーを含む読み込み結果。</summary>
    public string Status { get; private set; } = "";
    /// <summary>実モデルが読み込めたかどうか。</summary>
    public bool Loaded { get; private set; }

    private sealed record Motion(float Tilt = 0, float Nod = 0, float Wave = 0, float Speed = 1, float Bounce = 0);
    private sealed class Mapping
    {
        public float YawDegrees { get; set; }
        public float Zoom { get; set; } = 1;
        public float ArmDegrees { get; set; } = 69;
        public Dictionary<string, string> Expressions { get; set; } = new();
        public Dictionary<string, int> Bones { get; set; } = new();
        public Dictionary<string, Motion> Motions { get; set; } = new();
    }

    private readonly Dictionary<string, Motion> motions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Idle"] = new(),
        ["Talk"] = new(2, 4, 0, 2.8f),
        ["Think"] = new(-10, 2, 0, 0.6f),
        ["Touch"] = new(8, 4, 0, 2, 0.018f),
        ["Wave"] = new(-5, 2, 1, 1.8f, 0.01f)
    };
    private readonly record struct Joint(Skeleton3D Skeleton, int Index, Quaternion Rest, Quaternion WorldRest);
    private readonly record struct Shape(MeshInstance3D Mesh, int Index, float Weight);
    private readonly Dictionary<string, Joint> joints = new();
    private readonly Dictionary<string, List<Shape>> shapes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(MeshInstance3D, int), float> weights = new();
    private Mapping map = new();
    private Node3D stage, pivot;
    private MeshInstance3D fallbackMouth;
    private float height, elapsed, tilt, nod, wave, bounce, intensity;
    private string face = "neutral";

    /// <summary>メインスレッドでローカル VRM と任意の同名 .avatar.json を読み込む。</summary>
    public void LoadModel(string absolutePath)
    {
        if (stage != null)
        {
            RemoveChild(stage);
            stage.QueueFree();
        }
        stage = new Node3D();
        AddChild(stage);
        pivot = new Node3D();
        stage.AddChild(pivot);
        map = new();
        joints.Clear();
        shapes.Clear();
        weights.Clear();
        elapsed = tilt = nod = wave = bounce = intensity = 0;
        Loaded = false;
        fallbackMouth = null;
        height = 1.7f;
        var warning = "";
        try
        {
            if (!File.Exists(absolutePath)) throw new FileNotFoundException("VRM が見つかりません。");
            var vrm = new VrmData(absolutePath);
            var settings = Path.ChangeExtension(absolutePath, ".avatar.json");
            if (File.Exists(settings))
            {
                try
                {
                    var config = JsonSerializer.Deserialize<Mapping>(File.ReadAllText(settings), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (config?.Bones == null || config.Expressions == null || config.Motions == null ||
                        config.Motions.Values.Any(m => m == null) || config.Expressions.Values.Any(string.IsNullOrWhiteSpace))
                        throw new InvalidDataException();
                    if (config.YawDegrees is < -360 or > 360 || config.Zoom is < 0.5f or > 2 ||
                        config.ArmDegrees is < 0 or > 90 || config.Motions.Values.Any(m =>
                            m.Tilt is < -90 or > 90 || m.Nod is < -90 or > 90 || m.Wave is < 0 or > 1 ||
                            m.Speed is < 0 or > 10 || m.Bounce is < 0 or > 0.25f)) throw new InvalidDataException();
                    map = config;
                }
                catch (Exception)
                {
                    warning = " 対応表が不正なため既定値を使用。";
                }
            }
            using var importer = new GltfDocument();
            using var state = new GltfState();
            var result = importer.AppendFromBuffer(vrm.Glb, "", state);
            if (result != Error.Ok) throw new InvalidDataException($"glTF 読み込み失敗 ({result})。");
            if (importer.GenerateScene(state) is not Node3D model)
                throw new InvalidDataException("3D シーンを生成できません。");
            pivot.AddChild(model);
            var bounds = BindModel(vrm);
            if (!float.IsFinite(bounds.Size.Y) || bounds.Size.Y < 0.01f || bounds.Size.Y > 100)
                throw new InvalidDataException("モデルの寸法が不正です。");
            height = bounds.Size.Y;
            model.Position -= new Vector3(bounds.GetCenter().X, bounds.Position.Y, bounds.GetCenter().Z);
            pivot.RotationDegrees = new Vector3(0, (vrm.Legacy ? 180 : 0) + map.YawDegrees, 0);
            Loaded = true;
            Status = $"VRM {(vrm.Legacy ? "0.x" : "1.0")}・ボーン {joints.Count}・表情 {shapes.Count}" + warning;
        }
        catch (Exception ex)
        {
            foreach (var node in pivot.GetChildren()) node.Free();
            joints.Clear();
            shapes.Clear();
            weights.Clear();
            map = new();
            Status = "代替表示 " + ex.Message;
            CreateFallback();
        }

        var camera = new Camera3D
        {
            Projection = Camera3D.ProjectionType.Orthogonal,
            Size = height * 1.085f / Mathf.Clamp(map.Zoom, 0.5f, 2f),
            Position = new Vector3(0, height * 0.505f, height * 2.2f),
            Near = 0.001f, Far = height * 5, Current = true
        };
        stage.AddChild(camera);
        stage.AddChild(new DirectionalLight3D { RotationDegrees = new(-32, -28, 0), LightEnergy = 1.05f });
        stage.AddChild(new DirectionalLight3D { RotationDegrees = new(20, 40, 0), LightEnergy = 0.6f, LightColor = new("dbe7ff") });
        Animate("Idle", "neutral", 0, 0);
    }

    private Aabb BindModel(VrmData vrm)
    {
        var skeletons = pivot.FindChildren("*", "Skeleton3D", true, false).Cast<Skeleton3D>().ToArray();
        foreach (var (name, value) in map.Bones) vrm.Bones[name] = value;
        foreach (var (key, id) in vrm.Bones)
            foreach (var sk in skeletons)
            {
                int index = sk.FindBone(VrmData.NodeName(id));
                if (index < 0) continue;
                joints[key] = new(sk, index, sk.GetBonePoseRotation(index),
                    (sk.GlobalBasis * sk.GetBoneGlobalRest(index).Basis).GetRotationQuaternion());
                break;
            }

        var meshes = pivot.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>()
            .Where(m => m.Mesh != null).ToArray();
        Aabb? bounds = null;
        var solid = Toon(false);
        var cut = Toon(true);
        foreach (var mesh in meshes)
        {
            for (int i = 0; i < mesh.Mesh.GetSurfaceCount(); i++) ShadeSurface(mesh, i, solid, cut);
            var box = pivot.GlobalTransform.AffineInverse() * mesh.GlobalTransform * mesh.GetAabb();
            bounds = bounds?.Merge(box) ?? box;
        }

        foreach (var (key, binds) in vrm.Expressions)
            foreach (var bind in binds)
            {
                var mesh = meshes.FirstOrDefault(m => m.Name == VrmData.NodeName(bind.Node));
                if (mesh?.Mesh == null || (uint)bind.Index >= mesh.GetBlendShapeCount()) continue;
                if (!shapes.TryGetValue(key, out var values)) shapes[key] = values = new();
                values.Add(new(mesh, bind.Index, Mathf.Clamp(bind.Weight, 0, 1)));
                weights[(mesh, bind.Index)] = 0;
            }
        return bounds ?? throw new InvalidDataException("表示可能なメッシュがありません。");
    }

    /// <summary>意味名を揺れ・姿勢・表情へ変換する。mouth は呼び出し元が渡す開口率（0〜1）。</summary>
    public void Animate(string motion, string expression, float mouth, double delta)
    {
        if (pivot == null) return;
        float dt = Mathf.Clamp((float)delta, 0, 0.1f);
        elapsed += dt;
        var action = motion ?? "Idle";
        var pose = map.Motions.GetValueOrDefault(action) ?? motions.GetValueOrDefault(action) ?? motions["Idle"];
        var ease = 1 - Mathf.Exp(-9 * dt);
        float breath = Mathf.Sin(elapsed * 2.35f);
        float rhythm = Mathf.Sin(elapsed * 2.35f * pose.Speed);
        tilt = Mathf.Lerp(tilt, pose.Tilt + breath * 1.6f, ease);
        nod = Mathf.Lerp(nod, pose.Nod * rhythm, ease);
        wave = Mathf.Lerp(wave, Mathf.Clamp(pose.Wave, 0, 1), ease);
        bounce = Mathf.Lerp(bounce, pose.Bounce * Mathf.Abs(rhythm), ease);
        pivot.Position = Vector3.Up * height * (breath * 0.002f + bounce);
        float arm = Mathf.Clamp(map.ArmDegrees, 0, 90);
        float side = joints.TryGetValue("leftUpperArm", out var left) &&
            left.Skeleton.GetBoneGlobalRest(left.Index).Origin.X > 0 ? -1 : 1;
        RotateJoint("leftUpperArm", 0, 0, side * (arm + breath));
        RotateJoint("rightUpperArm", 0, 0, side * Mathf.Lerp(-arm - breath, 18, wave));
        RotateJoint("rightLowerArm", 0, 0, side * wave * (69 + 16 * Mathf.Sin(elapsed * 7)));
        RotateJoint("spine", breath, 0, tilt * 0.22f);
        RotateJoint("head", nod, Mathf.Sin(elapsed * 1.3f) * 4, tilt);
        mouth = Mathf.Clamp(mouth, 0, 1);
        if (fallbackMouth != null)
        {
            fallbackMouth.Scale = new(1, 1 + 3 * mouth, 1);
            pivot.RotationDegrees = new(nod, 0, tilt * 0.4f);
            return;
        }

        if (face != expression) { face = expression ?? "neutral"; intensity = 0; }
        intensity = Mathf.Lerp(intensity, 0.56f, ease);
        foreach (var key in weights.Keys) weights[key] = 0;
        float blink = Mathf.Max(0, 1 - Mathf.Abs(elapsed % 4.2f - 3.4f) * 11);
        AddShape(face, intensity * (1 - blink), face switch { "happy" => "joy", "sad" => "sorrow", _ => "neutral" });
        AddShape("blink", blink);
        AddShape("mouth", mouth, "aa", "a");
        foreach (var ((mesh, index), value) in weights)
            if (!Mathf.IsEqualApprox(mesh.GetBlendShapeValue(index), value)) mesh.SetBlendShapeValue(index, value);
    }

    private void RotateJoint(string name, float x, float y, float z)
    {
        if (!joints.TryGetValue(name, out var j)) return;
        var rotation = Quaternion.FromEuler(new Vector3(x, y, z) * (Mathf.Pi / 180));
        j.Skeleton.SetBonePoseRotation(j.Index, j.Rest * j.WorldRest.Inverse() * rotation * j.WorldRest);
    }

    private void AddShape(string key, float value, string alternative = "", string last = "")
    {
        if (!shapes.TryGetValue(map.Expressions.GetValueOrDefault(key) ?? key, out var values)
            && !shapes.TryGetValue(alternative, out values) && !shapes.TryGetValue(last, out values)) return;
        foreach (var bind in values)
            weights[(bind.Mesh, bind.Index)] = Mathf.Min(1, weights[(bind.Mesh, bind.Index)] + bind.Weight * value);
    }

    private static void ShadeSurface(MeshInstance3D instance, int i, Shader opaque, Shader cutout)
    {
        // KHR_materials_unlit の画像がある場合だけ陰影を加える。PBR は Godot のまま利用する。
        if (instance.Mesh.SurfaceGetMaterial(i) is not StandardMaterial3D mat ||
            mat.ShadingMode != BaseMaterial3D.ShadingModeEnum.Unshaded || mat.AlbedoTexture == null) return;
        var surface = new ShaderMaterial { Shader = mat.Transparency == BaseMaterial3D.TransparencyEnum.Disabled ? opaque : cutout };
        surface.SetShaderParameter("base_map", mat.AlbedoTexture);
        surface.SetShaderParameter("tint", mat.AlbedoColor);
        instance.SetSurfaceOverrideMaterial(i, surface);
    }

    private static Shader Toon(bool alpha) => new Shader
    {
        Code = """
            shader_type spatial;
            render_mode unshaded, cull_back;
            uniform sampler2D base_map : source_color, filter_linear_mipmap_anisotropic;
            uniform vec4 tint : source_color;
            void fragment() {
                vec4 base = texture(base_map, UV) * tint;
                vec3 n = normalize(NORMAL);
                float light = smoothstep(-0.09, 0.04, dot(n, normalize(vec3(-0.35, 0.65, 0.8))));
                float edge = smoothstep(0.01, 0.25, abs(n.z));
                ALBEDO = base.rgb * mix(vec3(0.79, 0.76, 0.88), vec3(0.995), light) * mix(0.76, 1.0, edge);
            """ + (alpha ? "ALPHA = base.a; ALPHA_SCISSOR_THRESHOLD = 0.35;" : "") + "}"
    };

    private void CreateFallback()
    {
        MeshInstance3D Orb(Vector3 position, Vector3 scale, string color)
        {
            var part = new MeshInstance3D
            {
                Mesh = new SphereMesh(), Position = position, Scale = scale,
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new(color), Roughness = 0.5f }
            };
            pivot.AddChild(part);
            return part;
        }
        Orb(new(0, 0.56f, 0), new(0.68f, 0.87f, 0.64f), "adc9ff");
        Orb(new(0, 1.15f, 0), new(1.04f, 0.84f, 0.78f), "f5fbff");
        Orb(new(0, 1.13f, 0.25f), new(0.9f, 0.55f, 0.4f), "24345b");
        foreach (int side in new[] { -1, 1 })
        {
            Orb(new(side * 0.17f, 1.17f, 0.44f), new(0.063f, 0.14f, 0.055f), "7deaff");
            Orb(new(side * 0.37f, 0.62f, 0), new(0.18f, 0.39f, 0.3f), "f5fbff");
        }
        Orb(new(0, 0.62f, 0.32f), new(0.17f, 0.17f, 0.06f), "ffcd67");
        fallbackMouth = Orb(new(0, 1.025f, 0.44f), Vector3.One, "7deaff");
        fallbackMouth.Mesh = new SphereMesh { Radius = 0.048f, Height = 0.023f };
    }
}
