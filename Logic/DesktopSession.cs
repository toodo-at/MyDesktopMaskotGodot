using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using MyDesktopMaskot.Application;
using MyDesktopMaskot.Core;
using MyDesktopMaskot.Infrastructure.Capabilities;

/// <summary>デスクトップ用の個体定義、登録済み機能と提示の寿命をまとめます。公開操作は UI スレッドで呼び出します。</summary>
public sealed class DesktopSession : IDisposable
{
    private readonly CapabilityHost host = new();
    private readonly LocalClockCapability localClock = new();
    private readonly MascotSession session;
    private readonly string manualPrompt;
    private readonly Action<string> report;

    /// <summary>通信を開始せずに表示可能な、機能 ID と表示名の一覧です。</summary>
    public IEnumerable<KeyValuePair<string, string>> Providers =>
        host.Registrations.Select(x => KeyValuePair.Create(x.Id, x.DisplayName));

    /// <summary>通信、演出、終了待ちのいずれかが進行中かを返します。</summary>
    public bool IsBusy => session.IsBusy;
    /// <summary>機能の応答を待っている間だけ真です。</summary>
    public bool IsRequesting => session.Phase == SessionPhase.Requesting;
    /// <summary>終了演出の完了・時間切れ後に真になります。</summary>
    public bool IsShutdownComplete => session.IsShutdownComplete;

    /// <summary>外部 JSON を検証し、読めない場合は同梱定義を使います。追加機能は register に登録します。</summary>
    public DesktopSession(string contentPath, string endpoint, int timeoutSeconds, Action<PresentationRequest> show,
        Action clear, Func<bool> contentComplete, Action<string> log, Action<CapabilityHost> register = null,
        IClock clock = null, Action finish = null, Func<bool> exitComplete = null)
    {
        report = log ?? (_ => { });
        try
        {
            host.Registry.ExecutionTimeoutSeconds = Math.Clamp(timeoutSeconds, 1, 600);
            host.Register(new BackendCapability(endpoint), "会話");
            host.Register(localClock, "ローカル日時");
            register?.Invoke(host);
            var (content, templates) = Load(contentPath);
            manualPrompt = content.manualPrompt;
            clock ??= new MonotonicClock();
            var view = new Presentation(show, clear, contentComplete, finish, exitComplete);
            var reactions = new ReactionRuntime(content, view, clock, new SystemRandomSource(),
                maxWaitSeconds: Math.Max(300, host.Registry.ExecutionTimeoutSeconds + 1),
                resolveAttachment: id => templates.GetValueOrDefault(id), report: report, waitForScrolling: true);
            session = new MascotSession(content, host.Registry, reactions, clock, report,
                content.reactions.Select(x => x.eventId).Where(id => id.StartsWith("user.", StringComparison.Ordinal)));
        }
        catch
        {
            host.Dispose();
            throw;
        }
    }

    /// <summary>既定はオフラインで登場し、紹介イベントがあれば順番に表示します。</summary>
    public void Start(bool requestGreeting = false) => session.Start(!requestGreeting);

    /// <summary>自律発話の時刻・表示・通信を進めます。モーダル中は新たな自律発話を止めます。</summary>
    public void Tick(bool autoTalk, double intervalSeconds, bool modal)
    {
        session.Tick(autoTalk, intervalSeconds, true, modal);
        foreach (var item in host.DrainDiagnostics()) report(item);
    }

    /// <summary>進行中の演出を閉じ、個体の会話機能を起動します。実行中の生成は重複させません。</summary>
    public bool Request(string prompt = "")
    {
        if (!IsRequesting && IsBusy) session.Cancel();
        return session.RequestSpeech(prompt);
    }

    /// <summary>生成中でも生成を取り消して時計を利用できます。</summary>
    public bool Clock() => ExecuteCore(localClock.Id);
    /// <summary>機能一覧から ID で実行します。</summary>
    public void Execute(string id) => ExecuteCore(id);
    private bool ExecuteCore(string id)
    {
        if (!host.Registry.Contains(id) || host.Registry.IsBusy(id)) return false;
        if (IsBusy) session.Cancel();
        return session.RequestCapability(id, manualPrompt);
    }

