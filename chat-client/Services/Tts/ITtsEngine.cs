namespace AiChatClient.Services.Tts;

/// <summary>一次朗读请求。Pitch 只有支持的引擎会用到，其余忽略。</summary>
public record TtsRequest(string Text, string? Voice, double Speed, int Pitch)
{
    public static TtsRequest Simple(string text) => new(text, null, 1.0, 0);
}

/// <summary>
/// 朗读引擎。
///
/// 故意做成接口：内置只留 Windows 自带语音，别的一律由用户自己接——
/// 这样程序不分发任何模型，不背别人的协议。
/// </summary>
public interface ITtsEngine
{
    /// <summary>存进设定的代号：sapi / http / cli。</summary>
    string Id { get; }

    /// <summary>这台机器上能不能用（缺端点、缺命令时回 false）。</summary>
    bool IsAvailable { get; }

    /// <summary>可选音色；浏览器/命令行这类没有音色概念的可以回空。</summary>
    IReadOnlyList<string> Voices();

    /// <summary>念一段。会先掐掉正在念的。</summary>
    Task<bool> SpeakAsync(TtsRequest request, CancellationToken cancellationToken);

    void Stop();
}
