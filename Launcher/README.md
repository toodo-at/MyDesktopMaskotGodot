# Windows 用ランチャー

利用者は配布フォルダーの `MascotLauncher.exe` を指すショートカットを開く。スプラッシュの右上の × または Esc で起動を取り消せる。準備後はマスコットの設定・トレイから「終了」を選ぶ。コンソールを開いておく必要はない。

## 透過表示

起動中は本体の吹き出しと同じ白・紺・青・ミントの配色で、処理の説明と進捗だけを表示する。Windows の UpdateLayeredWindow で各画素の透明度を合成し、周囲のデスクトップを透かす。三点と小さな泡は待機中にも動き、初回描画を確認するとフェードアウトする。右上の × と Esc は起動取消用。アプリ名や宣伝文は表示しない。

## 起動・終了の流れ

1. Windows のログオンセッション単位で名前付き Mutex を確保する。起動中のランチャーがあれば、二度目の起動は子プロセスを生成せずに終了する。個別の EXE や開発用スクリプトの直接実行には適用されない。
2. 専用の Windows Job を作成する。既定では `backend/config.json` の `listen_port` と `llama_url` を読む。Python 側のポートが応答済みなら、既存の会話サービスが管理されているとみなして両サービスの起動を省く。llama.cpp 側だけ応答済みなら、その起動だけを省く。ポート確認は TCP の疎通確認であり、応答相手の認証は行わない。信頼できるローカルサービスを指定する。
3. 必要に応じて llama-server を起動し、`/health` の成功を待つ。続いて Python バックエンドを起動し、127.0.0.1 のポート受付を待つ。起動ファイルが欠けている場合や待機期限を超えた場合は、会話機能を待たずに本体を開く。起動済みで読み込みが続くサービスは本体終了まで維持する。
4. 本体の `MyDesktopMaskotGodot.exe` を開く。開発時だけ、ソース直下まで親フォルダーをたどり、Godot .NET に `--path` を渡す。起動ごとに一時ファイルのパスを環境変数 `MASCOT_READY_FILE` として本体に渡す。進捗はファイルに書かれた UTF-8 の処理段階を表示する。パーセントは段階ごとの目安。Godot の初回描画後に `ready` を受け取るとスプラッシュを隠す。本体の準備期限を超えた場合は起動を取り消す。
5. 本体の通常終了では Godot 内の終了処理を待ってから Job を閉じる。取消・異常終了時にもランチャーが作成し Job に登録したプロセスだけを OS が終了する。常駐済みの外部サーバーには終了要求を送らない。所有している補助プロセスには Job の終了が適用され、個々のコンソール終了ハンドラーの完了までは保証しない。

## 設定

EXE の隣の [launcher.json](launcher.json) は起動時に読み直す。ファイルのパスは配布フォルダー基準、絶対パス、`%USERPROFILE%` などの Windows 環境変数を使用できる。実行ファイルや引数を指定できるため、信頼できる設定とプログラムを使用する。移動先 PC で配布フォルダーへ書き込めない場合は、書き込める場所にコピーして設定する。

|設定|動作|
|---|---|
|StartLlama、StartBackend|各サービスの起動を許可。両方 false なら本体だけ起動し、接続先は本体設定に従う。|
|LlamaServer、Model、Vendor|llama-server 本体、GGUF、必要なら DLL のあるフォルダー。Vendor は子プロセスの PATH にだけ追加。検証例はローカルにインストール済みの CUDA 版を直接使用する。LM Studio のアプリやサーバーの起動は不要。|
|LlamaOptions|追加の引数を一要素ずつ指定する。対応オプションは導入したサーバーで確認する。モデル・別名・ホスト・ポートはランチャーが付与する。別名は backend/config.json の model。|
|Python|配布用の `backend/MascotBackend/MascotBackend.exe` があればそれを優先。なければ指定した Python 実行ファイルを使う。空文字なら backend/.venv、次に PATH の python.exe を探す。Python 実行時は [依存パッケージ](../backend/requirements.txt) が必要。|
|Godot|開発用 Godot 4.8 .NET のパス。配布時は本体 EXE が優先。|
|ModelTimeoutSeconds、BackendTimeoutSeconds、ClientTimeoutSeconds|モデル、会話サービス、本体の準備待機期限。既定 45、10、60 秒。|

通信先を変更した場合は、[バックエンド設定](../backend/config.json) と Godot 側の Endpoint を合わせる。ログは `%LOCALAPPDATA%\MyDesktopMaskotGodot\launcher.log` に書き、1 MiB を超えたら前回分を .old に退避する。

## 開発者確認

リポジトリ直下から PowerShell で実行する。開発用の通常ビルドには .NET 10 SDK と Windows Desktop Runtime 10 が必要。

```powershell
dotnet build MyDesktopMaskotGodot.csproj
dotnet build Launcher/MascotLauncher.csproj -c Release
$exe = './Launcher/bin/Release/net10.0-windows/MascotLauncher.exe'
& $exe --preview "$PWD/splash-preview.png"
& $exe --live
```

`--preview` は描画の確認用で、サービスと本体は起動しない。`--live` は Godot 側の `--smoke --live` を、`--smoke` は同名の試験だけを有効にする。どちらも専用のモデル・保存領域と実行環境が必要。[検証条件](../PORTING.md) を確認する。
