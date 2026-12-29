using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>利用者の上書き。モデルと会話データは独立したファイルを参照する。</summary>
internal sealed record Preferences
{
    public string Model { get; init; } = "local/AliciaSolid.vrm";
    public string Character { get; init; } = "Logic/character.json";
    public string Endpoint { get; init; } = "http://127.0.0.1:8765/chat";
    public int Timeout { get; init; } = 40;
    public bool AutoTalk { get; init; } = false;
    public int Interval { get; init; } = 60;
    public bool Topmost { get; init; } = true;
    public bool Taskbar { get; init; }
    public bool Drag { get; init; } = true;
    public bool Effects { get; init; } = true;
    public int Scale { get; init; } = 100;
    public int BubbleWidth { get; init; } = 362;
    public int FontSize { get; init; } = 17;
    public int ScrollSpeed { get; init; } = 32;
    public int Volume { get; init; } = 60;
    public string AudioMode { get; init; } = "ClipThenProcedural";
    public string RequestKey { get; init; } = "Ctrl+Shift+Space";
    public string SettingsKey { get; init; } = "Ctrl+Comma";
    public string Level { get; init; } = "Information";
    public bool FileLog { get; init; } = true;
    public int RetentionDays { get; init; } = 14;
    public bool BubbleRight { get; init; }
    public int? X { get; init; }
    public int? Y { get; init; }
    public Dictionary<string, string> Media { get; init; } = new()
    {
        ["chime"] = "Media/NotificationChime.wav",
        ["shared.clock"] = "Media/Clock.png",
        ["Star"] = "Media/NotificationStar.png"
    };
    [JsonExtensionData] public Dictionary<string, JsonElement> Extra { get; init; }

    public Preferences Validate()
    {
        if (!Uri.TryCreate(Endpoint, UriKind.Absolute, out var u) || u.Scheme != "http" ||
            u.Host != "127.0.0.1" || u.AbsolutePath != "/chat" || u.UserInfo != "" || u.Query != "" || u.Fragment != "" || u.Port < 1)
            throw new ArgumentException("接続先は http://127.0.0.1:ポート/chat にしてください。");
        if (Timeout is < 1 or > 600 || Interval is < 1 or > 86400 || Scale is < 60 or > 160 ||
            BubbleWidth is < 280 or > 600 || FontSize is < 13 or > 28 || ScrollSpeed is < 0 or > 160 ||
            Volume is < 0 or > 100 || RetentionDays is < 1 or > 365)
            throw new ArgumentException("設定の数値が範囲外です。");
        if (string.IsNullOrWhiteSpace(Model) || string.IsNullOrWhiteSpace(Character) || Media == null ||
            string.IsNullOrWhiteSpace(RequestKey) || string.IsNullOrWhiteSpace(SettingsKey) ||
            Level is not ("Information" or "Warning" or "Off") ||
            AudioMode is not ("ClipThenProcedural" or "ClipOnly" or "Off"))
            throw new ArgumentException("パス、キー、音声またはログ設定を確認してください。");
        return this;
    }
}

/// <summary>一時ファイルを経由して保存し、破損時の自動上書きを避ける。</summary>
internal sealed class SettingsStore(string folder)
{

    public string FileName => Path.Combine(folder, "settings.json");
    public bool Recovery { get; private set; }
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    public void MarkRecovery() => Recovery = true;
    public Preferences Read()
    {
        try
        {
            if (!File.Exists(FileName)) Save(new Preferences());
            var config = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FileName), Options);
            Recovery = false;
            return (config ?? throw new InvalidDataException()).Validate();
        }
        catch { Recovery = true; throw; }
    }
    public void Save(Preferences p)
    {
        Directory.CreateDirectory(folder);
        string temp = FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(p.Validate(), Options));
            if (Recovery && File.Exists(FileName)) File.Copy(FileName, FileName + "." + DateTime.UtcNow.Ticks + ".bak");
            File.Move(temp, FileName, true);
            Recovery = false;
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

/// <summary>会話本文を記録しない日別の運用ログ。</summary>
internal sealed class Journal(string folder)
{
    private Preferences config = new();
    private readonly object gate = new();
    public void Configure(Preferences next)
    {
        config = next;
        if (!next.FileLog || next.Level == "Off") return;
        try
        {
            Directory.CreateDirectory(folder);
            foreach (var file in Directory.EnumerateFiles(folder, "mascot-????????.log"))
                if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-next.RetentionDays)) File.Delete(file);
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); }
    }
    public void Info(string message) => Write(message, false);
    public void Warn(string message) => Write(message, true);
    private void Write(string message, bool warning)
    {
        if (config.Level == "Off" || (!warning && config.Level == "Warning")) return;
        string line = $"{DateTimeOffset.Now:O} {(warning ? "WARN" : "INFO")} {message.ReplaceLineEndings(" ")}";
        Console.WriteLine(line);
        if (config.FileLog)
            try { lock (gate) File.AppendAllText(Path.Combine(folder, $"mascot-{DateTime.Now:yyyyMMdd}.log"), line + Environment.NewLine); }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); }
    }
}
