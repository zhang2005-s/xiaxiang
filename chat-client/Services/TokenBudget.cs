using AiChatClient.Data;

namespace AiChatClient.Services;

/// <summary>
/// 提示词的字符预算。
///
/// 上下文窗口按 token 算，但我们拼的是字串，所以要一个「几个字当一个 token」的换算。
/// 一开始写死 1.5，那是英文的习惯值；中文实际接近 1.0–1.2，硬编码 1.5 会低估 token，
/// 结果就是请求被模型截断或报超长。
///
/// 这里用真实的 usage.prompt_tokens 反推：每发一次请求，记下发了多少字、模型说收了多少 token，
/// 指数平滑一下。多聊几次之后这个系数就是这台机器、这个模型、这种语言下的实测值。
/// </summary>
public static class TokenBudget
{
    private const string SettingKey = "chars_per_token";

    /// <summary>没测出来之前的初始值。中文为主的提示词，1.0 比 1.5 保守。</summary>
    public const double DefaultRatio = 1.2;

    private const double MinRatio = 0.5;
    private const double MaxRatio = 3.0;

    /// <summary>平滑系数：新样本占三成，避免一次异常把系数带跑。</summary>
    private const double Alpha = 0.3;

    /// <summary>太短的提示词，固定开销会把系数带偏，不采样。</summary>
    private const int MinSampleChars = 1000;

    public static double GetRatio(Db db)
    {
        var raw = db.GetSetting(SettingKey);
        if (double.TryParse(raw, out var value) && value >= MinRatio && value <= MaxRatio)
        {
            return value;
        }

        return DefaultRatio;
    }

    /// <summary>一次请求结束后喂进来：发了多少字、实际上报了多少 prompt token。</summary>
    public static void Observe(Db db, int promptChars, int promptTokens)
    {
        // 样本门槛拉到 1000 字：短提示词里「每条消息的固定开销」占比太高——
        // 实测 25 字的话，模型报 44 token，算出来 0.57 字/token，是假的
        if (promptChars < MinSampleChars || promptTokens <= 0)
        {
            return;
        }

        var sample = Math.Clamp((double)promptChars / promptTokens, MinRatio, MaxRatio);
        var current = GetRatio(db);
        var next = current * (1 - Alpha) + sample * Alpha;

        db.SetSetting(SettingKey, next.ToString("F3"));
    }

    /// <summary>整个上下文窗口能塞多少字。</summary>
    public static int AvailableChars(int contextTokens, double ratio) =>
        Math.Max(400, (int)(contextTokens * ratio));

    /// <summary>世界书能占多少：不超过两成，且不超过原本的 1200 字。</summary>
    public static int WorldCap(int availableChars) =>
        Math.Clamp((int)(availableChars * 0.20), 200, WorldBookMatcher.DefaultCharBudget);

    /// <summary>记忆能占多少：不超过一成，且不超过原本的 600 字。</summary>
    public static int MemoryCap(int availableChars) =>
        Math.Clamp((int)(availableChars * 0.10), 150, MemoryMatcher.DefaultCharBudget);
}