    /// <summary>定義に含まれる利用者の操作イベントを通知します。</summary>
    public bool Interact(string eventId = "user.interacted") => session.TryPublishInteraction(eventId);
    /// <summary>進行中の要求や演出を取り消し、遅れた旧通知を破棄します。</summary>
    public void Cancel()
    {
        if (IsRequesting) report("利用者が機能の実行を取り消しました。");
        session.Cancel();
    }
    /// <summary>受付を閉じ、通信を取り消して終了演出を開始します。</summary>
    public void BeginShutdown() => session.BeginShutdown();
    /// <inheritdoc/>
    public void Dispose()
    {
        try { session.Dispose(); }
        finally { host.Dispose(); }
    }

    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true, MaxDepth = 24 };

    private (CharacterContent, Dictionary<string, AttachmentTemplate>) Load(string path)
    {
        var templates = new Dictionary<string, AttachmentTemplate>(StringComparer.Ordinal);
        try
        {
            var content = Read<CharacterContent>(path);
            var sidecar = Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileNameWithoutExtension(path) + "-attachments.json");
            if (File.Exists(sidecar))
            {
                foreach (var item in Read<AttachmentCatalogDocument>(sidecar).templates ?? [])
                {
                    if (string.IsNullOrWhiteSpace(item?.id)) throw new InvalidDataException("添付 ID が空です。");
                    templates.Add(item.id, item);
                }
            }
            foreach (var issue in CharacterContentValidator.Validate(content, id => templates.GetValueOrDefault(id)))
            {
                report(issue.Code + " " + issue.Message);
                if (issue.Severity == "Error") throw new InvalidDataException(issue.Code);
            }
            if (!host.Registry.Contains(content.conversationCapabilityId))
                throw new InvalidDataException("未登録の会話機能です。");
            return (content, templates);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException
            or InvalidDataException or ArgumentException or NotSupportedException)
        {
            report("キャラクター定義を読み込めないため同梱版を使用します。" + e.GetType().Name);
            using var stream = typeof(DesktopSession).Assembly.GetManifestResourceStream("Desktop.character.json")
                ?? throw new InvalidDataException("同梱のキャラクター定義がありません。");
            return (JsonSerializer.Deserialize<CharacterContent>(stream, Json), new());
        }
    }

    private static T Read<T>(string path) where T : class
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > 2 * 1024 * 1024) throw new InvalidDataException("定義が2 MiBを超えています。");
        return JsonSerializer.Deserialize<T>(stream, Json) ?? throw new InvalidDataException("空の定義です。");
    }

    private sealed class MonotonicClock : IClock
    {
        private readonly Stopwatch source = Stopwatch.StartNew();
        public double Now => source.Elapsed.TotalSeconds;
    }

    private sealed class Presentation(Action<PresentationRequest> show, Action clear, Func<bool> contentComplete,
        Action finish, Func<bool> exitComplete) : IPresentationLifecycle
    {
        public void Present(PresentationRequest request) => show(request);
        public void Clear() => clear();
        public IPresentationHandle Begin(PresentationRequest request)
        {
            show(request);
            return new Handle(request.RequestId, clear, contentComplete, finish, exitComplete);
        }
    }

    private sealed class Handle(string id, Action clear, Func<bool> complete, Action finish, Func<bool> exitComplete) : IPresentationHandle
    {
        public string RequestId => id;
        private PresentationStatus status = PresentationStatus.Playing;
        public bool IsContentComplete => complete();
        public PresentationStatus Status => status == PresentationStatus.Exiting && (exitComplete?.Invoke() ?? true)
            ? PresentationStatus.Completed : status;
        public void RequestFinish()
        {
            if (status != PresentationStatus.Playing) return;
            status = PresentationStatus.Exiting;
            finish?.Invoke();
        }
        public void Cancel(PresentationStatus reason)
        {
            if (status is not (PresentationStatus.Playing or PresentationStatus.Exiting)) return;
            status = reason;
            clear();
        }
    }
}
