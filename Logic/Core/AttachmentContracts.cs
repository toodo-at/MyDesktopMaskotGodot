using System;
using System.Collections.Generic;

namespace MyDesktopMaskot.Core
{
    /// <summary>添付の未指定・明示消去・値指定を区別します。JSONではstateにinherit/clear/valueを指定します。</summary>
    [Serializable]
    public sealed class AssetAttachment
    {
        /// <summary>inheritは下位継承、clearは明示消去、valueは値指定です。</summary>
        public string state = "inherit";
        /// <summary>値指定時の資産IDです。明示消去時には使用しません。</summary>
        public string value = "";
        /// <summary>下位継承を止める明示消去または値指定かどうかです。</summary>
        public bool IsSpecified => state == "clear" || state == "value";
        /// <summary>下位資産とFallbackを抑止する明示消去かどうかです。</summary>
        public bool IsCleared => state == "clear";
        /// <summary>状態と資産IDを保持する独立した指定を返します。</summary>
        public AssetAttachment Copy() => new AssetAttachment { state = state, value = value };
        /// <summary>下位指定を置き換える値指定を生成します。</summary>
        public static AssetAttachment Value(string id) => new AssetAttachment { state = "value", value = id ?? "" };
        /// <summary>下位指定を抑止する明示消去を生成します。</summary>
        public static AssetAttachment Clear() => new AssetAttachment { state = "clear" };
    }

    /// <summary>表の列定義です。kindはText/Number、widthは相対幅です。</summary>
    [Serializable]
    public sealed class TableColumn
    {
        /// <summary>列見出しです。</summary>
        public string title = "";
        /// <summary>TextまたはNumberを指定します。数値列は表示側で右寄せします。</summary>
        public string kind = "Text";
        /// <summary>列幅を配分する正の相対重みです。</summary>
        public float width = 1;
        /// <summary>見出し・種別・相対幅を保持する独立した列定義を返します。</summary>
        public TableColumn Copy() => new TableColumn { title = title, kind = kind, width = width };
    }

    /// <summary>JSONで編集可能な表の一行です。</summary>
    [Serializable]
    public sealed class TableRow
    {
        /// <summary>列順に並ぶセル文字列です。</summary>
        public string[] cells = Array.Empty<string>();
    }

    /// <summary>表示方式を含まない表データです。確定時には全行と列を複製します。</summary>
    [Serializable]
    public sealed class TableData
    {
        /// <summary>列順に並ぶ見出し・種別・相対幅です。</summary>
        public TableColumn[] columns = Array.Empty<TableColumn>();
        /// <summary>全行を保持する表データです。表示側で行を切り捨てません。</summary>
        public TableRow[] rows = Array.Empty<TableRow>();
        /// <summary>呼出元と共有しない複製を返します。表の列・行・セル配列も複製します。</summary>
        public TableData Copy()
        {
            var result = new TableData { columns = new TableColumn[columns?.Length ?? 0], rows = new TableRow[rows?.Length ?? 0] };
            for (int i = 0; i < result.columns.Length; i++) result.columns[i] = columns[i]?.Copy() ?? new TableColumn();
            for (int i = 0; i < result.rows.Length; i++) result.rows[i] = new TableRow { cells = (string[])(rows[i]?.cells?.Clone() ?? Array.Empty<string>()) };
            return result;
        }
    }

    /// <summary>表添付の三状態です。</summary>
    [Serializable]
    public sealed class TableAttachment
    {
        /// <summary>inheritは下位継承、clearは明示消去、valueは値指定です。</summary>
        public string state = "inherit";
        /// <summary>値指定時の表データです。未指定と明示消去では使用しません。</summary>
        public TableData value;
        /// <summary>下位継承を止める明示消去または値指定かどうかです。</summary>
        public bool IsSpecified => state == "clear" || state == "value";
        /// <summary>下位資産とFallbackを抑止する明示消去かどうかです。</summary>
        public bool IsCleared => state == "clear";
        /// <summary>呼出元と共有しない複製を返します。表の列・行・セル配列も複製します。</summary>
        public TableAttachment Copy() => new TableAttachment { state = state, value = value?.Copy() };
        /// <summary>下位指定を置き換える値指定を生成します。</summary>
        public static TableAttachment Value(TableData table) => new TableAttachment { state = "value", value = table?.Copy() };
        /// <summary>下位指定を抑止する明示消去を生成します。</summary>
        public static TableAttachment Clear() => new TableAttachment { state = "clear" };
    }

    /// <summary>本文とは独立した添付テンプレートです。個体または共有カタログから解決します。</summary>
    [Serializable]
    public sealed class AttachmentTemplate
    {
        /// <summary>カタログ内で一意な添付テンプレートIDです。</summary>
        public string id;
        /// <summary>画像の独立した三状態指定です。</summary>
        public AssetAttachment image = new AssetAttachment();
        /// <summary>音声の独立した三状態指定です。</summary>
        public AssetAttachment audio = new AssetAttachment();
        /// <summary>表の独立した三状態指定です。</summary>
        public TableAttachment table = new TableAttachment();
        /// <summary>呼出元と共有しない複製を返します。表の列・行・セル配列も複製します。</summary>
        public AttachmentTemplate Copy() => new AttachmentTemplate { id = id, image = image?.Copy(), audio = audio?.Copy(), table = table?.Copy() };
    }

    /// <summary>添付JSONのルートです。</summary>
    [Serializable]
    public sealed class AttachmentCatalogDocument
    {
        /// <summary>個体または共有カタログに登録する独立添付の一覧です。</summary>
        public AttachmentTemplate[] templates = Array.Empty<AttachmentTemplate>();
    }

    /// <summary>JSONおよびProviderに共通の独立添付合成規則です。明示消去を下位の値で復活させません。</summary>
    public static class AttachmentComposition
    {
        /// <summary>上位から最初の明示指定を複製します。全層未指定なら継承状態を返します。</summary>
        public static AssetAttachment Choose(params AssetAttachment[] layers)
        {
            foreach (var value in layers) if (value?.IsSpecified == true) return value.Copy();
            return new AssetAttachment();
        }
        /// <summary>上位から最初の明示指定を複製します。全層未指定なら継承状態を返します。</summary>
        public static TableAttachment Choose(params TableAttachment[] layers)
        {
            foreach (var value in layers) if (value?.IsSpecified == true) return value.Copy();
            return new TableAttachment();
        }
        /// <summary>旧voiceの空文字・nullを未指定として扱い、明示三状態があればそちらを優先します。</summary>
        public static AssetAttachment LegacyVoice(string voice, AssetAttachment explicitValue = null) =>
            explicitValue?.IsSpecified == true ? explicitValue.Copy() : string.IsNullOrEmpty(voice) ? new AssetAttachment() : AssetAttachment.Value(voice);
        /// <summary>画像・表・音声をそれぞれの優先順で合成し、確定payloadへ複製します。</summary>
        public static PresentationPayload Compose(PresentationPayload external, AttachmentTemplate reaction, AttachmentTemplate dialogue,
            AssetAttachment reactionVoice, AssetAttachment dialogueVoice)
        {
            return new PresentationPayload(
                Choose(external?.Image, reaction?.image, dialogue?.image),
                Choose(external?.Table, reaction?.table, dialogue?.table),
                Choose(external?.Audio, reactionVoice, dialogueVoice, reaction?.audio, dialogue?.audio));
        }
    }
}
