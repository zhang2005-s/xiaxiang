using AiChatClient.Data;
using AiChatClient.Models;

namespace AiChatClient.Services;

/// <summary>
/// 记忆整理的「怎么配、什么时候跑」。
///
/// ChatEngine 管一次对话请求，这里管一次记忆整理：
/// 用哪个模型、要不要双脑、把哪些世界书喂给模型、什么时候该自动跑。
/// 窗口只负责确认框和提示文字，不再读 memory_* 设置。
/// </summary>
public sealed class MemoryRunner
{
    private readonly Db _db;

    public MemoryRunner(Db db)
    {
        _db = db;
    }

    /// <summary>自动整理攒够这么多条就触发一次。</summary>
    public const int DefaultInterval = 10;

    /// <summary>记忆整理的推理档位取这个值时，跟随主对话。</summary>
    public const string MemoryFollowsMain = "follow";

    public bool DualBrainEnabled => _db.GetSetting("memory_model_enabled") == "1";

    public bool AutoEnabled => _db.GetSetting("memory_auto") == "1";

    public int Interval => int.TryParse(_db.GetSetting("memory_interval"), out var v) && v > 0
        ? v
        : DefaultInterval;

    /// <summary>主对话的模型。</summary>
    /// <summary>
    /// 主对话用的模型。推理档位沿用主对话的设置——
    /// 用户在输入框下面选了什么，整理就用什么。
    /// </summary>
    public static MemoryModel MainModel(GenSettings settings) =>
        new(settings.Endpoint, settings.ApiKey, settings.ModelId,
            ReasoningLevels.ToEffort(settings.ReasoningLevel),
            settings.ExtraParams);

    /// <summary>
    /// 抽取用哪个模型：勾了双脑就用单独配置的，端点与 Key 留空则沿用主对话。
    /// 这样「主对话走云端、副脑走本地 Ollama」只需要改这两格。
    /// </summary>
    public MemoryModel ExtractModel(GenSettings settings)
    {
        if (!DualBrainEnabled)
        {
            return MainModel(settings);
        }

        var model = (_db.GetSetting("memory_model_id") ?? "").Trim();
        if (model.Length == 0)
        {
            return MainModel(settings);
        }

        var endpoint = (_db.GetSetting("memory_model_endpoint") ?? "").Trim();
        var key = _db.GetSecret("memory_model_key");

        // 副脑可以单独指定推理档位；留空或选「跟随主对话」就沿用主对话的
        var raw = (_db.GetSetting("memory_reasoning_level") ?? "").Trim();
        var followsMain = raw.Length == 0 || raw == MemoryFollowsMain;

        var effort = followsMain
            ? ReasoningLevels.ToEffort(settings.ReasoningLevel)
            : ReasoningLevels.ToEffort(ReasoningLevels.Normalize(raw));

        return new MemoryModel(
            endpoint.Length > 0 ? endpoint : settings.Endpoint,
            key.Length > 0 ? key : settings.ApiKey,
            model,
            effort,
            settings.ExtraParams);
    }

    /// <summary>
    /// 这个角色绑定的世界书（只取启用的），整理时喂给模型，
    /// 让它别再抽出「这个世界已经有设定」的东西。
    /// </summary>
    public string BuildKnownWorld(CharacterRecord card)
    {
        var sb = new System.Text.StringBuilder();

        foreach (var bookId in _db.GetBoundWorldBooks(card.Id))
        {
            foreach (var entry in _db.GetWorldEntries(bookId))
            {
                if (!entry.Enabled || string.IsNullOrWhiteSpace(entry.Content))
                {
                    continue;
                }

                var line = "- " + entry.Content.Trim() + "\n";
                if (sb.Length + line.Length > MemoryService.KnownWorldCharBudget)
                {
                    return sb.ToString().TrimEnd();
                }

                sb.Append(line);
            }
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>攒够条数了吗（自动整理用）。</summary>
    public bool ShouldAutoCompose(string chatId, int messageCount)
    {
        if (!AutoEnabled)
        {
            return false;
        }

        return messageCount - _db.GetMemoryMark(chatId) >= Interval;
    }

    public void MarkComposed(string chatId, int messageCount, string? lastMessageId = null)
    {
        _db.SetMemoryMark(chatId, messageCount);

        if (!string.IsNullOrWhiteSpace(lastMessageId))
        {
            _db.SetMemoryMarkId(chatId, lastMessageId);
        }
    }

    /// <summary>
    /// 增量整理：从「上次整理到的位置」往后算，只把新的那段送出去。
    /// 回看两条，免得一句话刚好被切在边界上。
    /// 找不到标记（消息被删）就从 0 开始，宁可多整理一次也不要漏。
    /// </summary>
    public int ResolveStartIndex(string chatId, IReadOnlyList<(string Id, MessageRole Role, string Text)> messages)
    {
        if (messages.Count == 0)
        {
            return 0;
        }

        var markId = _db.GetMemoryMarkId(chatId);
        int next;

        if (!string.IsNullOrWhiteSpace(markId))
        {
            var found = -1;
            for (var i = 0; i < messages.Count; i++)
            {
                if (messages[i].Id == markId)
                {
                    found = i;
                    break;
                }
            }

            next = found >= 0 ? found + 1 : 0;
        }
        else
        {
            next = Math.Clamp(_db.GetMemoryMark(chatId), 0, messages.Count);
        }

        return Math.Max(0, next - OverlapMessages);
    }

    /// <summary>回看几条：一句话可能跨在边界上。</summary>
    public const int OverlapMessages = 2;

    /// <summary>
    /// 跑一次整理。dual = true 走「副脑抽取 → 前脑审核」，否则单阶段。
    /// </summary>
    public Task<MemoryComposer.Result> RunAsync(
        LlmClient llm,
        CharacterRecord card,
        string chatId,
        string userName,
        IReadOnlyList<(MessageRole Role, string Text)> history,
        GenSettings settings,
        string? sourceMessageId,
        bool dual,
        CancellationToken cancellationToken)
    {
        var knownWorld = BuildKnownWorld(card);
        var extract = ExtractModel(settings);

        return dual
            ? MemoryComposer.ComposeTwoStageAsync(
                _db, llm, card, chatId, userName, history, knownWorld, sourceMessageId,
                extract, MainModel(settings), cancellationToken)
            : MemoryComposer.ComposeAsync(
                _db, llm, card, chatId, userName, history, knownWorld, sourceMessageId,
                extract, cancellationToken);
    }
}
