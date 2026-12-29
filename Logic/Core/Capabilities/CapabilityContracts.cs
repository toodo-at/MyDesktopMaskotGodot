using System;
using System.Threading;
using System.Threading.Tasks;

namespace MyDesktopMaskot.Core.Capabilities
{
    /// <summary>外部機能の実行要求です。キャラクター表現や接続技術を含みません。</summary>
    public sealed class CapabilityRequest
    {
        /// <summary>機能識別子、入力、任意の人格指示から要求を作成します。</summary>
        public CapabilityRequest(string capabilityId, string input, string systemPrompt = "", string executionId = null)
        {
            if (string.IsNullOrWhiteSpace(capabilityId)) throw new ArgumentException("機能識別子が必要です。", nameof(capabilityId));
            CapabilityId = capabilityId;
            ExecutionId = executionId ?? Guid.NewGuid().ToString("N");
            Input = input ?? string.Empty;
            SystemPrompt = systemPrompt ?? string.Empty;
        }

        /// <summary>実行対象の機能識別子です。</summary>
        public string CapabilityId { get; }
        /// <summary>要求世代と独立した実行識別子です。</summary>
        public string ExecutionId { get; }
        /// <summary>利用者またはアプリケーションからの入力です。</summary>
        public string Input { get; }
        /// <summary>キャラクターコンテンツから渡される人格・応答指示です。</summary>
        public string SystemPrompt { get; }
    }

    /// <summary>外部機能の終端理由です。</summary>
    public enum CapabilityStatus
    {
        /// <summary>正常な本文または添付結果です。</summary>
        Success,
        /// <summary>未登録・無効・残存実行中のため利用できません。</summary>
        Unavailable,
        /// <summary>共通期限またはProvider固有期限を超えました。</summary>
        Timeout,
        /// <summary>呼出側またはProviderが実行を取り消しました。</summary>
        Cancelled,
        /// <summary>受付または所有者の寿命が終了しました。</summary>
        Disposed,
        /// <summary>上記以外の正規化された実行失敗です。</summary>
        Failed
    }

    /// <summary>本文と分離した実行診断です。認証値・要求本文・応答本文は含めません。</summary>
    public sealed class CapabilityDiagnostic
    {
        /// <summary>機械判定と診断に使用するエラーコードです。</summary>
        public string Code { get; }
        /// <summary>Registryの単調時計で測った要求受付から終端までの秒数です。</summary>
        public double ElapsedSeconds { get; }
        /// <summary>期限を確定したCommonまたはProviderです。期限以外では空です。</summary>
        public string TimeoutSource { get; }
        /// <summary>本文を含めずに診断コードと経過時間を固定します。</summary>
        public CapabilityDiagnostic(string code, double elapsedSeconds)
        {
            Code = code ?? ""; ElapsedSeconds = elapsedSeconds;
            TimeoutSource = code == "common_timeout" ? "Common" : code == "provider_timeout" || code == "timeout" ? "Provider" : "";
        }
    }

