# MyDesktopMaskotGodot

Windows 用の常駐マスコット。Godot 4.8 .NET と .NET 10 SDK、PowerShell 7 を使用する。時計、リアクション、VRM 表示、設定は会話サーバーがなくても利用できる。

## 配布版を起動する

この PC ではデスクトップの **My Desktop Maskot** を開く。独自スプラッシュが表示され、ローカル AI とマスコットを順に準備する。起動中は × または Esc で取り消す。起動後は本体の「設定」→「終了」またはトレイの「終了」で閉じる。起動済みの外部サーバーは終了しない。

別の PC では配布 ZIP をフォルダーごと展開し、MascotLauncher.exe を起動する。Shortcut.ps1 を実行するとデスクトップにリンクを作成できる。展開先を移動した場合はリンクを作り直す。署名のない検証版で、インストーラーと自動更新機能は含まない。

- 配布版は Windows x64 用。Godot、.NET、Python 中継は同梱。VRM と llama.cpp 本体、GGUF は各自で用意する。VRM がない場合は代替表示で起動し、設定から選べる。
- AI の自動起動は同梱の launcher.json を編集する。既定値は検証した CUDA 環境向け。設定の組合せ、停止範囲とログは [ランチャー資料](Launcher/README.md) を参照。
- 開発版と同じ利用者設定を使う。設定の相対パスは展開フォルダーが基準。お使いのファイルを指定する場合は絶対パスを推奨。

## 配布候補のビルド

Windows x64 で PowerShell 7.4 以上、Godot 4.8 .NET、.NET 10 SDK、Python 3.14、curl.exe、tar.exe を用意する。ビルド時に VRM、GGUF、llama.cpp は不要。

1. マスコットが起動中なら設定またはトレイから終了し、プロジェクト直下の [Build.bat](Build.bat) をダブルクリックする。
2. 「完了しました」と表示されたらキーを押してウィンドウを閉じる。失敗時は画面のエラーを確認する。Godot の書き出しログは local/export.log にある。
3. デスクトップの **My Desktop Maskot** を開く。ビルドごとにリンクを作り直す必要はない。配布には dist 内の新しい Windows-日時.zip を使う。

Build.bat は ZIP 作成後に [Update-Desktop.ps1](packaging/Update-Desktop.ps1) で固定先 `dist/MyDesktopMaskot` を更新する。既存のショートカットは変更せず、ない場合のみ作成する。同名のリンクが別の場所を指す場合は警告し、上書きしない。固定先の local（VRM と対応表）、launcher.json、backend/config.json、Logic と Media 内の既存ファイル、AppData の利用者設定を保持する。既存の個体定義や画像などを新しい標準版へ切り替える場合は、日時付きフォルダーの内容と比較して必要なものだけ反映する。

起動中は固定先の更新を中止する。マスコットの終了後、エラーに表示されたコマンドをプロジェクト直下の PowerShell で実行すると、作成済みのビルドを再利用できる。コピー中にエラーが出た場合はその回で置換したファイルを元に戻す。復元警告が出た場合は表示された退避ファイルを確認する。

ターミナルや自動処理からは `.\Build.bat /nopause` でキー入力待ちを省略できる。終了コードは成功時 0、失敗時は 0 以外。バッチは [packaging/Build.ps1](packaging/Build.ps1) を呼び出す。Godot を別の場所に置いた場合は、プロジェクト直下の PowerShell から次のように実行する。

~~~powershell
./packaging/Build.ps1 -UpdateDesktop -Godot 'C:\Godot\Godot_v4.8-stable_mono_win64_console.exe'
~~~

ビルドにはインターネット接続が必要。初回は公式の .NET テンプレート約 1.2 GB を取得し、以降はキャッシュを使用する。依存パッケージの確認とライセンスの取得は毎回実行する。テンプレートの SHA512 を照合し、local に展開する。Godot エクスポート、自己完結型ランチャー、PyInstaller 中継、必要な素材とライセンスを dist/Windows-日時 にまとめ、隣に ZIP を生成する。PowerShell で配布用の出力だけを作る場合は -UpdateDesktop を省略する。

## 開発用にプロセスを個別起動する

移植先のルートを各 PowerShell の作業ディレクトリとする。検証用の VRM はすでに配置済み。表示と時計だけの場合は端末 C だけを開く。

