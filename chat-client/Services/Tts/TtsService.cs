using AiChatClient.Data;

namespace AiChatClient.Services.Tts;

/// <summary>
/// 朗读的门面：按设定挑一个引擎，其余代码只认这个。
///
/// 换成别的引擎时，窗口那边一行都不用改。
/// </summary>
public sealed class TtsService : IDisposable
{
    public const string EngineSapi = "sapi";
    public const string EngineHttp = "http";
    public const string EngineCli = "cli";

    private readonly Db _db;
    private readonly TtsAudioPlayer _player = new();
    private ITtsEngine? _engine;
    private string _engineKey = "";

    public TtsService(Db db)
    {
        _db = db;
    }

    /// <summary>设定变了就丢掉旧的引擎，下次说话时重建。</summary>
    public void Invalidate() => _engine = null;

    public string CurrentEngineId => Normalize(_db.GetSetting("tts_engine"));

    public double Speed =>
        double.TryParse(_db.GetSetting("tts_rate"), out var rate) ? Math.Clamp(rate, 0.5, 2.0) : 1.0;

    /// <summary>目前的引擎能不能用（端点没填、命令为空时回 false）。</summary>
    public bool IsAvailable => GetEngine()?.IsAvailable == true;

    public IReadOnlyList<string> Voices() => GetEngine()?.Voices() ?? Array.Empty<string>();

    /// <summary>念一段。auto = true 表示这是自动朗读（给以后留的钩子，现在两者一样）。</summary>
    public Task<bool> SpeakAsync(string text, string? voice, bool auto = false)
    {
        _ = auto;
        var engine = GetEngine();
        if (engine is null || !engine.IsAvailable)
        {
            return Task.FromResult(false);
        }

        var pitch = int.TryParse(_db.GetSetting("tts_pitch"), out var p) ? Math.Clamp(p, -50, 50) : 0;
        return engine.SpeakAsync(new TtsRequest(text, ResolveVoice(voice), Speed, pitch), CancellationToken.None);
    }

    public void Stop() => GetEngine()?.Stop();

    /// <summary>SAPI 用存下来的音色名；HTTP 用自己那个 voice 栏位。</summary>
    private string? ResolveVoice(string? voice)
    {
        if (!string.IsNullOrWhiteSpace(voice))
        {
            return voice;
        }

        var saved = _db.GetSetting("tts_voice");
        return string.IsNullOrWhiteSpace(saved) ? null : saved;
    }

    private ITtsEngine? GetEngine()
    {
        var id = CurrentEngineId;

        // 同一种引擎但参数可能改过，用一个简单的指纹判断要不要重建
        var fingerprint = id + "|" + _db.GetSetting("tts_http_endpoint") + "|"
            + _db.GetSetting("tts_http_model") + "|" + _db.GetSetting("tts_cli_command");

        if (_engine is not null && _engineKey == fingerprint)
        {
            return _engine;
        }

        _engineKey = fingerprint;

        _engine = id switch
        {
            EngineHttp => new HttpTtsEngine(
                _player,
                _db.GetSetting("tts_http_endpoint") ?? "",
                _db.GetSecret("tts_http_key") ?? "",
                _db.GetSetting("tts_http_model") ?? "",
                _db.GetSetting("tts_http_voice") ?? ""),
            EngineCli => new CliTtsEngine(_player, _db.GetSetting("tts_cli_command") ?? ""),
            _ => new SapiTtsEngine()
        };

        return _engine;
    }

    private static string Normalize(string? value) => value switch
    {
        EngineHttp => EngineHttp,
        EngineCli => EngineCli,
        _ => EngineSapi
    };

    public void Dispose()
    {
        (_engine as IDisposable)?.Dispose();
        _player.Dispose();
    }
}