    /// <summary>本文と独立添付を持つ型付き結果です。技術資源やUnity Objectを含みません。</summary>
    public sealed class CapabilityResult
    {
        private readonly AssetAttachment image, audio;
        private readonly TableAttachment table;
        private CapabilityResult(CapabilityStatus status, string text, string code, string message, bool canRetry,
            AssetAttachment image = null, TableAttachment table = null, AssetAttachment audio = null, string executionId = "", double elapsedSeconds = 0)
        {
            Status = status; Text = text ?? ""; ErrorCode = code ?? ""; ErrorMessage = message ?? ""; CanRetry = canRetry;
            this.image = image?.Copy() ?? new AssetAttachment(); this.table = table?.Copy() ?? new TableAttachment();
            this.audio = audio?.Copy() ?? new AssetAttachment(); ExecutionId = executionId ?? ""; Diagnostic = new CapabilityDiagnostic(code, elapsedSeconds);
        }
        /// <summary>要求の最初に確定した終端理由です。</summary>
        public CapabilityStatus Status { get; }
        /// <summary>本文が空でも、画像や表を含む正常結果ならtrueです。</summary>
        public bool IsSuccess => Status == CapabilityStatus.Success;
        /// <summary>利用者向けの本文です。診断情報は含めません。</summary>
        public string Text { get; }
        /// <summary>失敗の機械判定用コードです。</summary>
        public string ErrorCode { get; }
        /// <summary>技術診断用の説明です。キャラクター本文とは分離します。</summary>
        public string ErrorMessage { get; }
        /// <summary>呼出側が手動再試行を検討できるかどうかです。自動再送は行いません。</summary>
        public bool CanRetry { get; }
        /// <summary>Registryが付与する実行識別子です。</summary>
        public string ExecutionId { get; }
        /// <summary>画像の三状態指定を複製して取得します。</summary>
        public AssetAttachment Image => image.Copy();
        /// <summary>表の三状態指定を列・行ごと複製して取得します。</summary>
        public TableAttachment Table => table.Copy();
        /// <summary>音声の三状態指定を複製して取得します。</summary>
        public AssetAttachment Audio => audio.Copy();
        /// <summary>本文と分離された期限種別・経過時間等の診断です。</summary>
        public CapabilityDiagnostic Diagnostic { get; }
        /// <summary>Registryが実行識別と単調時計による経過時間を付与します。</summary>
        public CapabilityResult WithExecution(string id, double elapsedSeconds = 0) => new CapabilityResult(Status, Text, ErrorCode, ErrorMessage, CanRetry, image, table, audio, id, elapsedSeconds);
        /// <summary>本文と任意の独立添付から成功結果を作成します。本文だけ・添付だけも有効です。</summary>
        public static CapabilityResult Success(string text, AssetAttachment image = null, TableAttachment table = null, AssetAttachment audio = null) =>
            new CapabilityResult(CapabilityStatus.Success, text, "", "", false, image, table, audio);
        /// <summary>利用不可・期限・取消・破棄等の失敗を正規化します。</summary>
        public static CapabilityResult Failure(string code, string message, bool canRetry = false, string userText = "") =>
            new CapabilityResult(code == "cancelled" ? CapabilityStatus.Cancelled : code == "disposed" ? CapabilityStatus.Disposed :
                code == "timeout" || code == "common_timeout" || code == "provider_timeout" ? CapabilityStatus.Timeout :
                code == "provider_unavailable" || code == "provider_busy" || code == "unregistered" ? CapabilityStatus.Unavailable : CapabilityStatus.Failed,
                userText, code, message, canRetry);
    }

    /// <summary>機能の進行状況を表す、Unity に依存しない通知値です。</summary>
    public sealed class CapabilityProgress
    {
        /// <summary>段階識別子と、判明している場合のみ完了率を指定します。</summary>
        public CapabilityProgress(string stage, double? fraction = null)
        {
            Stage = stage ?? string.Empty;
            Fraction = fraction.HasValue && !double.IsNaN(fraction.Value) && !double.IsInfinity(fraction.Value) ? Math.Max(0, Math.Min(1, fraction.Value)) : (double?)null;
        }

        /// <summary>表示側で解釈する段階識別子です。</summary>
        public string Stage { get; }
        /// <summary>0 から 1 の完了率です。不明な場合は null です。</summary>
        public double? Fraction { get; }
    }

    /// <summary>追加可能な非同期外部機能の境界です。寿命は Composition Root が所有します。</summary>
    public interface ICapability
    {
        /// <summary>登録・実行に使用する一意の識別子です。</summary>
        string Id { get; }
        /// <summary>設定とローカル状態から判断できる利用可否です。疎通保証は含みません。</summary>
        bool IsAvailable { get; }
        /// <summary>入力を非同期処理し、結果を返します。進捗のスレッド切替は受信側が管理します。</summary>
        Task<CapabilityResult> ExecuteAsync(CapabilityRequest request, CancellationToken cancellationToken,
            IProgress<CapabilityProgress> progress = null);
    }
}