|端末|コマンド|役割・終了|
|---|---|---|
|A| `./Start-LocalModel.ps1` |検証時のローカル Qwen3.5-9B と CUDA 版 llama-server を起動。既存のサーバーを使う場合は省略。自分が起動した端末で Ctrl+C|
|B| `python backend/server.py` |Python 3.11 以上と aiohttp が必要。停止は Ctrl+C|
|C| `./Start-Mascot.ps1` |ビルドして Godot を起動。トレイまたは設定の「終了」で閉じる|

A が起動してから B、C の順に実行する。終了は逆順。各端末は独立し、Godot は B や A のプロセスを所有しない。環境変数や接続設定の恒久変更は不要。A はこの環境にある llama.cpp の実行ファイルを直接使う。LM Studio アプリやその HTTP サーバーを利用しない。モデルは別途利用条件に従う。

別の PC では Godot .NET の実行ファイルを `./Start-Mascot.ps1 -Godot 'C:\Godot\godot_console.exe'` のように指定できる。端末 A の代わりに `python backend/mock_llama.py` を使うと実モデルは不要。Python のインストール、汎用の llama-server 起動例、HTTP 仕様、エラー、模擬サーバーでの検証手順は [backend/README.md](backend/README.md) を参照。上流のモデル名、生成温度、生成上限、期限、URL は [backend/config.json](backend/config.json) を変更後、B を再起動する。

## 操作

- 本体クリックで反応、ドラッグで移動。背景ではマウス入力を下のウィンドウへ渡す。右クリックまたは「設定」で設定画面を開く。画面外へ移動した場合はトレイの「画面中央へ」で復帰。
- 「話す」で質問を入力し、Enter または「送信」。空欄なら個体の既定質問。1 回ごとに独立した会話で、入力欄は 3500 文字まで。生成中は「閉じる」か Esc で取り消す。入力欄が開いている場合は最初の Esc で入力欄を閉じる。「時計」は生成中でも割り込める。
- 長文は自動でスクロールする。「固定」またはホイールで自動送りを止め、「解除」で再開。設定で速度を 0 にすると手動になる。画像・表も同じ領域内でスクロールする。
- アプリにフォーカスがある間は Ctrl+Shift+Space で既定質問、Ctrl+カンマで設定。設定の「機能を実行」は編集中の値を適用せず、確定済みの機能を呼ぶ。
- 既定は自律発話オフ。設定で有効にすると、待機時に既定 60 秒間隔で会話を要求する。応答期限は Godot が 40 秒、Python が 30 秒。通知音を「音声」で止められる。読み上げ音声は同梱しない。

## モデルとデータ

この PC の `local/AliciaSolid.vrm` は提供 ZIP から取り出した検証専用ファイル。Git 管理外で配布対象外。別環境では設定画面で VRM を選ぶか、利用条件を確認したファイルを配置する。欠損時は代替ロボットで起動する。[VRM・利用条件・表情設定](Avatar/README.md) と [個体・セリフ・添付・Provider の追加](Logic/README.md) を参照。

設定の「保存先」で `%APPDATA%\Godot\app_userdata\MyDesktopMaskotGodot` を開く。`settings.json` は初回生成。各パスは絶対パスまたはプロジェクト直下からの相対パス。書き出した実行ファイルではその隣を基準とし、Media と外部定義を別途配置する。変更後は「再読込」。古い入力や未保存の編集値を引き継がず、セッションを作り直す。モデル、個体、接続先、期限の変更も再生成する。通常の音量や操作設定の適用は進行中の生成を維持する。設定破損時は初期値で起動し、移動では上書きせず、保存時に元ファイルを .bak へ退避する。

### Unity 設定から移行する

PowerShell 7 で下記を実行し、出力を確認してから設定ファイルへ必要項目を反映する。利用者設定があれば元のプロジェクト既定値より優先する。自動で元ファイルや現在の設定を変更しない。

```powershell
./Import-UnitySettings.ps1 ../MyDesktopMaskot/Assets/StreamingAssets/Config/appsettings.json ./settings.migrated.json
```

音量・倍率は百分率に換算。幅、スクロール、最前面、タスクバー、最終座標、ドラッグ、演出、音声、発話間隔、ログとキーを移す。座標はウィンドウ左上基準で再配置。旧 LM Studio 接続先、Prefab、Animator、旧 packageId、廃止済み TTS 設定は移さない。個体 JSON は Character、VRM は Model で指定する。旧ログレベルは Information / Warning / Off、音声は ClipOnly / ClipThenProcedural / Off のいずれかに合わせる。移行結果の AutoTalk が true の場合は起動後にローカル生成が行われる。

[要件対応・設計・検証記録](PORTING.md) に実施範囲と今後の確認点を記載した。
