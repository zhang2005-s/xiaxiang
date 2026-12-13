using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace AiChatClient.Services.Tts;

/// <summary>
/// 走 HTTP 的语音：OpenAI 相容的 `/audio/speech`。
///
/// 之所以留这个后端：云端能接，本地服务（GPT-SoVITS、fish-speech、各种 tts-server）大多也提供同形状的接口。
/// 程序本身不分发任何模型。
/// </summary>
public sealed class HttpTtsEngine : ITtsEngine
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    private readonly TtsAudioPlayer _player;
    private readonly string _endpoint;
    private readonly string _apiKey;
    private readonly string _model;
    private readonly string _voice;

    public HttpTtsEngine(TtsAudioPlayer player, string endpoint, string apiKey, string model, string voice)
    {
        _player = player;
        _endpoint = endpoint.Trim();
        _apiKey = apiKey;
        _model = string.IsNullOrWhiteSpace(model) ? "tts-1" : model.Trim();
        _voice = string.IsNullOrWhiteSpace(voice) ? "alloy" : voice.Trim();
    }

    public string Id => "http";

    public bool IsAvailable => Uri.TryCreate(ResolveUrl(), UriKind.Absolute, out _);

    public IReadOnlyList<string> Voices() => Array.Empty<string>();

    public async Task<bool> SpeakAsync(TtsRequest request, CancellationToken cancellationToken)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(request.Text))
        {
            return false;
        }

        try
        {
            var payload = new Dictionary<string, object>
            {
                ["model"] = _model,
                ["input"] = request.Text,
                ["voice"] = string.IsNullOrWhiteSpace(request.Voice) ? _voice : request.Voice,
                ["response_format"] = "wav"
            };

            // 有些自架服务把语速放在 speed 上，不支援也不会报错
            if (Math.Abs(request.Speed - 1.0) > 0.01)
            {
                payload["speed"] = Math.Clamp(request.Speed, 0.25, 4.0);
            }

            using var req = new HttpRequestMessage(HttpMethod.Post, ResolveUrl());
            req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            if (!string.IsNullOrWhiteSpace(_apiKey))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
            }

            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!resp.IsSuccessStatusCode)
            {
                return false;
            }

            var bytes = await resp.Content.ReadAsByteArrayAsync(cancellationToken);
            if (bytes.Length < 16)
            {
                return false;
            }

            // 服务可能回 JSON 错误而不是音频
            var type = resp.Content.Headers.ContentType?.MediaType ?? "";
            if (type.Contains("json", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return await _player.PlayAsync(bytes, GuessExtension(bytes, type));
        }
        catch
        {
            return false;
        }
    }

    public void Stop() => _player.Stop();

    /// <summary>端点可以只填到主机，也可以填到 /v1；都拼成 …/audio/speech。</summary>
    private string ResolveUrl()
    {
        if (string.IsNullOrWhiteSpace(_endpoint))
        {
            return "";
        }

        var url = _endpoint.TrimEnd('/');

        if (url.EndsWith("/audio/speech", StringComparison.OrdinalIgnoreCase))
        {
            return url;
        }

        return url + "/audio/speech";
    }

    /// <summary>看文件头判断格式：RIFF 是 wav，ID3 / 0xFF 开头是 mp3。</summary>
    private static string GuessExtension(byte[] bytes, string contentType)
    {
        if (bytes.Length >= 4 && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F')
        {
            return "wav";
        }

        if (bytes.Length >= 3 && bytes[0] == 'I' && bytes[1] == 'D' && bytes[2] == '3')
        {
            return "mp3";
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && (bytes[1] & 0xE0) == 0xE0)
        {
            return "mp3";
        }

        if (contentType.Contains("mpeg", StringComparison.OrdinalIgnoreCase))
        {
            return "mp3";
        }

        return "wav";
    }
}
