using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AiChatClient.Services;

/// <summary>
/// 探测一个模型能吃多少上下文。
///
/// 顺序：先问端点（/models 里常带 context_length），
/// 本机服务再试 Ollama 的 /api/show 和 LM Studio 的 /api/v0/models，
/// 都不行就查内置的常见模型表。全失败才由上层弹窗问人。
/// </summary>
public static class ContextWindowProbe
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };

    /// <summary>内置兜底表：模型名里出现这些片段就按这个数算。</summary>
    private static readonly (string Pattern, int Tokens)[] KnownModels =
    {
        ("claude-3-5-sonnet", 200_000),
        ("claude-3-7-sonnet", 200_000),
        ("claude-sonnet-4", 200_000),
        ("claude-opus", 200_000),
        ("claude-3-opus", 200_000),
        ("claude-3-haiku", 200_000),
        ("gpt-4.1", 1_047_576),
        ("gpt-4o", 128_000),
        ("gpt-4-turbo", 128_000),
        ("gpt-4", 8_192),
        ("gpt-3.5", 16_385),
        ("o1", 200_000),
        ("o3", 200_000),
        ("o4-mini", 200_000),
        ("deepseek-chat", 64_000),
        ("deepseek-reasoner", 64_000),
        ("deepseek-v3", 64_000),
        ("deepseek-v4", 128_000),
        ("kimi", 128_000),
        ("moonshot", 128_000),
        ("qwen-max", 32_768),
        ("qwen-plus", 131_072),
        ("qwen-turbo", 1_000_000),
        ("qwen2.5", 131_072),
        ("qwen3", 131_072),
        ("glm-4", 128_000),
        ("gemini-1.5-pro", 2_097_152),
        ("gemini-2", 1_048_576),
        ("llama-3", 131_072),
        ("llama3", 131_072),
        ("mistral", 32_768),
        ("mixtral", 32_768),
        ("gemma", 8_192),
        ("phi-3", 131_072),
        ("yi-", 200_000)
    };

    /// <summary>探测结果：多少 token，以及这个数是怎么来的。</summary>
    public sealed record ProbeResult(int Tokens, string Source);

    /// <summary>来源：接口给的、内置表猜的。</summary>
    public const string SourceInterface = "interface";

    public const string SourceBuiltin = "builtin";

    /// <summary>
    /// 探测上下文长度。探不到回 null（不是 0），让上层决定要不要问人。
    /// </summary>
    public static async Task<ProbeResult?> ProbeAsync(
        string endpoint,
        string apiKey,
        string modelId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(modelId))
        {
            return null;
        }

        var baseUrl = NormalizeBase(endpoint);

        // ① 标准的 /models：有些服务会顺手带上上限
        var fromModels = await TryModelsAsync(baseUrl, apiKey, modelId, cancellationToken);
        if (fromModels is not null)
        {
            return new ProbeResult(fromModels.Value, SourceInterface);
        }

        // ② 本机服务才继续深挖，云端这么问没意义
        if (IsLocal(baseUrl))
        {
            var fromLmStudio = await TryLmStudioAsync(baseUrl, cancellationToken);
            if (fromLmStudio is not null)
            {
                return new ProbeResult(fromLmStudio.Value, SourceInterface);
            }

            var fromOllama = await TryOllamaAsync(baseUrl, modelId, cancellationToken);
            if (fromOllama is not null)
            {
                return new ProbeResult(fromOllama.Value, SourceInterface);
            }
        }

        // ③ 内置表兜底
        var guessed = GuessByModelName(modelId);
        return guessed is null ? null : new ProbeResult(guessed.Value, SourceBuiltin);
    }

    /// <summary>按模型名猜。名字里有片段就算命中。</summary>
    public static int? GuessByModelName(string? modelId)
    {
        var name = (modelId ?? "").Trim().ToLowerInvariant();
        if (name.Length == 0)
        {
            return null;
        }

        foreach (var (pattern, tokens) in KnownModels)
        {
            if (name.Contains(pattern, StringComparison.Ordinal))
            {
                return tokens;
            }
        }

        return null;
    }

    /// <summary>问 /models，从条目里翻上下文相关的字段。</summary>
    private static async Task<int?> TryModelsAsync(
        string baseUrl,
        string apiKey,
        string modelId,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/models");
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + apiKey);
            }

            using var response = await Http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            // 先找同名的那一条，找不到就用第一条带上限的
            int? fallback = null;
            foreach (var item in data.EnumerateArray())
            {
                var tokens = ReadLimitFromEntry(item);
                if (tokens is null)
                {
                    continue;
                }

                var id = item.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                    ? idEl.GetString()
                    : null;

                if (id is not null && id.Equals(modelId, StringComparison.OrdinalIgnoreCase))
                {
                    return tokens;
                }

                fallback ??= tokens;
            }

            return fallback;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            return null;
        }
    }

    /// <summary>从一个模型条目里读上限，字段名各家不一样。</summary>
    private static int? ReadLimitFromEntry(JsonElement item)
    {
        // 常见写法：context_length / max_context_length / max_input_tokens / context_window
        foreach (var key in new[] { "context_length", "max_context_length", "max_input_tokens", "context_window", "max_model_len" })
        {
            if (TryReadInt(item, key, out var value))
            {
                return value;
            }
        }

        // 有的塞在 meta 里
        foreach (var container in new[] { "meta", "metadata", "config" })
        {
            if (!item.TryGetProperty(container, out var inner) || inner.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (var key in new[] { "context_length", "n_ctx", "max_context_length", "max_model_len" })
            {
                if (TryReadInt(inner, key, out var value))
                {
                    return value;
                }
            }
        }

        return null;
    }

    /// <summary>LM Studio：/api/v0/models 带 max_context_length。</summary>
    private static async Task<int?> TryLmStudioAsync(  string baseUrl, CancellationToken cancellationToken)
    {
        var root = RootOf(baseUrl);

        foreach (var path in new[] { "/api/v0/models", "/api/v1/models" })
        {
            try
            {
                using var response = await Http.GetAsync(root + path, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    continue;
                }

                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                using var doc = JsonDocument.Parse(body);
                if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var item in data.EnumerateArray())
                {
                    foreach (var key in new[] { "max_context_length", "loaded_context_length", "context_length" })
                    {
                        if (TryReadInt(item, key, out var value))
                        {
                            return value;
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
            {
                // 换下一个路径继续试
            }
        }

        return null;
    }

    /// <summary>Ollama：POST /api/show，从 model_info 里读。</summary>
    private static async Task<int?> TryOllamaAsync(
        string baseUrl,
        string modelId,
        CancellationToken cancellationToken)
    {
        try
        {
            var root = RootOf(baseUrl);
            var payload = JsonSerializer.Serialize(new { name = modelId });

            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var response = await Http.PostAsync(root + "/api/show", content, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(body);

            // model_info 里是 "llama.context_length" 这类带前缀的键
            if (doc.RootElement.TryGetProperty("model_info", out var info) && info.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in info.EnumerateObject())
                {
                    if (!property.Name.EndsWith("context_length", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out var value) && value > 0)
                    {
                        return value;
                    }
                }
            }

            // parameters 里可能写着 num_ctx 8192
            if (doc.RootElement.TryGetProperty("parameters", out var parameters) && parameters.ValueKind == JsonValueKind.String)
            {
                var match = Regex.Match(parameters.GetString() ?? "", @"num_ctx\s+(\d+)");
                if (match.Success && int.TryParse(match.Groups[1].Value, out var numCtx) && numCtx > 0)
                {
                    return numCtx;
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            return null;
        }

        return null;
    }

    private static bool TryReadInt(JsonElement element, string name, out int value)
    {
        value = 0;
        if (!element.TryGetProperty(name, out var property))
        {
            return false;
        }

        if (property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out var number) && number > 0)
        {
            value = number;
            return true;
        }

        if (property.ValueKind == JsonValueKind.String && int.TryParse(property.GetString(), out number) && number > 0)
        {
            value = number;
            return true;
        }

        return false;
    }

    /// <summary>把端点收成 base：去掉 /chat/completions 和末尾斜杠，本机补 /v1。</summary>
    private static string NormalizeBase(string endpoint)
    {
        var trimmed = (endpoint ?? "").Trim().TrimEnd('/');
        if (trimmed.Length == 0)
        {
            return "";
        }

        if (trimmed.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^"/chat/completions".Length];
        }

        if (IsLocal(trimmed)
            && !trimmed.Contains("/v1", StringComparison.OrdinalIgnoreCase)
            && Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            && (uri.AbsolutePath is "" or "/"))
        {
            trimmed += "/v1";
        }

        return trimmed;
    }

    /// <summary>剥掉 /v1 拿到根：Ollama 的 /api/* 不在 /v1 下面。</summary>
    private static string RootOf(string baseUrl)
    {
        var trimmed = baseUrl.TrimEnd('/');
        if (trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^"/v1".Length];
        }

        return trimmed;
    }

    /// <summary>这个端点是不是本机/局域网服务。</summary>
    public static bool IsLocalEndpoint(string url) => IsLocal(url ?? "") ;

    private static bool IsLocal(string url) =>
        url.Contains("localhost", StringComparison.OrdinalIgnoreCase)
        || url.Contains("127.0.0.1", StringComparison.Ordinal)
        || url.Contains("0.0.0.0", StringComparison.Ordinal)
        || url.Contains("::1", StringComparison.Ordinal)
        || url.Contains("192.168.", StringComparison.Ordinal)
        || url.Contains("10.0.", StringComparison.Ordinal);
}