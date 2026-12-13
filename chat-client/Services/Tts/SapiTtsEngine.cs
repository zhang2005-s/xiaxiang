using System.Speech.Synthesis;

namespace AiChatClient.Services.Tts;

/// <summary>
/// Windows 自带的语音（SAPI）。免配置、离线、不联网。
///
/// 限制：SAPI 不认 SSML 的 pitch，五段不同音高合成出来一模一样，所以这里没有音调。
/// </summary>
public sealed class SapiTtsEngine : ITtsEngine, IDisposable
{
    private readonly SpeechSynthesizer _synth = new();
    private readonly bool _ready;

    public SapiTtsEngine()
    {
        try
        {
            _synth.SetOutputToDefaultAudioDevice();
            _ready = true;
        }
        catch
        {
            _ready = false;
        }
    }

    public string Id => "sapi";

    public bool IsAvailable => _ready;

    public IReadOnlyList<string> Voices()
    {
        if (!_ready)
        {
            return Array.Empty<string>();
        }

        try
        {
            return _synth.GetInstalledVoices()
                .Where(v => v.Enabled)
                .Select(v => v.VoiceInfo.Name)
                .OfType<string>()
                .ToList();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    public Task<bool> SpeakAsync(TtsRequest request, CancellationToken cancellationToken)
    {
        if (!_ready || string.IsNullOrWhiteSpace(request.Text))
        {
            return Task.FromResult(false);
        }

        try
        {
            _synth.SpeakAsyncCancelAll();
            _synth.Rate = SpeedToRate(request.Speed);

            if (!string.IsNullOrWhiteSpace(request.Voice))
            {
                try
                {
                    _synth.SelectVoice(request.Voice);
                }
                catch
                {
                    // 存的音色不在这台机器上，用默认的
                }
            }

            _synth.SpeakAsync(request.Text);
            return Task.FromResult(true);
        }
        catch
        {
            return Task.FromResult(false);
        }
    }

    public void Stop()
    {
        try
        {
            _synth.SpeakAsyncCancelAll();
        }
        catch
        {
            // 停不下来也不影响别的
        }
    }

    /// <summary>倍率 → SAPI 的 -10~10。按 2 的幂换算，1.0 正好是 0。</summary>
    public static int SpeedToRate(double speed)
    {
        var clamped = Math.Clamp(speed, 0.5, 3.0);
        return (int)Math.Round(Math.Log(clamped, 2) * 5);
    }

    public void Dispose()
    {
        try
        {
            _synth.SpeakAsyncCancelAll();
            _synth.Dispose();
        }
        catch
        {
            // 退出时出问题不打扰用户
        }
    }
}
