# ローカル会話サーバー

Godot からの要求を Python が受け、別プロセスの [llama.cpp のチャット API](https://github.com/ggml-org/llama.cpp/blob/master/tools/server/README.md) に送る。会話履歴は保存しない。上流のモデルとテンプレートは利用者が用意する。実モデルのライセンス、推論環境、会話テンプレートの対応状況を確認して使う。

## Windows での起動

各 PowerShell をリポジトリのルートで開く。初回は次を実行する。Python 3.11 以上が必要。動作確認環境は Python 3.14.3、aiohttp 3.13.3。

```powershell
python -m venv backend/.venv
backend/.venv/Scripts/python.exe -m pip install -r backend/requirements.txt
```

1. 端末 A で llama.cpp を起動する。下のパスは各自の環境に合わせる。既に動いている場合は起動を省略し、後述の接続設定を合わせる。

   ```powershell
   & 'C:\llama.cpp\llama-server.exe' -m 'C:\models\chat.gguf' --alias mascot --host 127.0.0.1 --port 8080 --cors-origins localhost --no-webui
   ```

   上の例は CORS を同一オリジンに制限するオプションを備えた版を使う。`llama-server.exe --help` を確認する。推論過程に出力枠を使い切るモデルでは、モデルとサーバーが対応していれば `--reasoning off` を付けるか、生成上限と時間制限を調整する。

   モデルなしで確認する場合、端末 A で代わりに次を実行する。模擬サーバーは受信した入力を「【模擬応答】」付きで返す。実サーバーと同じポートには同時に起動できない。既存のプロセスがあるときは `--port 18080` を付け、Python の `llama_url` も変更する。

   ```powershell
   backend/.venv/Scripts/python.exe backend/mock_llama.py
   ```

2. 端末 B でバックエンドを起動する。

   ```powershell
   backend/.venv/Scripts/python.exe backend/server.py
   ```

3. 端末 C で次の疎通確認を行う。続いて [Godot クライアント](../README.md) を起動する。バックエンドを後から起動したときは再度会話を要求する。

   ```powershell
   $body = [Text.Encoding]::UTF8.GetBytes('{"prompt":"こんにちは"}')
   Invoke-RestMethod -Method Post -Uri http://127.0.0.1:8765/chat -Body $body -ContentType application/json
   ```

4. 終了は Godot を閉じ、今回起動した端末 B、A の順に Ctrl+C を押す。各プロセスは起動した人が所有する。Godot と Python は他プロセスの起動・終了操作を行わない。共有サーバーは起動したままにできる。

## 設定

既定の [config.json](config.json) を `backend/local.json` にコピーして必要な項目を変える。次の起動時に `backend/.venv/Scripts/python.exe backend/server.py --config backend/local.json` を使う。設定はファイル全体を読み、項目の不足・未知のキー・不正な範囲があれば起動を中止する。

|設定|用途|
|---|---|
|listen_port|Python のポート。既定 8765。Godot の接続先ポートと合わせる|
|llama_url|llama.cpp の URL。既定 http://127.0.0.1:8080/v1/chat/completions 。Python の待受と別ポート、平文 HTTP・IPv4 ループバック限定|
|model|llama.cpp のモデル ID。上の例の `--alias` と合わせる。GGUF の指定は端末 A の `-m` で行う|
|system|先頭の system メッセージ。空文字なら省略する。最大 4096 文字|
|temperature / top_p / max_tokens|生成の温度 0～2、累積確率 0.001～1、出力トークン上限 1～8192。上流のコンテキスト長にも依存する|
|timeout_seconds|上流全体の期限 0.05～600 秒。既定 30 秒。接続は最長 5 秒。Godot 側の期限には数秒の余裕を持たせる|
|max_prompt_chars|個体の説明等を含む入力の上限。1～4096 文字|
|log_level|標準エラーへのログ。DEBUG、INFO、WARNING、ERROR。通常の処理ログには本文・応答を含めない。llama.cpp 側のログは別管理|

## 通信と異常時の扱い

- Godot → Python は `POST /chat`、非圧縮の UTF-8 `application/json`、本文 64 KiB 以内。`{"prompt":"質問"}` のみ受け付ける。200 は `{"text":"回答"}`、処理失敗は `{"error":"利用者向けの説明"}`。同時処理数は 1。別の要求は待たせずに返す。
- Python → llama.cpp は `POST /v1/chat/completions`。例は `{"model":"mascot","messages":[{"role":"system","content":"簡潔に"},{"role":"user","content":"質問"}],"temperature":0.6,"top_p":0.9,"max_tokens":384,"stream":false}`。200 の非圧縮 JSON、最大 256 KiB から `choices[0].message.content` の空白だけでない 16384 文字以内の文字列を取り出す。自動再試行はしない。
- 400 は入力不正、403 は Host やブラウザからの要求を拒否、408 は入力受信の 5 秒超過、413 は入力過大、415 は非対応形式、429 は会話中、502 は上流のエラー・応答異常、503 は接続失敗・上流混雑、504 は期限超過。Python 自体が未起動の場合は Godot 側で接続失敗となる。
- 生成中にクライアントが HTTP 接続を閉じると Python の処理を取り消し、上流の接続を閉じて処理枠を解放する。上流の計算停止時期は使用中の llama.cpp に依存する。プロセスの強制終了はしない。
- 127.0.0.1 だけで待ち受ける。上流通信は環境プロキシ・リダイレクトに追従しない。ブラウザからの Origin 付き要求等は拒否する。認証はなく、同一 PC 上の他プロセスからは利用可能。共有環境ではこの点を考慮し、ポート転送や外部公開は行わない。

## 検証

```powershell
backend/.venv/Scripts/python.exe -m unittest discover -s backend -v
```

Windows でループバック HTTP を使った自動試験 7 件が成功した。生成パラメーター、入力制限、異常応答・転送拒否、設定検証、上流未起動、時間切れ、処理中の重複と切断取消・再受付を確認。別プロセスの `server.py` と `mock_llama.py` でも HTTP 200 と模擬応答を確認した。これらは実モデルの推論品質や GPU の停止を検証しない。

手動で障害を再現するには端末 A の模擬サーバーを `--mode broken`（異常応答）、`--mode busy`（混雑）、`--mode slow`（60 秒遅延）付きで起動し直す。期限は既定値を使う。遅延中にクライアントで取り消すと端末 B に取消ログが出る。通常モードで再起動し、再要求が成功することも確認する。

### 実モデルの追加確認

Windows で Qwen3.5-9B-Q4_K_M.gguf を読み込んだ llama-server に対し、テスト用ポートで起動した同じ Python アプリから通常生成、長文生成の途中切断、再生成が成功した。llama-server 側でも取消ログを確認した。この構成では `--reasoning off` を使用した。他モデルや別バージョンでの計算停止は未確認。
