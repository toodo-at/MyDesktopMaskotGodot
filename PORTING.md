# Windows マスコット移植記録

## 判断の基準

調査元は隣接する MyDesktopMaskot の main、cf6740af。要件は [.codex/specs/desktop-mascot-requirements.md](../MyDesktopMaskot/.codex/specs/desktop-mascot-requirements.md)、現行設計は [application-architecture.md](../MyDesktopMaskot/Assets/Docs/design/application-architecture.md)。両リポジトリの開始時点の作業ツリーはクリーン。移植先には Godot 4.8 .NET、net10.0 と空の main.tscn があり、これを拡張した。Unity 側には変更を加えていない。

製品シーン MainScene の MascotCompositionRoot は DesktopWindowHost、設定、Tray、CharacterCatalog、CapabilityHost、MascotSession を接続していた。Core と Application は noEngineReferences が有効。Unity での静的検査履歴を今回の Windows 受入結果には使っていない。旧版で未完了だったネイティブ復旧、DPI、画像・長文の実表示は個別に扱う。旧 Tts、IrodoriTTS、Vosk のサンプル、SAPI 環境問題、独自出力先選択は製品経路から外れていた。これらの試作は今回の製品移植に含めていない。

## 機能対応と受入方法

全行が実装対象。確認欄の「描画」は Windows 上の Godot の描画出力、「結合」は同環境のアプリ内部からの自動操作、「ロジック」はエンジン外の試験を示す。目視・物理操作・配布の未確認点は末尾にまとめる。

|REQ|移植元の利用者機能|Godot 版の実現方法・変更理由|確認|
|---|---|---|---|
|001|スプライトで待機、発話、操作|VRM の姿勢・顔へ切り替え、立体モデルを交換できるようにした|描画・AvatarCheck|
|002|カラーキーで複雑な形を透過|透明な Window と SubViewport、描画アルファで背景を抜き黒色の素材を保持|結合・描画|
|003|Collider 起点のドラッグと位置復元|モデル画素のアルファで開始、画面座標差から移動し、作業領域に収めて保存|結合・2画面|
|004|複数の吹き出し、可変枠、長文|進捗・通常・結果に合わせ見出しと色を変更。左右配置、内容高、上限、手動・自動スクロール、固定を追加|描画・結合|
|005|本文と追加情報の分離|PresentationPayload と添付テンプレートの継承・消去・値指定を再利用|ロジック・時計|
|006|表示と音声の同時開始|Show で WAV と UI を開始。AudioStreamPlayer の PCM 音量で口を開き、音声の終了を待つ|音声バス・開口量|
|007|本体、吹き出し、演出の独立|AvatarView、Bubble の Tween、独立した星の TextureRect と時間制御|描画|
|008|画像の縮尺と表|画像は比率を保持し高さ最大 160、表と同時なら 66。表は比率列・折返し・行別背景|時計の画像・4行|
|009|設定による自律発話|利用者の意図しない推論を防ぐため既定オフ、設定で有効化。待機中のみ発火|ロジック|
|010|ローカル LLM に情報要求|指定に従い LM Studio 直接接続を Python、別プロセスの llama.cpp へ置換。手入力と取消を追加|実推論・模擬・障害|
|011|レベルとファイルログ|Journal による日別保存と保持期限、Information / Warning / Off。保存先を利用者領域へ統一|実行ログ・ファイル確認|
|012|設定ファイルの変更|Preferences と SettingsStore で検証・一時ファイル保存・破損退避。旧 JSON は変換スクリプトで選択移行|結合・変換例|
|013|実行中に設定を開く|別ウィンドウにモデル選択、表示、音声、接続、キー、ログ、機能一覧を集約|描画・結合|
|014|会話・設定のキー|Chord と InputEventKey。旧版同様にアプリ内だけで有効|結合・合成キー|
|015|JSON と表示パッケージの交換|個体・VRM・対応表を分離。Prefab なしでモデルを交換。欠損時は同梱 JSON、代替ロボット|旧2個体・モデル再読込|
|016|AnimationSet、通常／SD、部分差分|意味 ID から姿勢・表情・口を独立合成。SD 素材の自動切替は廃止し、別 VRM と対応表で変更|AvatarCheck|
|017|データ追加、重み、優先度、再提示|ReactionRuntime と DialogueCatalog を継承。長文は末尾到達を待つよう時間予算を調整|ロジック・結合|
|018|登録可能な外部機能|ICapability、共通期限、取消・失敗の正規化を維持。時計は通信障害後も使える|追加 Provider・実通信|
|019|依存・処理寿命の分離|Desktop が表示、入力、設定とセッションを所有し、破棄時に購読先と通信を解放。Core／Application を独立ビルド|ロジック・終了試験|

