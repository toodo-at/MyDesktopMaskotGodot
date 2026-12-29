using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MyDesktopMaskot.Core.Capabilities;

namespace MyDesktopMaskot.Infrastructure.Capabilities;

/// <summary>ローカル Python サーバーとの単発会話を受け持ちます。外部プロセスの起動・終了権限は持ちません。</summary>
internal sealed class BackendCapability : ICapability, IDisposable
{
    private readonly HttpClient client;
    private readonly Uri endpoint;

    internal BackendCapability(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "http"
            && uri.Host == "127.0.0.1" && uri.UserInfo.Length == 0 && uri.Port > 0
            && uri.Query.Length == 0 && uri.Fragment.Length == 0)
        {
            endpoint = uri.AbsolutePath == "/" ? new Uri(uri, "/chat") : uri;
        }
        client = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false })
        {
            Timeout = Timeout.InfiniteTimeSpan, // 共通の期限と取消を Registry が所有します。
            MaxResponseContentBufferSize = 256 * 1024
        };
    }

    /// <inheritdoc/>
    public string Id => "conversation.generate";
    /// <inheritdoc/>
    public bool IsAvailable => endpoint != null;

    /// <inheritdoc/>
    public async Task<CapabilityResult> ExecuteAsync(CapabilityRequest request, CancellationToken token,
        IProgress<CapabilityProgress> progress = null)
    {
        if (!IsAvailable) return Failure("provider_unavailable", "ローカル接続先を確認してください。");
        string prompt = string.IsNullOrWhiteSpace(request.SystemPrompt) ? request.Input :
            request.SystemPrompt.Trim() + "\n\n" + request.Input;
        if (string.IsNullOrWhiteSpace(request.Input) || prompt.EnumerateRunes().Take(4097).Count() > 4096)
            return Failure("input_size", "質問を入力してください。個体の説明を含めて4096文字までです。");

        try
        {
            progress?.Report(new CapabilityProgress("ローカル生成を要求中"));
            using var message = new StringContent(JsonSerializer.Serialize(new { prompt }), Encoding.UTF8, "application/json");
            using var response = await client.PostAsync(endpoint, message, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                // 応答本文をそのまま表示・記録しません。サーバーや中継先の内部情報が混入する恐れがあります。
                return (int)response.StatusCode switch
                {
                    408 or 504 => Failure("provider_timeout", "生成の時間切れです。質問を短くしてお試しください。", true),
                    429 => Failure("provider_busy", "生成サーバーは使用中です。少し待ってください。", true),
                    502 => Failure("upstream_invalid", "llama.cpp の応答を確認できません。モデルと設定を確認してください。", true),
                    503 => Failure("upstream_unavailable", "llama.cpp に接続できません。サーバーの起動を確認してください。", true),
                    400 or 413 => Failure("input_size", "質問を短くしてお試しください。"),
                    _ => Failure("http_" + (int)response.StatusCode, "会話サービスの接続先と設定を確認してください。")
                };
            }
            if (response.Content.Headers.ContentType?.MediaType != "application/json") return Invalid();
            using var result = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
            if (result.RootElement.ValueKind != JsonValueKind.Object ||
                !result.RootElement.TryGetProperty("text", out var value) || value.ValueKind != JsonValueKind.String) return Invalid();
            string text = value.GetString();
            return string.IsNullOrWhiteSpace(text) || text.EnumerateRunes().Take(16385).Count() > 16384
                ? Invalid() : CapabilityResult.Success(text.Trim());
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or HttpIOException) { return Invalid(); }
        catch (HttpRequestException e) when (e.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded) { return Invalid(); }
        catch (HttpRequestException)
        {
            return Failure("backend_offline", "Python バックエンドに接続できません。起動状態とポートを確認してください。", true);
        }
    }

    private static CapabilityResult Failure(string code, string userText, bool retry = false) =>
        CapabilityResult.Failure(code, "ローカル生成失敗", retry, userText);

    private static CapabilityResult Invalid() =>
        Failure("invalid_response", "会話サービスの応答形式または長さが不正です。");

    /// <inheritdoc/>
    public void Dispose() => client.Dispose();
}
