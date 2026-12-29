using System;
using System.Collections.Generic;

namespace MyDesktopMaskot.Core
{
    /// <summary>要求全体の二段階終了状態です。取消等は出側を待たず終端化します。</summary>
    public enum PresentationStatus
    {
        /// <summary>本文・有限動作・音声を提示しています。</summary>
        Playing,
        /// <summary>出側演出を終了させています。</summary>
        Exiting,
        /// <summary>出側演出まで正常に完了しました。</summary>
        Completed,
        /// <summary>取消により即時終端化しました。</summary>
        Cancelled,
        /// <summary>累積アクティブ時間の上限に達しました。</summary>
        TimedOut,
        /// <summary>必須チャネルの致命的失敗で終了しました。</summary>
        Failed
    }
    /// <summary>提示内容完了と出側演出完了を区別する要求単位のハンドルです。</summary>
    public interface IPresentationHandle
    {
        /// <summary>提示開始ごとの識別子です。再提示時には新しいIDを使います。</summary>
        string RequestId { get; }
        /// <summary>本文・有限動作・音声が完了したかどうかです。出側完了とは区別します。</summary>
        bool IsContentComplete { get; }
        /// <summary>出側を含む要求全体の現在状態です。</summary>
        PresentationStatus Status { get; }
        /// <summary>内容完了後に一度だけ通常の出側演出を要求します。</summary>
        void RequestFinish();
        /// <summary>出側を待たず取消・期限・失敗へ終端化します。停止と解放は冪等です。</summary>
        void Cancel(PresentationStatus reason);
    }
    /// <summary>各チャネルの進行と、省略・任意失敗を区別します。</summary>
    public enum PresentationChannelStatus
    {
        /// <summary>任意資産なし・音声Off等で再生を省略しました。</summary>
        Skipped,
        /// <summary>終了待ち対象の有限再生中です。</summary>
        Playing,
        /// <summary>有限再生を完了しました。</summary>
        Completed,
        /// <summary>終了待ち対象外の背景ループまたは保持です。</summary>
        Background,
        /// <summary>取消によりチャネルを停止しました。</summary>
        Cancelled,
        /// <summary>このチャネルの再生に失敗しました。</summary>
        Failed
    }
    /// <summary>任意のチャネル診断です。Body/Expression/Effect/Bubble/Voiceの状態を返します。</summary>
    public interface IPresentationChannels
    {
        /// <summary>要求ハンドルが所有するチャネル別状態です。</summary>
        IReadOnlyDictionary<string, PresentationChannelStatus> Channels { get; }
    }
    /// <summary>二段階終了対応の表示境界です。旧Presentは待機表示等の互換入口として保持します。</summary>
    public interface IPresentationLifecycle : ICharacterPresentation
    {
        /// <summary>新しい要求を開始し、二段階終了を所有するハンドルを返します。</summary>
        IPresentationHandle Begin(PresentationRequest request);
    }
}
