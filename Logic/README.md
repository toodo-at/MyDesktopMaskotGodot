# 会話・個体定義と移行

## 再利用した範囲

Unity 版の Assets/Mascot/Core、Application と Infrastructure/Capabilities/LocalClockCapability.cs を .NET 10 の C# として取り込んだ。エンジンの型は参照しない。Godot からの入口を [DesktopSession.cs](DesktopSession.cs) に集約し、期限、取消、再提示、画像・音声・表の独立合成と登録済み機能の一覧を同じセッションに接続した。

- **REQ-005、006、007、008、017**　ReactionRuntime は本文と各添付を個別に解決する。重み・優先度・クールダウン・後続動作・割込み再提示を維持。動作・表情・エフェクト・音声・表示スタイルは意味 ID を使う。表示層が音声終了と末尾到達を通知し、出側演出を完了してから待機へ戻す。取消と期限超過では出側演出を省く。
- **REQ-009、010、018、019**　MascotSession は UI スレッドで毎フレーム結果を取り込む。自律要求はモーダル中と処理中は保留する。通信中の操作反応は捨てる。手動の時計等は前の会話を取り消して起動できる。処理世代と実行 ID が一致しない旧通知は表示しない。CapabilityHost が登録と実行中の資源を所有する。終了時は受付を止め、生成を中止し、最長 5 秒の終了演出後に解放する。
- **REQ-015、016**　個体の JSON、VRM 本体、動作・表情の対応、画像・音声は分離する。Unity の GameObject、Prefab、Animator、スプライトの参照は引き継がない。旧 JSON の variant は保持するが、SD 画像の自動合成は行わない。

## 個体・リアクションを追加する

1. [character.json](character.json) をユーザー管理フォルダーに複製し、設定の Character にそのパスを指定する。Model は独立して VRM を指定する。配布物に含める基準ファイルはビルド時に埋め込むため、個別の編集には複製を使う。運用中にファイルを置き換えたら設定を読み直すか再起動する。
2. characterId を一意にし、manualPrompt、autonomousPrompt、systemPrompt などを編集する。conversationCapabilityId は通常 conversation.generate。information.local-time に変えると時刻案内の個体にできる。登録機能一覧でも個体の manualPrompt を入力に使う。初期状態の Start() はローカルの登場演出と showcaseEvents を使い、起動だけでは生成を要求しない。Start(true) は登場後に greetingPrompt を送る。
3. dialogues の同じ pool に id の異なる台詞を加える。weight は抽選比率、cooldownSeconds は同じ候補を再び選ぶまでの秒数。reactions は eventId で選び、同じ優先度の候補を重みで抽選する。操作は user.interacted、追加の user.* イベントは Interact(イベント ID) から発行できる。表示は presentation、動作は action、表情は expression、演出は effect で選ぶ。
4. 個体ファイルが sample.json なら、同じ場所の sample-attachments.json に独立した添付を置く。reaction または dialogue の attachmentId に下記の tip を指定する。画像・音声の value はアプリ設定の Media に登録する。値を置き換える場合は value、下位の値を消す場合は clear、継承なら inherit を使う。

~~~json
{
  "templates": [
    {
      "id": "tip",
      "image": {"state": "value", "value": "shared.clock"},
      "audio": {"state": "value", "value": "chime"},
      "table": {
        "state": "value",
        "value": {
          "columns": [{"title": "機能"}, {"title": "接続", "width": 2}],
          "rows": [{"cells": ["時計", "オフライン"]}]
        }
      }
    }
  ]
}
~~~

Unity の Assets/Mascot/Content/Navigator/navigator.json や Beacon/beacon.json は同名の -attachments.json と対にして移せる。schemaVersion 0、1 または省略を受け付ける。元の sample.chime 等は Media に旧 ID と新しいパスの対応を加える。旧 Startup、Shutdown、Success などの動作は VRM の対応に合わせて編集する。未対応の動作に Unity の Clip は使えない。個体ファイル・添付は各 2 MiB 以下。未登録の添付 ID は省略して記録する。個体不在、構文不正、必須イベント欠落、未知の会話機能、重複 ID 等は同梱の標準定義に戻し、元ファイルを上書きしない。

## 通信・拡張と表示の制限

[BackendCapability.cs](Infrastructure/BackendCapability.cs) はプロキシ・Cookie・リダイレクトを無効にした HttpClient を所有する。HTTP の宛先はループバックの 127.0.0.1 に限定。Python には個体の systemPrompt と質問を空行で連結して prompt として送る。これは利用者のメッセージの一部であり、llama.cpp の system ロールは Python 側の system が持つ。入力は連結後 4096 Unicode 符号位置以内、正常応答は 256 KiB かつ text が 16384 Unicode 符号位置以内。サーバーのエラー本文や質問を診断ログに出さず、HTTP 状態に応じて日本語の案内を返す。設定と起動順は [バックエンドの手順](../backend/README.md) を参照。

追加機能は ICapability を実装し、DesktopSession の register 引数に渡すコールバックで host.Register(実装, 表示名) を呼ぶ。表示一覧と実行は共通の ID を使う。通信処理は cancellationToken を受け入れ、Godot API を呼ばず結果を返す。失敗時は技術診断用の message と画面用の userText を分ける。遅延している実 Task が終わるまでその登録を再実行できない。

文字数による最短表示時間の加算はスクロール対応時に最大 15 秒とし、リアクションの durationSeconds と個体の minSpeechSeconds は尊重する。固定・音声・スクロール終端を待つ安全上限は通常 300 秒または通信期限＋1 秒の大きい方。長文は UTF-16 単位数 × 0.4 秒まで延長し、最大 7200 秒。極端な低速スクロールや長時間の固定でもこの上限に達すると解除される。終了演出の期限には影響しない。

## 自動検証

リポジトリ直下で実行する。結合確認には backend/requirements.txt の依存と、旧個体確認には隣の移植元が必要。旧 JSON の引数を省くと移植元を参照しない。模擬サーバーはテスト中だけ空きポートで起動する。

~~~powershell
dotnet run --project Logic/Tests/LogicChecks.csproj
python Logic/Tests/check_chain.py ../MyDesktopMaskot/Assets/Mascot/Content/Navigator/navigator.json ../MyDesktopMaskot/Assets/Mascot/Content/Beacon/beacon.json
~~~

Windows の .NET 10 SDK でエンジン参照なしのビルド、単独 25 項目に成功。Python 3.14 と aiohttp 3.13.3 を含む結合で計 30 項目に成功。単独項目には通信成功・未起動・異常・期限・取消、追加機能、長文保持・末尾通知、モーダル中の自律発話抑止、外部ホスト拒否、個体欠落時の復旧を含む。追加の 5 項目は C# → Python → 模擬 llama.cpp と、旧 2 個体の登場要求・時計画像 ID と表の確認。実モデル推論、VRM 描画、実音声、ウィンドウ操作はこのテストの対象外。
