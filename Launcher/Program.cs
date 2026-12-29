using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace MascotLauncher;

/// <summary>同梱設定で指定したローカルの実行ファイルを使う。配置先に応じて設定を差し替える。</summary>
internal sealed record LauncherOptions(
    bool StartLlama, bool StartBackend, string LlamaServer, string Model, string Vendor, string[] LlamaOptions,
    string Python, string Godot, int ModelTimeoutSeconds, int BackendTimeoutSeconds, int ClientTimeoutSeconds);

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var window = new Splash();
        if (args is ["--preview", var file])
        {
            window.SavePreview(file);
            return 0;
        }
        using var mutex = new Mutex(true, @"Local\MyDesktopMaskotGodot.Launcher", out bool first);
        if (!first) { Log("二重起動を抑止"); return 0; }
        using var cancel = new CancellationTokenSource();
        int result = 0;
        window.FormClosing += (_, e) =>
        {
            if (window.Running)
            {
                e.Cancel = true;
                cancel.Cancel();
            }
        };
        window.Shown += async (_, _) =>
        {
            try
            {
                Log("開始");
                await Launch(window, args, cancel.Token);
            }
            catch (OperationCanceledException) { Log("起動取消"); }
            catch (Exception ex)
            {
                result = 1;
                Log(ex.ToString());
                MessageBox.Show("起動できませんでした。\n" + ex.Message, "デスクトップマスコット",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { window.Running = false; window.Close(); }
        };
        Application.Run(window);
        Log("終了");
        return result;
    }

    internal static void Log(string text)
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MyDesktopMaskotGodot");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "launcher.log");
            if (File.Exists(file) && new FileInfo(file).Length > 1_048_576) File.Move(file, file + ".old", true);
            File.AppendAllText(file, $"{DateTimeOffset.Now:O} {text}\n");
        }
        catch (Exception e) { Debug.WriteLine(e); }
    }

    private static string Root()
    {
        var start = new DirectoryInfo(AppContext.BaseDirectory);
        if (File.Exists(Path.Combine(start.FullName, "MyDesktopMaskotGodot.exe"))) return start.FullName;
        for (var dir = start; dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "project.godot"))) return dir.FullName;
        return start.FullName;
    }

    private static async Task<bool> Listening(int port, CancellationToken token)
    {
        using var client = new TcpClient();
        try
        {
            await client.ConnectAsync(IPAddress.Loopback, port, token).AsTask().WaitAsync(TimeSpan.FromMilliseconds(250), token);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or TimeoutException) { return false; }
    }

    private static async Task<bool> WaitService(Process process, int port, int seconds, bool llama, CancellationToken token)
    {
        var clock = Stopwatch.StartNew();
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(1) };
        while (!process.HasExited && clock.Elapsed.TotalSeconds < Math.Clamp(seconds, 1, 600))
        {
            token.ThrowIfCancellationRequested();
            if (llama)
            {
                try
                {
                    using var response = await http.GetAsync($"http://127.0.0.1:{port}/health",
                        HttpCompletionOption.ResponseHeadersRead, token);
                    if (response.IsSuccessStatusCode) return true;
                }
                catch (HttpRequestException) { }
                catch (TaskCanceledException) when (!token.IsCancellationRequested) { }
            }
            else if (await Listening(port, token)) return true;
            await Task.Delay(160, token);
        }
        return false;
    }

    private static async Task Launch(Splash window, string[] args, CancellationToken token)
    {
        string root = Root();
        string Resolve(string path) => string.IsNullOrWhiteSpace(path) ? "" :
            Path.GetFullPath(Environment.ExpandEnvironmentVariables(path), root);
        string config = Path.Combine(AppContext.BaseDirectory, "launcher.json");
        window.Step("設定を確認しています", 8);
        await Task.Yield();
        var options = JsonSerializer.Deserialize<LauncherOptions>(await File.ReadAllTextAsync(config, token))
            ?? throw new InvalidDataException("launcher.json を確認してください。");
        using var group = new ChildGroup();
        var stopwatch = Stopwatch.StartNew();
        string connection = "ローカル AI";
        async Task Services()
        {
            if (!options.StartBackend && !options.StartLlama) { connection = "外部接続モード"; return; }
            string backend = Resolve("backend/config.json");
            using var json = JsonDocument.Parse(await File.ReadAllTextAsync(backend, token));
            var url = new Uri(json.RootElement.GetProperty("llama_url").GetString()!);
            int port = json.RootElement.GetProperty("listen_port").GetInt32();
            string alias = json.RootElement.GetProperty("model").GetString()!;
            if (url.Scheme != "http" || url.Host != "127.0.0.1" || url.Port < 1 || port is < 1 or > 65535 || port == url.Port)
                throw new InvalidDataException("backend/config.json のローカル接続先が不正です。");
            window.Step("ローカル接続を確認しています", 16);
            if (await Listening(port, token))
            {
                Log("既存の会話サービスを使用。子プロセスの起動を省略");
                connection = "外部接続モード";
                return;
            }
            if (!await Listening(url.Port, token))
            {
                string executable = Resolve(options.LlamaServer);
                string model = Resolve(options.Model);
                if (!options.StartLlama || !File.Exists(executable) || !File.Exists(model))
                {
                    Log("モデル未指定または不在。外部起動を待機");
                    connection = "オフライン";
                }
                else
                {
                    token.ThrowIfCancellationRequested();
                    window.Step("会話モデルを読み込んでいます", 32);
                    var llama = group.Start(root, executable,
                        [.. options.LlamaOptions, "-m", model, "--alias", alias, "--host", "127.0.0.1", "--port", url.Port.ToString()],
                        vendor: Resolve(options.Vendor));
                    if (!await WaitService(llama, url.Port, options.ModelTimeoutSeconds, true, token))
                    {
                        Log("モデルは未準備。オフラインで継続");
                        connection = "オフライン";
                    }
                }
            }
            else Log("既存の llama.cpp を使用");
            if (!options.StartBackend) { connection = "オフライン"; return; }
            token.ThrowIfCancellationRequested();
            window.Step("会話サービスを準備しています", 51);
            string packaged = Resolve("backend/MascotBackend/MascotBackend.exe");
            string python = Resolve(options.Python);
            if (python == "") python = Resolve("backend/.venv/Scripts/python.exe");
            if (string.IsNullOrWhiteSpace(options.Python) && !File.Exists(python))
                python = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
                    .Where(x => Path.IsPathFullyQualified(x) && !x.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase))
                    .Select(x => Path.Combine(x, "python.exe")).FirstOrDefault(File.Exists) ?? "";
            Process service;
            if (File.Exists(packaged))
                service = group.Start(root, packaged, ["--config", backend]);
            else if (File.Exists(python) && File.Exists(Resolve("backend/server.py")))
                service = group.Start(root, python, [Resolve("backend/server.py"), "--config", backend]);
            else { Log("Python とパッケージがありません"); connection = "オフライン"; return; }
            if (!await WaitService(service, port, options.BackendTimeoutSeconds, false, token))
            {
                Log("会話サービスは未準備。オフラインで継続");
                connection = "オフライン";
            }
        }

        try { await Services(); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            connection = "オフライン";
            Log("会話機能を起動できません " + e.Message);
        }
        token.ThrowIfCancellationRequested();
        window.Step("マスコットを起動しています", 61);
        string handshake = Path.Combine(Path.GetTempPath(), $"Mascot-{Guid.NewGuid():N}.txt");
        string binary = Resolve("MyDesktopMaskotGodot.exe");
        bool exported = File.Exists(binary);
        string[] forwarded = args.Contains("--live") ? ["--", "--smoke", "--live"] :
            args.Contains("--smoke") ? ["--", "--smoke"] : [];
        try
        {
            var client = exported ? group.Start(root, binary, forwarded, handshake)
                : group.Start(root, Resolve(options.Godot), ["--path", root, .. forwarded], handshake);
            var startup = Stopwatch.StartNew();
            string previous = "";
            int progress = 65;
            while (true)
            {
                await Task.Delay(60, token);
                if (client.HasExited) throw new Exception($"本体が準備中に終了しました（{client.ExitCode}）。");
                if (startup.Elapsed.TotalSeconds > Math.Clamp(options.ClientTimeoutSeconds, 3, 600))
                    throw new TimeoutException("本体の準備が時間内に完了しませんでした。");
                if (!File.Exists(handshake)) continue;
                string status;
                try
                {
                    // Godot 側が進捗を書き換える間も書き込みを拒否しない。
                    using var stream = new FileStream(handshake, FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete);
                    using var reader = new StreamReader(stream);
                    status = (await reader.ReadToEndAsync(token)).Trim();
                }
                catch (IOException) { continue; }
                if (status == "ready") break;
                if (status.Length > 0 && previous != status)
                {
                    previous = status;
                    window.Step(status, Math.Min(94, progress += 6));
                }
            }
            window.Step("準備完了　·　" + connection, 100);
            Log("本体準備完了 " + connection);
            await Task.Delay(Math.Max(180, 950 - (int)stopwatch.ElapsedMilliseconds), token);
            await window.FadeOutAsync(token);
            window.Hide();
            window.Running = false;
            await client.WaitForExitAsync(token);
            if (client.ExitCode != 0) throw new Exception($"本体が終了しました（{client.ExitCode}）。");
        }
        finally
        {
            try { File.Delete(handshake); File.Delete(handshake + ".tmp"); }
            catch (IOException e) { Log(e.Message); }
        }
    }
}