NFR-001～005 に沿い Windows、設定駆動、日本語資料、診断と検証記録を維持する。操作やデータ変更は [README](README.md)、[個体と追加機能](Logic/README.md)、[VRM の設定と権利](Avatar/README.md)、[HTTP 契約と処理上限](backend/README.md) を参照する。

## 実行時の境界

1. Desktop が初期設定を読み、WindowsHost で位置・最前面とタスクバーを設定する。StatusIndicator が使えない環境ではタスクバーの表示を要求する。Windows の [MousePassthroughPolygon](https://docs.godotengine.org/en/stable/classes/class_window.html#class-window-property-mouse-passthrough-polygon) は領域外の描画にも影響するため、カーソル下の UI とモデルのアルファを見てウィンドウ全体の入力透過を切り替える。高速移動直後の判定にはフレーム単位の遅れがあり得る。GPU からの画素取得はモデル範囲内に限定する。
2. DesktopSession が個体、登録、ReactionRuntime、MascotSession を構築する。表示完了は音声停止とスクロール末尾で判定し、フェード終了後に待機へ移る。取消では表示と音声を即座に消し、世代違いの通知を排除する。演出の終了待ちは別途最大 5 秒。入力欄と設定表示中は新規の自律要求を抑止する。
3. 会話は Godot 内の HttpClient が 127.0.0.1:8765/chat へ送信する。個体の説明は質問と結合し、上流の system メッセージは Python 設定が決める。Python が 127.0.0.1:8080/v1/chat/completions を呼ぶ。どのプロセスも外部で起動した別のプロセスに終了命令を送らない。時計は同じ登録経路で OS の現在時刻を使う。
4. アプリ独自ログは利用者領域の logs/mascot-yyyyMMdd.log、既定 14 日。会話の本文を通常ログへ書かない。Python は標準エラーに状態を出す。検証モードだけは固定試験質問への回答と PNG を local 内に残す。サーバー自身のログ設定は別管理。

## 検証記録

2026-12-30 JST、Windows、Godot 4.8.stable.mono.official.6b1d9928d、OpenGL Compatibility、GeForce RTX 5070 Ti、.NET SDK 10.0.302、Python 3.14.3、aiohttp 3.13.3。

|操作|結果|
|---|---|
|dotnet build および dotnet build -c ExportRelease|両構成とも警告 0、エラー 0。C# アセンブリのビルド|
|python -m unittest discover -s backend -v|7 件成功。上流未起動、過大入力、異常応答、転送、並列要求、期限と切断取消を含む|
|Logic/Tests/check_chain.py に Navigator と Beacon のパスを渡す|30 項目成功。独立試験 25 項目を含む。旧 JSON は初期イベントと時計画像 ID・表まで|
|Avatar/AvatarCheck.tscn を通常・headless で起動|両方成功。実画素は通常版のみ。添付 VRM 0.0、55 ボーン・12 表情。別モデルの実 VRM 1.0 は未確認|
|Import-UnitySettings.ps1 に旧 appsettings.json を渡す|16 項目を新規出力。音量 80、幅 420、間隔 60。旧 LAN 接続先は出力せず|
|Start-LocalModel.ps1、python backend/server.py、Start-Mascot.ps1 -Live|実モデルを使った Windows 結合試験で SMOKE PASS。起動した検証プロセスは終了|

Windows 結合試験では Qwen3.5-9B-Q4_K_M.gguf と独立した llama-server（CUDA12、63cce87）を使用。3 と 6 の和に「9」と応答して吹き出しに描画。別要求で生成中に音量変更後、Esc 入力を与え、llama-server の cancel task と枠の解放を確認。接続不能ポートで Python 未起動時の診断と、その後の時計を確認した。実モデルの回答精度や他のモデルの互換性を評価したものではない。

ウィンドウの透過可否、透明画素、最前面フラグ、トレイ登録領域、トレイメニューのシグナルから時計、モデルと背景の画素判定、位置保存、2 画面の左右端、設定画面、長文の自動送り、末尾移動後の完了、消音と設定破損保護を確認。WASAPI のマスターバスでピーク約 −16 dB、口の入力値約 0.83 を測定。実行画像で全身・時計・長文末尾・設定を確認。初回に見つけた Windows の親子指定と最前面指定の競合、移動直後の旧座標保存を修正し再試験した。

再試験は README の A・B 起動後に C で `./Start-Mascot.ps1 -Live` を実行する。`-Smoke` は実回答の内容と実生成の取消を要求しない。通常の設定を使わず local/smoke に既定値を作る。検証用 VRM、音声デバイス、Windows のトレイと描画環境が必要。スクリーンショットは local 内の hello、clock、left、long、end、options、compose、answer の各 PNG。検証用素材を含むため管理外。

### 残る確認と制約

- キー、ドラッグ、トレイはアプリ側から入力またはシグナルを与えた。物理マウスや IME での連続操作、背面アプリへのクリック到達、タスクバー切替、Explorer 再起動、異なる DPI での長期動作は未確認。別アプリとの前後関係と実スピーカーからの聴感も未確認。
- 音声は WAV と欠損時の短い通知音。口は振幅に追従する。日本語 TTS、音素解析、揺れ物、MToon 完全再現、VRMA は未対応。VRM 1.0 は合成メタデータの試験まで。
- 初回の移植時点では Godot のエクスポートテンプレート未配置。後続の配布検証で Windows 版を書き出し、下記の範囲まで確認した。

## 配布候補の追加検証（2026-12-30 JST）

REQ-002、006、010、012、013、019 関連。Windows の起動入口を [Launcher](Launcher/README.md) にまとめた。本体を直接起動した場合は従来どおり、外部サービスを起動しない。ランチャーはモデル準備・中継受付・本体の段階を表示し、Godot 側は個体データ、時計と星の画像、トレイアイコン、通知音、VRM を準備する。非表示の本体とは別の SubViewport で初回描画を実行し、実際に表示したフレームの描画完了を通知する。進捗率は段階別の目安。代替のロボットやオフライン起動も受け付ける。

- Godot 4.8 .NET 公式テンプレートの SHA512 を検証し、Windows x64 の EXE と PCK、自己完結型 .NET 10、Python 3.14.3・aiohttp 3.14.5 の PyInstaller 6.22.3 版を出力。配布 ZIP のファイル一覧で VRM、GGUF、ログ、利用者設定の混入がないことを確認した。
- ZIP 展開後、この PC の検証用コピーにだけ提供 VRM を追加した。Shortcut.ps1 で作成したデスクトップリンクから起動し、再度開いた場合は二重起動を抑止。実 VRM の読込と WASAPI 初期化、Windows の通常の閉じる要求から終了処理、ランチャーと所有した 2 サーバーの消滅を確認した。モデル準備中にスプラッシュを閉じる試験でも所有プロセスが残らないことを確認した。
- 展開した MascotLauncher.exe --live で Qwen3.5-9B に対する Godot → 同梱中継 → llama.cpp の試験が終了コード 0。別試験で python packaging/check_external.py dist/MyDesktopMaskot を実行。先に開いた模擬上流だけを再利用し、ランチャーの終了後も同じ上流が応答した。外部所有の実モデルプロセス維持は模擬上流での確認に限定。
- 本体の終了演出と取消を待った後、子サーバーには Windows Job の終了を適用する。サーバー固有の終了処理完了までは保証しない。別 PC の新規環境、コード署名、SmartScreen、長時間常駐、公開配布の権利確認は未完了。配布候補はローカルの成果物であり、リリース公開は行っていない。
