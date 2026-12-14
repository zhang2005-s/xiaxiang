using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AiChatClient.Localization;

namespace AiChatClient.Services;

public class LlmException : Exception
{
    public HttpStatusCode? Status { get; }

    public LlmException(string message, HttpStatusCode? status = null, Exception? inner = null)
        : base(message, inner)
    {
        Status = status;
    }
}

/// <summary>一次请求的用量；快取命中是 DeepSeek 特有栏位，没有就当 0。</summary>
public record Usage(int PromptTokens, int CompletionTokens, int TotalTokens, int CacheHit, int CacheMiss)
{
    public static Usage Empty { get; } = new(0, 0, 0, 0, 0);
}
public record ChatTurn(string Role, string Content);

public record ChatRequest(
    string Endpoint,
    string ApiKey,
    string Model,
    IReadOnlyList<ChatTurn> Messages,
    double Temperature,
    int MaxTokens,
    bool Stream,
    double TopP = 1.0,
    double FrequencyPenalty = 0,
    double PresencePenalty = 0,
    IReadOnlyList<string>? Stop = null,
    string? ReasoningEffort = null,
    string? ExtraParams = null);

public record ConnectionTestResult(bool Ok, string Message, bool Warning = false);

/// <summary>
/// OpenAI 相容的 chat/completions 客户端。DeepSeek、OpenRouter、各家自架都通。
/// </summary>
public class LlmClient
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromMinutes(10)
    };

    /// <summary>
    /// 连通测试。先打 GET /models（不消耗 token），
    /// 端点不支援时再退回一次 max_tokens=1 的对话请求。
    /// </summary>
    public async Task<ConnectionTestResult> TestAsync(
        string endpoint,
        string apiKey,
        string modelId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(apiKey) && !IsLocalEndpoint(endpoint))
        {
            return new ConnectionTestResult(false, Loc.Instance.Pick("还没填 API Key", "还没填 API Key"));
        }

        var baseUrl = NormalizeBase(endpoint);
        var listed = false;
        var modelCount = 0;

        using (var request = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/models"))
        {
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + apiKey);
            }

            try
            {
                using var response = await Http.SendAsync(request, cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    var body = await response.Content.ReadAsStringAsync(cancellationToken);
                    var (contains, count) = ReadModelList(body, modelId);
                    listed = contains;
                    modelCount = count;

                    if (contains)
                    {
                        return new ConnectionTestResult(true, string.Format(Loc.Instance.Pick("已连接 · 可用模型 {0} 个", "已连接 · 可用模型 {0} 个"), count));
                    }

                    // 清单没有这个名字，可能只是别名；用一次 1 token 的对话确认
                }
                else if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    return new ConnectionTestResult(false, string.Format(Loc.Instance.Pick("API Key 无效（{0}）", "API Key 无效（{0}）"), (int)response.StatusCode));
                }
                else if (response.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed))
                {
                    return new ConnectionTestResult(false, string.Format(Loc.Instance.Pick("端点回应 {0}", "端点回应 {0}"), (int)response.StatusCode));
                }
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new ConnectionTestResult(false, Loc.Instance.Pick("连接超时，端点没有回应", "连线逾时，端点没有回应"));
            }
            catch (HttpRequestException)
            {
                return new ConnectionTestResult(false, Loc.Instance.Pick("连不上 ", "连不上 ") + SafeHost(baseUrl));
            }
        }

        try
        {
            var probe = new ChatRequest(
                baseUrl,
                apiKey,
                modelId,
                new List<ChatTurn> { new("user", "hi") },
                0,
                1,
                false);

            await CompleteAsync(probe, cancellationToken);

            var detail = modelCount > 0
                ? string.Format(Loc.Instance.Pick("模型有回应，但 /models 清单（{0} 个）里没有「{1}」，可能只是别名", "模型有回应，但 /models 清单（{0} 个）没有「{1}」，可能只是别名"), modelCount, modelId)
                : Loc.Instance.Pick("模型有回应", "模型有回应");

            return new ConnectionTestResult(true, detail, Warning: modelCount > 0);
        }
        catch (LlmException ex)
        {
            var hint = modelCount > 0
            ? ex.Message + string.Format(Loc.Instance.Pick("（清单里有 {0} 个模型，名称可能不对）", "（清单里有 {0} 个模型，名称可能不对）"), modelCount)
            : ex.Message;
            return new ConnectionTestResult(false, hint);
        }
    }

    private static (bool Listed, int Count) ReadModelList(string body, string modelId)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            {
                return (false, 0);
            }

            var ids = data.EnumerateArray()
                .Where(e => e.TryGetProperty("id", out _))
                .Select(e => e.GetProperty("id").GetString() ?? "")
                .ToList();

            if (ids.Count == 0)
            {
                return (false, 0);
            }

            var listed = !string.IsNullOrWhiteSpace(modelId) &&
                         ids.Contains(modelId, StringComparer.OrdinalIgnoreCase);

            return (listed, ids.Count);
        }
        catch (JsonException)
        {
            return (false, 0);
        }
    }

    /// <summary>抓端点的模型清单（给「取得清单」按钮用）。</summary>
    public async Task<List<string>> ListModelsAsync(string endpoint, string apiKey, CancellationToken cancellationToken)
    {
        var list = new List<string>();
        if (string.IsNullOrWhiteSpace(apiKey) && !IsLocalEndpoint(endpoint))
        {
            return list;
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, NormalizeBase(endpoint) + "/models");
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + apiKey);
        }

        using var response = await Http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new LlmException(string.Format(Loc.Instance.Pick("端点回应 {0}", "端点回应 {0}"), (int)response.StatusCode), response.StatusCode);
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(body);

        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
        {
            return list;
        }

        foreach (var item in data.EnumerateArray())
        {
            if (item.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
            {
                var value = id.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    list.Add(value);
                }
            }
        }

        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }
    /// <summary>
    /// 是不是本机或局域网上的模型服务（Ollama、LM Studio、llama.cpp 之类）。
    /// 这些服务不需要 API Key，也常把接口挂在 /v1 下面。
    /// </summary>
    public static bool IsLocalEndpoint(string? endpoint)
    {
        if (!Uri.TryCreate((endpoint ?? "").Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        var host = uri.Host.ToLowerInvariant();

        if (host is "localhost" or "127.0.0.1" or "::1" or "[::1]" || host.EndsWith(".local"))
        {
            return true;
        }

        if (host.StartsWith("192.168.") || host.StartsWith("10."))
        {
            return true;
        }

        // 172.16.0.0 ~ 172.31.255.255
        if (host.StartsWith("172."))
        {
            var parts = host.Split('.');
            if (parts.Length == 4 && int.TryParse(parts[1], out var second) && second >= 16 && second <= 31)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>把端点整理成 base：去尾斜线、去掉可能被贴进来的 /chat/completions。</summary>
    private static string NormalizeBase(string endpoint)
    {
        var trimmed = (endpoint ?? "").Trim().TrimEnd('/');
        if (trimmed.Length == 0)
        {
            trimmed = "https://api.deepseek.com";
        }

        if (trimmed.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^"/chat/completions".Length];
        }

        // 本机服务几乎都把接口放在 /v1 下面；用户常只填到端口，这里补一次
        if (IsLocalEndpoint(trimmed)
            && !trimmed.Contains("/v1", StringComparison.OrdinalIgnoreCase)
            && Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            && (uri.AbsolutePath is "" or "/"))
        {
            trimmed += "/v1";
        }

        return trimmed;
    }

    private static string SafeHost(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : url;

    public async IAsyncEnumerable<string> StreamAsync(
        ChatRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var response = await SendAsync(request, stream: true, cancellationToken);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var line = await reader.ReadLineAsync(cancellationToken);
            if (line is null)
            {
                yield break;
            }

            if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            var payload = line[5..].Trim();
            if (payload == "[DONE]")
            {
                yield break;
            }

            _lastUsage = TryReadUsage(payload) ?? _lastUsage;

            var delta = TryReadDelta(payload);
            if (!string.IsNullOrEmpty(delta))
            {
                yield return delta;
            }
        }
    }

    public async Task<string> CompleteAsync(ChatRequest request, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(request, stream: false, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(body);

        _lastUsage = ReadUsageElement(doc.RootElement) ?? Usage.Empty;

        return doc.RootElement
            .GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString() ?? "";
    }

    private async Task<HttpResponseMessage> SendAsync(
        ChatRequest request,
        bool stream,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ApiKey) && !IsLocalEndpoint(request.Endpoint))
        {
            throw new LlmException(Loc.Instance.Pick("还没填 API Key（设置里填一次就好）", "还没填 API Key（设定里填一次就好）"));
        }

        _lastUsage = Usage.Empty;

        var url = BuildUrl(request.Endpoint);
        var payload = new JsonObject
        {
            ["model"] = request.Model,
            ["stream"] = stream,
            ["temperature"] = Math.Round(request.Temperature, 3),
            ["max_tokens"] = request.MaxTokens,
            ["messages"] = new JsonArray(request.Messages
                .Select(m => (JsonNode)new JsonObject
                {
                    ["role"] = m.Role,
                    ["content"] = m.Content
                })
                .ToArray())
        };

        // 选填参数：只有不是预设值才送，避免某些端点不认得
        if (request.TopP < 1.0)
        {
            payload["top_p"] = Math.Round(request.TopP, 3);
        }

        if (request.FrequencyPenalty != 0)
        {
            payload["frequency_penalty"] = Math.Round(request.FrequencyPenalty, 2);
        }

        if (request.PresencePenalty != 0)
        {
            payload["presence_penalty"] = Math.Round(request.PresencePenalty, 2);
        }

        if (request.Stop is { Count: > 0 })
        {
            payload["stop"] = new JsonArray(request.Stop.Select(s => (JsonNode)JsonValue.Create(s)!).ToArray());
        }

        if (!string.IsNullOrWhiteSpace(request.ReasoningEffort))
        {
            payload["reasoning_effort"] = request.ReasoningEffort;
        }

        // 额外参数：最后合并，能盖掉上面任何一项
        if (!string.IsNullOrWhiteSpace(request.ExtraParams))
        {
            try
            {
                if (JsonNode.Parse(request.ExtraParams) is JsonObject extra)
                {
                    foreach (var pair in extra.ToList())
                    {
                        if (pair.Key == "messages" || pair.Key == "model")
                        {
                            continue; // 这两项不允许被覆盖
                        }

                        payload[pair.Key] = pair.Value?.DeepClone();
                    }
                }
            }
            catch (System.Text.Json.JsonException)
            {
                // 用户填的 JSON 坏了就当没填，不要拖垮整次请求
            }
        }

        if (stream)
        {
            // 要求串流最后补一包 usage，才知道这次花了多少 token
            payload["stream_options"] = new JsonObject { ["include_usage"] = true };
        }

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
        };
        if (!string.IsNullOrWhiteSpace(request.ApiKey))
        {
            httpRequest.Headers.TryAddWithoutValidation("Authorization", "Bearer " + request.ApiKey);
        }
        httpRequest.Headers.TryAddWithoutValidation("Accept", stream ? "text/event-stream" : "application/json");

        HttpResponseMessage response;
        try
        {
            response = await Http.SendAsync(
                httpRequest,
                stream ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead,
                cancellationToken);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new LlmException(Loc.Instance.Pick("连接超时，模型没有回应", "连线逾时，模型没有回应"));
        }
        catch (HttpRequestException ex)
        {
            throw new LlmException(Loc.Instance.Pick("连不上 ", "连不上 ") + new Uri(url).Host + Loc.Instance.Pick("，检查网络或端点设置", "，检查网路或端点设定"), null, ex);
        }

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(CancellationToken.None);
            var detail = Shorten(body, 200);
            response.Dispose();

            throw response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => new LlmException(Loc.Instance.Pick("API Key 无效或被撤销（401）", "API Key 无效或被撤销（401）"), response.StatusCode),
                HttpStatusCode.PaymentRequired => new LlmException(Loc.Instance.Pick("余额不足（402）", "余额不足（402）"), response.StatusCode),
                HttpStatusCode.TooManyRequests => new LlmException(Loc.Instance.Pick("请求太频繁，稍等一下（429）", "请求太频繁，稍等一下（429）"), response.StatusCode),
                HttpStatusCode.BadRequest => new LlmException(Loc.Instance.Pick("请求被拒（400）：", "请求被拒（400）：") + detail, response.StatusCode),
                HttpStatusCode.NotFound => new LlmException(Loc.Instance.Pick("端点或模型名称不对（404）：", "端点或模型名称不对（404）：") + detail, response.StatusCode),
                _ => new LlmException(string.Format(Loc.Instance.Pick("模型回应 {0}：", "模型回应 {0}："), (int)response.StatusCode) + detail, response.StatusCode)
            };
        }

        return response;
    }

    private static string BuildUrl(string endpoint)
    {
        var baseUrl = NormalizeBase(endpoint);
        return baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
            ? baseUrl
            : baseUrl + "/chat/completions";
    }

    /// <summary>最近一次请求的用量（串流时要等最后一包才拿得到）。</summary>
    private Usage _lastUsage = Usage.Empty;

    public Usage LastUsage => _lastUsage;

    private static Usage? TryReadUsage(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return ReadUsageElement(doc.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Usage? ReadUsageElement(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        int Read(string name) =>
            usage.TryGetProperty(name, out var v) && v.TryGetInt32(out var n) ? n : 0;

        var prompt = Read("prompt_tokens");
        var completion = Read("completion_tokens");
        var total = Read("total_tokens");

        // DeepSeek：prompt_cache_hit_tokens / miss；OpenAI：prompt_tokens_details.cached_tokens
        var hit = Read("prompt_cache_hit_tokens");
        var miss = Read("prompt_cache_miss_tokens");

        if (hit == 0 && usage.TryGetProperty("prompt_tokens_details", out var details) &&
            details.ValueKind == JsonValueKind.Object &&
            details.TryGetProperty("cached_tokens", out var cached) && cached.TryGetInt32(out var c))
        {
            hit = c;
            miss = Math.Max(0, prompt - c);
        }

        return new Usage(prompt, completion, total == 0 ? prompt + completion : total, hit, miss);
    }
    private static string? TryReadDelta(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
            {
                return null;
            }

            var first = choices[0];
            if (first.TryGetProperty("delta", out var delta) &&
                delta.TryGetProperty("content", out var content) &&
                content.ValueKind == JsonValueKind.String)
            {
                return content.GetString();
            }

            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Shorten(string text, int max)
    {
        var flat = text.Replace('\n', ' ').Replace('\r', ' ').Trim();
        return flat.Length <= max ? flat : flat[..max] + "…";
    }
}
