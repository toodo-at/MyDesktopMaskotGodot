using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>VRM の版による座標・ノード・表情指定の違いを glTF ノード番号に正規化する。</summary>
internal sealed class VrmData
{
    internal readonly record struct Bind(int Node, int Index, float Weight);
    internal readonly Dictionary<string, int> Bones = new();
    internal readonly Dictionary<string, List<Bind>> Expressions = new(StringComparer.OrdinalIgnoreCase);
    internal readonly bool Legacy;
    internal readonly byte[] Glb;

    internal VrmData(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length is < 28 or > 134217728) throw new InvalidDataException("VRM サイズが範囲外です（上限128 MiB）。");
        using var reader = new BinaryReader(stream);
        if (reader.ReadUInt32() != 0x46546c67 || reader.ReadUInt32() != 2 || reader.ReadUInt32() != stream.Length)
            throw new InvalidDataException("GLB 2 のヘッダーが不正です。");
        var length = reader.ReadInt32();
        if (length is < 2 or > 16777216 || length > stream.Length - 28 || reader.ReadUInt32() != 0x4e4f534a)
            throw new InvalidDataException("VRM の JSON が不正です。");
        var doc = JsonNode.Parse(reader.ReadBytes(length)).AsObject();
        foreach (var key in new[] { "images", "buffers" })
            if (doc[key]?.AsArray().Any(item => item["uri"] != null) == true)
                throw new InvalidDataException("画像・バッファ埋め込み型の VRM を選んでください。");

        var nodes = doc["nodes"].AsArray();
        var ext = doc["extensions"];
        var vrm = ext?["VRMC_vrm"] ?? ext?["VRM"] ?? throw new InvalidDataException("VRM 拡張がありません。");
        Legacy = ext["VRMC_vrm"] == null;
        var version = vrm["specVersion"]?.GetValue<string>() ?? (Legacy ? "0.0" : "");
        if (!(Legacy ? version.StartsWith("0.", StringComparison.Ordinal) : version == "1.0"))
            throw new InvalidDataException($"VRM {version} は未対応です。");

        var humanoid = vrm["humanoid"]["humanBones"];
        if (Legacy)
        {
            foreach (var bone in humanoid.AsArray())
                Bones[(string)bone["bone"]] = (int)bone["node"];
            foreach (var item in vrm["blendShapeMaster"]?["blendShapeGroups"]?.AsArray() ?? new JsonArray())
            {
                var key = (string)item["presetName"];
                if (string.IsNullOrEmpty(key) || key == "unknown") key = (string)item["name"];
                if (string.IsNullOrEmpty(key)) continue;
                var binds = Expressions[key] = new List<Bind>();
                foreach (var bind in item["binds"]?.AsArray() ?? new JsonArray())
                    for (int i = 0; i < nodes.Count; i++)
                        if ((int?)nodes[i]["mesh"] == (int)bind["mesh"])
                            binds.Add(new(i, (int)bind["index"], (float)bind["weight"] / 100));
            }
        }
        else
        {
            foreach (var (key, bone) in humanoid.AsObject()) Bones[key] = (int)bone["node"];
            foreach (var group in new[] { "preset", "custom" })
                foreach (var (key, item) in vrm["expressions"]?[group]?.AsObject() ?? new JsonObject())
                {
                    var binds = Expressions[key] = new List<Bind>();
                    foreach (var bind in item["morphTargetBinds"]?.AsArray() ?? new JsonArray())
                        binds.Add(new((int)bind["node"], (int)bind["index"], (float)bind["weight"]));
                }
        }

        // 実行中の複製だけ命名を統一。重複名や Godot の名前置換によるボーンの誤対応を防ぐ。
        for (int i = 0; i < nodes.Count; i++) nodes[i]["name"] = NodeName(i);
        doc.Remove("animations");
        foreach (var key in new[] { "extensionsUsed", "extensionsRequired" })
            if (doc[key] is JsonArray entries)
            {
                for (int i = entries.Count - 1; i >= 0; i--)
                    if ((string)entries[i] is "VRM" or "VRMC_vrm" or "VRMC_springBone" or "VRMC_materials_mtoon" or "VRMC_node_constraint")
                        entries.RemoveAt(i);
                if (entries.Count == 0) doc.Remove(key);
            }
        ext.AsObject().Remove(Legacy ? "VRM" : "VRMC_vrm");
        var json = JsonSerializer.SerializeToUtf8Bytes(doc);
        int aligned = (json.Length + 3) & ~3;
        Glb = new byte[20 + aligned + stream.Length - stream.Position];
        using var output = new MemoryStream(Glb);
        using var writer = new BinaryWriter(output);
        writer.Write(0x46546c67);
        writer.Write(2);
        writer.Write(Glb.Length);
        writer.Write(aligned);
        writer.Write(0x4e4f534a);
        writer.Write(json);
        while (output.Position % 4 != 0) writer.Write((byte)32);
        stream.CopyTo(output);
    }

    internal static string NodeName(int index) => $"VrmNode{index}";
}
