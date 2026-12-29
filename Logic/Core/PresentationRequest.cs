using System;
using System.Collections.Generic;

namespace MyDesktopMaskot.Core
{
    /// <summary>一回の表示要求を表す不変スナップショットです。</summary>
    public sealed class PresentationRequest
    {
        /// <summary>動作の意味識別子です。</summary>
        public string Action { get; }
        /// <summary>同じ内容の再提示でも個別ハンドルを識別する要求IDです。</summary>
        public string RequestId { get; } = Guid.NewGuid().ToString("N");
        /// <summary>表情の意味識別子です。</summary>
        public string Expression { get; }
        /// <summary>エフェクトの意味識別子です。</summary>
        public string Effect { get; }
        /// <summary>表示する本文です。</summary>
        public string Text { get; }
        /// <summary>音声の意味識別子です。</summary>
        public string Voice { get; }
        /// <summary>UI表現の意味識別子です。</summary>
        public string Presentation { get; }
        /// <summary>通常・SDなどの表示方式選択キーです。</summary>
        public string Variant { get; }
        /// <summary>本文と独立した表や画像の表示データです。</summary>
        public PresentationPayload Payload { get; }

        /// <summary>同じ動作を要求した場合にも先頭から再生するかどうかです。</summary>
        public bool RestartMotion { get; }
        /// <summary>終了提示は完了後に通常表示へ戻しません。</summary>
        public bool IsShutdown { get; }

        /// <summary>各表示要素の意味を固定した要求を作成します。</summary>
        public PresentationRequest(string action, string expression = "", string effect = "", string text = "",
            string voice = "", string presentation = "", string variant = "normal", PresentationPayload payload = null,
            bool restartMotion = true, bool isShutdown = false)
        {
            Action = action ?? string.Empty;
            Expression = expression ?? string.Empty;
            Effect = effect ?? string.Empty;
            Text = text ?? string.Empty;
            Voice = voice ?? string.Empty;
            Presentation = presentation ?? string.Empty;
            Variant = string.IsNullOrEmpty(variant) ? "normal" : variant;
            Payload = payload?.Copy();
            RestartMotion = restartMotion;
            IsShutdown = isShutdown;
        }
    }

    /// <summary>本文と疎結合な添付表示データのスナップショットです。</summary>
    public sealed class PresentationPayload
    {
        private readonly AssetAttachment image;
        private readonly AssetAttachment audio;
        private readonly TableAttachment table;
        /// <summary>画像の三状態指定を複製して取得します。</summary>
        public AssetAttachment Image => image.Copy();
        /// <summary>音声の三状態指定を複製して取得します。</summary>
        public AssetAttachment Audio => audio.Copy();
        /// <summary>表の三状態指定を列・行ごと複製して取得します。</summary>
        public TableAttachment Table => table.Copy();
        /// <summary>値指定された画像IDです。未指定・明示消去では空を返します。</summary>
        public string ImageId => image.state == "value" ? image.value ?? "" : "";
        /// <summary>値指定された全行を複製して取得します。</summary>
        public IReadOnlyList<string[]> TableRows
        {
            get
            {
                var rows = table.state == "value" ? table.value?.rows : null;
                var copy = new string[rows?.Length ?? 0][];
                for (int i = 0; i < copy.Length; i++) copy[i] = (string[])(rows[i]?.cells?.Clone() ?? Array.Empty<string>());
                return Array.AsReadOnly(copy);
            }
        }
        /// <summary>値指定された列定義を複製して取得します。</summary>
        public IReadOnlyList<TableColumn> TableColumns => Array.AsReadOnly(table.state == "value" ? table.value?.Copy().columns ?? Array.Empty<TableColumn>() : Array.Empty<TableColumn>());
        /// <summary>本文と独立した添付を複製し、再提示中も変更されないsnapshotを作成します。</summary>
        public PresentationPayload(IEnumerable<string[]> tableRows = null, string imageId = "")
        {
            image = string.IsNullOrEmpty(imageId) ? new AssetAttachment() : AssetAttachment.Value(imageId);
            audio = new AssetAttachment();
            if (tableRows == null) table = new TableAttachment();
            else
            {
                var rows = new List<TableRow>();
                foreach (var row in tableRows) rows.Add(new TableRow { cells = (string[])(row?.Clone() ?? Array.Empty<string>()) });
                table = TableAttachment.Value(new TableData { rows = rows.ToArray() });
            }
        }
        /// <summary>本文と独立した添付を複製し、再提示中も変更されないsnapshotを作成します。</summary>
        public PresentationPayload(AssetAttachment image, TableAttachment table, AssetAttachment audio = null)
        {
            this.image = image?.Copy() ?? new AssetAttachment();
            this.table = table?.Copy() ?? new TableAttachment();
            this.audio = audio?.Copy() ?? new AssetAttachment();
        }
        /// <summary>列・行・配列を共有しないpayloadの複製を返します。</summary>
        public PresentationPayload Copy() => new PresentationPayload(image, table, audio);
    }

    /// <summary>キャラクターの具体的な描画・音声・UI方式への境界です。</summary>
    public interface ICharacterPresentation
    {
        /// <summary>現在の表示を要求内容へ切り替えます。</summary>
        void Present(PresentationRequest request);
        /// <summary>表示中の一時演出と音声を終了します。</summary>
        void Clear();
    }

    /// <summary>文字送り、長文表示、音声などの提示完了を確認する任意の表示境界です。</summary>
    public interface IPresentationCompletion
    {
        /// <summary>現在の内容が最後まで提示され、次のリアクションへ進めるかどうかです。</summary>
        bool IsComplete { get; }
    }

    /// <summary>スケジューラーで使用する単調増加時計です。</summary>
    public interface IClock
    {
        /// <summary>起点から経過した秒数です。</summary>
        double Now { get; }
    }

    /// <summary>選択処理から乱数の実装を分離します。</summary>
    public interface IRandomSource
    {
        /// <summary>0以上1未満の値を返します。</summary>
        double NextDouble();
    }

    /// <summary>標準ライブラリの乱数を使用する実装です。単一スレッドで利用します。</summary>
    public sealed class SystemRandomSource : IRandomSource
    {
        private readonly Random random;

        /// <summary>任意のシードを使って乱数源を作成します。</summary>
        public SystemRandomSource(int? seed = null)
        {
            random = seed.HasValue ? new Random(seed.Value) : new Random();
        }

        /// <inheritdoc />
        public double NextDouble() => random.NextDouble();
    }
}
