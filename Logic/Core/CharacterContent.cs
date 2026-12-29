using System;

namespace MyDesktopMaskot.Core
{
    /// <summary>描画方式やアセット保存先を含まない、外部編集可能なキャラクターの意味定義です。</summary>
    [Serializable]
    public sealed class CharacterContent
    {
        /// <summary>意味定義の形式番号です。旧形式0と現行1を受け付けます。</summary>
        public int schemaVersion = 1;
        /// <summary>キャラクターの安定した識別子です。</summary>
        public string characterId;
        /// <summary>表示名です。</summary>
        public string displayName;
        /// <summary>優先するセリフの言語です。</summary>
        public string locale = "ja";
        /// <summary>会話サービスへ渡す人格指示です。</summary>
        public string systemPrompt;
        /// <summary>起動時の会話要求です。</summary>
        public string greetingPrompt;
        /// <summary>手動発話時の会話要求です。</summary>
        public string manualPrompt;
        /// <summary>自律発話時の会話要求です。</summary>
        public string autonomousPrompt;
        /// <summary>会話要求を担当する登録済み外部機能の識別子です。</summary>
        public string conversationCapabilityId = "conversation.generate";
        /// <summary>通常状態へ戻る際の意味的動作です。</summary>
        public string idleAction = "Idle";
        /// <summary>本文を含む表示の最短秒数です。</summary>
        public float minSpeechSeconds = 2.5f;
        /// <summary>本文一文字あたりの表示秒数です。</summary>
        public float secondsPerCharacter = 0.15f;
        /// <summary>イベントに応じたリアクション定義です。</summary>
        public ReactionDefinition[] reactions = Array.Empty<ReactionDefinition>();
        /// <summary>追加のコード変更を必要としないセリフ一覧です。</summary>
        public DialogueEntry[] dialogues = Array.Empty<DialogueEntry>();
        /// <summary>紹介表示で順に発行するイベント識別子です。</summary>
        public string[] showcaseEvents = Array.Empty<string>();
    }

    /// <summary>意味的な表示要素とスケジュール条件を合成するリアクション定義です。</summary>
    [Serializable]
    public sealed class ReactionDefinition
    {
        /// <summary>カタログ内で一意な識別子です。</summary>
        public string id;
        /// <summary>この定義を選択するイベント識別子です。</summary>
        public string eventId;
        /// <summary>意味的な動作識別子です。</summary>
        public string action;
        /// <summary>表情識別子です。</summary>
        public string expression;
        /// <summary>エフェクト識別子です。</summary>
        public string effect;
        /// <summary>セリフ候補群の識別子です。空の場合はセリフを選びません。</summary>
        public string dialoguePool;
        /// <summary>音声識別子です。セリフ側の音声より優先します。</summary>
        public string voice;
        /// <summary>音声の明示消去を含む三状態指定です。旧voiceは未指定時だけ継承します。</summary>
        public AssetAttachment audio = new AssetAttachment();
        /// <summary>独立添付テンプレートの識別子です。</summary>
        public string attachmentId;
        /// <summary>UI表現の意味的識別子です。</summary>
        public string presentation;
        /// <summary>通常表現、SD表現などの選択キーです。</summary>
        public string variant = "normal";
        /// <summary>終了時の復帰動作です。空の場合はキャラクターの待機動作です。</summary>
        public string returnAction;
        /// <summary>終了時に実行するリアクション識別子です。</summary>
        public string followUp;
        /// <summary>選択とキューの優先度です。大きい値を優先します。</summary>
        public int priority;
        /// <summary>実行開始から再選択までの抑止秒数です。</summary>
        public float cooldownSeconds;
        /// <summary>表示を維持する秒数です。0の場合は次回更新時に終了します。</summary>
        public float durationSeconds = 3;
        /// <summary>同優先度の候補間で使う選択重みです。0は無効です。</summary>
        public float weight = 1;
        /// <summary>高優先度リアクションによる中断と後続の再開を許可します。</summary>
        public bool interruptible = true;
        /// <summary>割込み後の先頭再提示Replayまたは破棄Discardです。</summary>
        public string resumePolicy = "Replay";
        /// <summary>編集・分類用のタグです。</summary>
        public string[] tags = Array.Empty<string>();
    }

    /// <summary>表示実装やAnimator状態を知らないセリフの定義です。</summary>
    [Serializable]
    public sealed class DialogueEntry
    {
        /// <summary>カタログ内で一意な識別子です。</summary>
        public string id;
        /// <summary>所属する候補群です。</summary>
        public string pool;
        /// <summary>セリフ本文です。</summary>
        public string text;
        /// <summary>言語です。空の場合は言語共通のフォールバック候補です。</summary>
        public string locale;
        /// <summary>リアクション側で未指定の場合に使う表情の意味識別子です。</summary>
        public string emotion;
        /// <summary>リアクション側で未指定の場合に使う動作の意味識別子です。</summary>
        public string action;
        /// <summary>音声の意味識別子です。</summary>
        public string voice;
        /// <summary>音声の明示消去を含む三状態指定です。旧voiceは未指定時だけ継承します。</summary>
        public AssetAttachment audio = new AssetAttachment();
        /// <summary>独立添付テンプレートの識別子です。</summary>
        public string attachmentId;
        /// <summary>候補間の選択重みです。0は無効です。</summary>
        public float weight = 1;
        /// <summary>選択後に同じセリフを抑止する秒数です。</summary>
        public float cooldownSeconds;
    }
}
