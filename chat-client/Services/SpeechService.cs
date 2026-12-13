using System.Speech.Synthesis;

namespace AiChatClient.Services;

/// <summary>
/// 朗读：走 Windows 自带的语音（SAPI），不联网、不用 Key。
///
/// 一个合成器实例反复用：每次朗读前先取消上一条，所以连点几条时只念最后点的。
/// 没有装语音包或没有输出设备时会安静地失败，不影响聊天。
/// </summary>
public sealed class SpeechService : IDisposable
{
    private readonly SpeechSynthesizer _synth = new();
    private readonly bool _ready;

    public SpeechService()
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

    /// <summary>这台机器能不能出声。</summary>
    public bool IsAvailable => _ready;

    /// <summary>系统里可用的音色名字。</summary>
    public IReadOnlyList<string> Voices()
    {
        if (!_ready)
        {
            return Array.Empty<string>();
        }

        try
        {
            return _synth
                .GetInstalledVoices()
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

    /// <summary>念一段；会先掐掉正在念的。</summary>
    public bool Speak(string text, string? voiceName, double speed)
    {
        if (!_ready || string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        try
        {
            _synth.SpeakAsyncCancelAll();
            Apply(voiceName, speed);
            _synth.SpeakAsync(text);
            return true;
        }
        catch
        {
            return false;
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

    /// <summary>
    /// 语速是倍率（0.5~2.0），SAPI 要的是 -10~10。
    /// 按 2 的幂换算，1.0 正好是 0。
    /// </summary>
    public static int SpeedToRate(double speed)
    {
        var clamped = Math.Clamp(speed, 0.5, 3.0);
        return (int)Math.Round(Math.Log(clamped, 2) * 5);
    }

    private void Apply(string? voiceName, double speed)
    {
        _synth.Rate = SpeedToRate(speed);

        if (string.IsNullOrWhiteSpace(voiceName))
        {
            return;
        }

        // 存的音色可能在这台机器上不存在（换了电脑、装了别的声音包）
        try
        {
            _synth.SelectVoice(voiceName);
        }
        catch
        {
            // 保持默认音色
        }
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
