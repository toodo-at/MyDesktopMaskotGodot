using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using MyDesktopMaskot.Core;
using MyDesktopMaskot.Core.Capabilities;
using MyDesktopMaskot.Infrastructure.Capabilities;

var path = Path.Combine(AppContext.BaseDirectory, "character.json");
var clock = new TestClock();
bool complete = true;
var log = new List<string>();
PresentationRequest view = null;
int passed = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name + " " + string.Join(Environment.NewLine, log));
    Console.WriteLine("OK " + name);
    passed++;
}

using var listener = new TcpListener(IPAddress.Loopback, 0);
listener.Start();
string endpoint = "http://" + listener.LocalEndpoint + "/chat";
using var session = new DesktopSession(path, endpoint, 1, r => view = r, () => view = null,
    () => complete, log.Add, host => host.Register(new Answer(), "確認"), clock);
void Tick(double advance = 0, bool auto = false, bool modal = false)
{
    clock.Now += advance;
    session.Tick(auto, 10, modal);
}
void Wait()
{
    for (int i = 0; i < 400 && session.IsRequesting; ++i)
    {
        Tick();
        Thread.Sleep(10);
    }
    if (session.IsRequesting) throw new TimeoutException();
}

session.Start();
Check(view.Action == "Wave" && view.Voice == "chime" && log.Count == 0, "個体定義と添付音声");
Tick(7);
Check(!session.IsBusy && view.Action == "Idle", "待機復帰");
Check(session.Interact() && view.Action == "Touch", "操作反応");
Check(session.Clock(), "時計受付");
Wait();
Check(view.Payload.ImageId == "shared.clock" && view.Payload.TableRows.Count == 4, "オフライン画像・日時表");
Check(session.Providers.Count() == 3, "追加機能一覧");
session.Execute("answer");
Wait();
Check(view.Text == "回答", "追加機能の結果");
Check(session.Request("質問") && !session.Request("重複"), "重複受付を拒否");
var request = await Respond(200, """{"text":"テスト回答"}""");
Wait();
Check(request.EndsWith("質問") && view.Text == "テスト回答", "模擬HTTP成功");
complete = false;
session.Request("長文");
await Respond(200, JsonSerializer.Serialize(new { text = new string('文', 16384) }));
Wait();
Tick(301);
Check(view.Text.Length == 16384 && session.IsBusy, "長文スクロール中の保持");
complete = true;
Tick();
Check(!session.IsBusy && view.Action == "Idle", "末尾到達後の終了");
session.Execute("conversation.generate");
var defaultPrompt = await Respond(200, """{"text":"一覧"}""");
Wait();
Check(defaultPrompt.EndsWith("今日はどんなことができますか？") && view.Text == "一覧", "機能一覧からの既定質問");
session.Request("過負荷");
await Respond(503, """{"error":"非公開"}""");
Wait();
Check(view.Text.Contains("llama.cpp") && !string.Join("", log).Contains("非公開"), "上流未起動と本文非記録");
session.Request("異常");
await Respond(200, """{"text":5}""");
Wait();
Check(view.Text.Contains("不正"), "異常応答");
session.Request("取消");
using (var slow = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(3)))
{
    session.Cancel();
    Check(!session.IsBusy && view == null, "生成中の取消");
    Check(session.Clock(), "取消後の別機能");
    Wait();
    Check(view.Text.Contains("時刻"), "旧通知の破棄");
}
for (int i = 0; i < 100 && !session.Request("期限"); ++i) Thread.Sleep(10);
using (var slow = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(3)))
{
    Wait();
    Check(view.Text.Contains("時間内"), "共通期限");
}
session.Cancel();
Tick(0, true);
Tick(12, true, true);
Check(!session.IsBusy, "モーダル中の抑止");
Tick(1, true);
Check(session.IsRequesting, "自律発話");
session.BeginShutdown();
Tick(6);
Check(session.IsShutdownComplete, "生成中の終了");
listener.Stop();
using var offline = new BackendCapability(endpoint);
var result = await offline.ExecuteAsync(new CapabilityRequest(offline.Id, "テスト"), default);
Check(result.ErrorCode == "backend_offline", "バックエンド未起動");
var over = await offline.ExecuteAsync(new CapabilityRequest(offline.Id, new string('a', 4097)), default);
Check(over.ErrorCode == "input_size", "文字数上限");
using var invalid = new BackendCapability("http://example.invalid:8765/chat");
Check(!invalid.IsAvailable, "外部ホストを拒否");
using var fallback = new DesktopSession(path + ".missing", endpoint, 10, r => view = r, () => view = null, () => true, log.Add);
fallback.Start();
Check(view.Action == "Wave" && log.Last().Contains("同梱"), "ファイル欠落時の同梱版");
foreach (var option in args)
{
    if (option.StartsWith("http://127.0.0.1:", StringComparison.Ordinal))
    {
        using var python = new BackendCapability(option);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var response = await python.ExecuteAsync(new CapabilityRequest(python.Id, "接続確認"), limit.Token);
        Check(response.IsSuccess && response.Text.Contains("模擬応答") && response.Text.Contains("接続確認"), "C# → Python → 模擬 llama.cpp");
    }
    else
    {
        log.Clear();
        using var imported = new DesktopSession(option, endpoint, 10, r => view = r, () => view = null, () => true, log.Add);
        imported.Start();
        Check(!log.Any(x => x.Contains("同梱版")) && view.Action == "Startup", "旧定義の登場 " + Path.GetFileName(option));
        imported.Clock();
        for (int i = 0; i < 100 && imported.IsRequesting; ++i)
        {
            imported.Tick(false, 60, false);
            Thread.Sleep(10);
        }
        Check(view.Payload?.ImageId == "shared.clock" && view.Payload.TableRows.Count == 4, "旧定義の時計 " + Path.GetFileName(option));
    }
}
Console.WriteLine($"{passed} checks passed");

async Task<string> Respond(int status, string body)
{
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
    using var socket = await listener.AcceptTcpClientAsync(deadline.Token);
    using var stream = socket.GetStream();
    using var reader = new StreamReader(stream, Encoding.ASCII);
    string line = await reader.ReadLineAsync(deadline.Token);
    if (line != "POST /chat HTTP/1.1") throw new Exception(line);
    int length = 0;
    while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync(deadline.Token)))
        if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) length = int.Parse(line.Split(':')[1]);
    var payload = new char[length];
    await reader.ReadBlockAsync(payload.AsMemory(), deadline.Token);
    using var document = JsonDocument.Parse(new string(payload));
    string reply = $"HTTP/1.1 {status} Response\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}";
    await stream.WriteAsync(Encoding.UTF8.GetBytes(reply), deadline.Token);
    return document.RootElement.GetProperty("prompt").GetString();
}

sealed class TestClock : IClock { public double Now { get; set; } }

sealed class Answer : ICapability
{
    public string Id => "answer";
    public bool IsAvailable => true;
    public Task<CapabilityResult> ExecuteAsync(CapabilityRequest request, CancellationToken token, IProgress<CapabilityProgress> progress = null)
        => Task.FromResult(CapabilityResult.Success("回答"));
}
