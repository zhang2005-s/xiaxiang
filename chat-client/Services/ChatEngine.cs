using System.Text.Json;
using AiChatClient.Data;
using AiChatClient.Localization;
using AiChatClient.Models;

namespace AiChatClient.Services;

/// <summary>
/// 一次对话请求的组装：从「角色 + 设定 + 历史」得到「要送出去的 messages」。
///
/// 从 MainWindow 里搬出来的第一块——这里不该知道任何 UI 的事，
/// 所以可以在没有窗口的情况下测：给定输入，检查拼出来的提示词对不对。
/// </summary>
public sealed class ChatEngine
{
    private readonly Db _db;
    private readonly LlmClient _llm;

    public ChatEngine(Db db, LlmClient llm)
    {
        _db = db;
        _llm = llm;
    }

    /// <summary>一次请求的结果。成功、取消、失败都用它表示，调用端不用再写 try/catch。</summary>
    public record ChatRun(string Text, Usage Usage, string? Error, bool Cancelled)
    {
        public bool Ok => Error is null;
    }

    /// <summary>
    /// 把组装好的 messages 送出去，边收边回调。
    ///
    /// 这里不碰任何 UI：收流时调用 onDelta 把「目前的全文」丢回去，
    /// 窗口那边拿去更新气泡就行。错误也在这里分类好，不往外抛。
    /// </summary>
    public async Task<ChatRun> RunAsync(
        GenSettings settings,
        IReadOnlyList<ChatTurn> turns,
        Action<string>? onDelta,
        CancellationToken cancellationToken)
    {
        var request = BuildRequest(settings, turns);
        var buffer = new System.Text.StringBuilder();

        // 計時用：跑完拿 completion_tokens 除以秒數就是 tok/s
        var clock = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            if (settings.Stream)
            {
                await foreach (var delta in _llm.StreamAsync(request, cancellationToken))
                {
                    buffer.Append(delta);
                    onDelta?.Invoke(buffer.ToString());
                }
            }
            else
            {
                buffer.Append(await _llm.CompleteAsync(request, cancellationToken));
                onDelta?.Invoke(buffer.ToString());
            }

            var usage = _llm.LastUsage;
            clock.Stop();
            RecordSpeed(usage, clock.Elapsed);
            ObserveUsage(turns, usage);
            return new ChatRun(buffer.ToString(), usage, null, false);
        }
        catch (OperationCanceledException)
        {
            return new ChatRun(buffer.ToString(), _llm.LastUsage, null, true);
        }
        catch (LlmException ex)
        {
            return new ChatRun(buffer.ToString(), _llm.LastUsage, ex.Message, false);
        }
        catch (Exception ex)
        {
            return new ChatRun(buffer.ToString(), _llm.LastUsage,
                Loc.Instance.T("ErrorPrefix") + ex.Message, false);
        }
    }

    /// <summary>算生成速度：completion_tokens ÷ 秒数。没有用量就记 0。</summary>
    private void RecordSpeed(Usage? usage, TimeSpan elapsed)
    {
        if (usage is null || usage.CompletionTokens <= 0 || elapsed.TotalSeconds <= 0.05)
        {
            LastTokensPerSecond = 0;
            return;
        }

        LastTokensPerSecond = usage.CompletionTokens / elapsed.TotalSeconds;
    }
    /// <summary>把回复写进资料库，回传消息 id。</summary>
    public string SaveAssistant(string chatId, string text, Usage? usage) =>
        _db.AddMessage(chatId, "assistant", text, SerializeUsage(usage));

    /// <summary>用量存成 JSON；没有用量就存空字串。格式与旧版一致，旧资料读得回来。</summary>
    public static string SerializeUsage(Usage? usage) =>
        usage is null || usage.TotalTokens <= 0 ? "" : JsonSerializer.Serialize(usage);
    /// <summary>最近一次组装用了多少系数，方便显示或写日志。</summary>
    public double LastRatio { get; private set; } = TokenBudget.DefaultRatio;

    /// <summary>同一个窗口里各段各占多少字（世界书 / 记忆），调试时有用。</summary>
    public int LastWorldChars { get; private set; }

    public int LastMemoryChars { get; private set; }

    /// <summary>上次组装时系统提示词的字数。</summary>
    public int LastSystemChars { get; private set; }

    /// <summary>
    /// 组装提示词：世界书按关键字命中、记忆按作用域挑选，两者都受预算上限约束。
    /// </summary>
    public List<ChatTurn> BuildTurns(
        CharacterRecord card,
        GenSettings settings,
        string chatId,
        IReadOnlyList<(MessageRole Role, string Text)> history)
    {
        var ctx = AssembleContext(card, settings, chatId, history);
        LastDroppedHistory = ctx.Dropped;

        return ctx.Turns;
    }

    /// <summary>
    /// 这一轮会挤掉几条历史（送出去之前才能知道的那部分）。
    /// 用来判断「有没有内容会在被挤出上下文之前还没进记忆」。
    /// </summary>
    public int CountDropped(
        CharacterRecord card,
        GenSettings settings,
        string chatId,
        IReadOnlyList<(MessageRole Role, string Text)> history)
    {
        return AssembleContext(card, settings, chatId, history).Dropped;
    }

    /// <summary>最近一次组装被挤出窗口的历史条数。</summary>
    public int LastDroppedHistory { get; private set; }

    /// <summary>最近一次请求的生成速度（tokens / 秒）；没有用量时是 0。</summary>
    public double LastTokensPerSecond { get; private set; }

    private sealed record Assembled(
        List<ChatTurn> Turns,
        int Dropped);

    /// <summary>世界书、记忆、预算切分都在这里，BuildTurns 和 CountDropped 共用。</summary>
    private Assembled AssembleContext(
        CharacterRecord card,
        GenSettings settings,
        string chatId,
        IReadOnlyList<(MessageRole Role, string Text)> history)
    {
        var ratio = TokenBudget.GetRatio(_db);
        var available = TokenBudget.AvailableChars(settings.ContextLength, ratio);
        var worldCap = TokenBudget.WorldCap(available);
        var memoryCap = TokenBudget.MemoryCap(available);

        var recentTexts = history.Select(h => h.Text).ToList();
        var world = WorldBookMatcher.BuildBlocks(
            _db.GetActiveWorldEntries(card.Id), recentTexts, worldCap);
        var memoryBlock = MemoryMatcher.BuildBlock(
            _db.GetMemories(card.Id), chatId, memoryCap, recentTexts);

        LastRatio = ratio;
        LastWorldChars = world.TotalChars;
        LastMemoryChars = memoryBlock.Length;

        // 和真正组装用的是同一份系统提示词，所以「挤出几条」算得准
        var system = PromptBuilder.ComposeSystem(
            card, settings, world.System, world.Character, memoryBlock);

        // 给「上下文明细」用：系统提示词自己多少字
        LastSystemChars = system.Length;

        var start = PromptBuilder.PickStartIndex(system, history, settings.ContextLength, ratio);

        var turns = PromptBuilder.Build(
            card, settings, history, settings.ContextLength,
            worldSystem: world.System,
            worldCharacter: world.Character,
            worldChat: world.Chat,
            memory: memoryBlock,
            charsPerToken: ratio);

        return new Assembled(turns, start);
    }

    /// <summary>把组装好的 messages 包成一次请求。</summary>
    public static ChatRequest BuildRequest(GenSettings settings, IReadOnlyList<ChatTurn> turns)
    {
        var stopWords = settings.StopWords
            .Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToList();

        return new ChatRequest(
            settings.Endpoint,
            settings.ApiKey,
            settings.ModelId,
            turns,
            settings.Temperature,
            settings.MaxReplyTokens,
            settings.Stream,
            settings.TopP,
            settings.FrequencyPenalty,
            settings.PresencePenalty,
            stopWords,
            ReasoningLevels.ToEffort(settings.ReasoningLevel),
            settings.ExtraParams);
    }

    /// <summary>用这次的真实用量校准「几个字一个 token」，下次预算就更准。</summary>
    public void ObserveUsage(IReadOnlyList<ChatTurn> turns, Usage? usage)
    {
        if (usage is null)
        {
            return;
        }

        TokenBudget.Observe(_db, turns.Sum(t => t.Content.Length), usage.PromptTokens);
    }
}
