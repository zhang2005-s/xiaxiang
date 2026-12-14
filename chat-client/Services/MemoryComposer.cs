using System.IO;
using System.Text;
using AiChatClient.Data;
using AiChatClient.Localization;
using AiChatClient.Models;

namespace AiChatClient.Services;

/// <summary>抽记忆要用的模型。双脑就是把它指向另一个（更便宜的）模型。</summary>
public record MemoryModel(string Endpoint, string ApiKey, string ModelId, string? ReasoningEffort = null, string? ExtraParams = null)
{
    public bool IsUsable => !string.IsNullOrWhiteSpace(Endpoint) && !string.IsNullOrWhiteSpace(ModelId);
}

/// <summary>
/// 记忆抽取：组提示词 → 调模型 → 解析 → 去重 → 落库。
///
/// 从 MainWindow 搬出来，一是为了能单独测，二是为了双脑——
/// 只要换一个 MemoryModel 就能让抽取走别的模型，窗口那边不用改。
/// </summary>
public static class MemoryComposer
{
    public record Result(
        int Added,
        int Skipped,
        int Extracted,
        string Raw,
        Usage Usage,
        string? Error,
        string ModelId,
        string Prompt)
    {
        /// <summary>审核没有有效输出，直接采用了抽取结果。</summary>
        public bool ReviewFallback { get; init; }
    }

    /// <summary>
    /// <summary>
    /// 有些推理模型把 token 花在思考上，正文只回一两个字节（实测 GLM-5.3 回过「用户」）。
    /// 这种回覆明显不完整，重试通常就好。
    /// </summary>
    private static async Task<string> CompleteOrRetryAsync(
        LlmClient llm, ChatRequest request, CancellationToken cancellationToken)
    {
        var text = await llm.CompleteAsync(request, cancellationToken);

        // 正文过短多半是「推理把额度吃光了」，重试时把上限翻倍，不是原样再问一次
        var budget = request.MaxTokens;

        for (var attempt = 0; attempt < 2 && text.Trim().Length < 10; attempt++)
        {
            await Task.Delay(400, cancellationToken);
            budget = Math.Min(budget * 2, 4000);
            text = await llm.CompleteAsync(request with { MaxTokens = budget }, cancellationToken);
        }

        return text;
    }

    /// <summary>超过这么多条就分批抽，不然一次塞不下、模型只挑几条。</summary>
    public const int ChunkThreshold = 20;

    /// <summary>每批多少条。</summary>
    public const int ChunkSize = 16;

    /// <summary>相邻批重叠几条，免得事实刚好被切在缝里。</summary>
    public const int ChunkOverlap = 2;

    private static List<List<(MessageRole Role, string Text)>> SplitHistory(
        IReadOnlyList<(MessageRole Role, string Text)> history)
    {
        var usable = history.Where(h => h.Role != MessageRole.System).ToList();
        var chunks = new List<List<(MessageRole, string)>>();

        if (usable.Count <= ChunkThreshold)
        {
            chunks.Add(usable);
            return chunks;
        }

        for (var start = 0; start < usable.Count; start += ChunkSize - ChunkOverlap)
        {
            var slice = usable.Skip(start).Take(ChunkSize).ToList();
            if (slice.Count == 0)
            {
                break;
            }

            chunks.Add(slice);

            if (start + ChunkSize >= usable.Count)
            {
                break;
            }
        }

        return chunks;
    }

    /// <summary>多批结果合并：按内容去重，超上限就截断。</summary>
    /// <summary>
    /// 多批结果合并。除了完全相同，还要挡住「换个说法说同一件事」——
    /// 分批抽取之后，不同批很容易各抽一条「用户妹妹结婚」。
    /// </summary>
    private static List<string> MergeCandidates(IEnumerable<string> items, int limit)
    {
        var list = new List<string>();
        var keys = new List<string>();

        foreach (var item in items)
        {
            var key = MemoryExchange.DedupeKey(item);
            if (key.Length == 0)
            {
                continue;
            }

            if (keys.Any(k => k == key || TooSimilar(k, key)))
            {
                continue;
            }

            list.Add(item);
            keys.Add(key);

            if (list.Count >= limit)
            {
                break;
            }
        }

        return list;
    }

    /// <summary>
    /// 比较前先把「用户」「的」「了」这类填充词去掉：
    /// 「用户养了一只三花猫，叫年糕，总抓书页」和「…常抓用户的书页」
    /// 原样比只有五成几相似，去掉填充词就有八成。
    /// </summary>
    private static string NormalizeForCompare(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s)
        {
            if (char.IsWhiteSpace(ch) || char.IsPunctuation(ch) || ch == '，' || ch == '。')
            {
                continue;
            }

            sb.Append(ch);
        }

        var text = sb.ToString();
        foreach (var filler in new[] { "用户", "的", "了", "在", "是" })
        {
            text = text.Replace(filler, "");
        }

        return text;
    }

    /// <summary>
    /// 两条记忆是不是在说同一件事：一条包含另一条，或者字重叠超过七成半。
    /// 阈值刻意偏高——宁可留下两条相似，也不要把「怕打雷」和「怕黑」合掉。
    /// </summary>
    private static bool TooSimilar(string a, string b)
    {
        var left = NormalizeForCompare(a);
        var right = NormalizeForCompare(b);

        var min = Math.Min(left.Length, right.Length);
        if (min < 6)
        {
            return false;
        }

        if (left.Contains(right, StringComparison.Ordinal) || right.Contains(left, StringComparison.Ordinal))
        {
            return true;
        }

        return Jaccard(left, right) >= 0.75;
    }

    /// <summary>二元组 Jaccard 相似度。</summary>
    private static double Jaccard(string a, string b)
    {
        static HashSet<string> Bigrams(string s)
        {
            var set = new HashSet<string>();
            for (var i = 0; i < s.Length - 1; i++)
            {
                set.Add(s.Substring(i, 2));
            }

            return set;
        }

        var left = Bigrams(a);
        var right = Bigrams(b);

        if (left.Count == 0 || right.Count == 0)
        {
            return 0;
        }

        var inter = left.Intersect(right).Count();
        var union = left.Union(right).Count();
        return union == 0 ? 0 : (double)inter / union;
    }

    /// <summary>
    /// 抽到 0 条时把原始输出记下来。这种情况光看结果没法查——
    /// 解析器没问题，问题在模型那一次到底回了什么。
    /// </summary>
    private static void LogRaw(Db db, string tag, string model, string raw)
    {
        try
        {
            var dir = Path.Combine(db.DataDirectory, "logs");
            Directory.CreateDirectory(dir);

            var file = Path.Combine(dir, $"memory-{DateTime.Now:yyyyMMdd}.log");
            var entry = $"""
                ===== {DateTime.Now:HH:mm:ss} {tag} · {model} =====
                {raw}
                """;

            File.AppendAllText(file, entry + Environment.NewLine + Environment.NewLine);
        }
        catch (IOException)
        {
            // 记不下来就算了，不能因为日志把整理搞失败
        }
    }

    /// <summary>一次抽取调用的 token 上限。推理模型会先花掉一部分在思考上，别给太小。</summary>
    private const int ExtractMaxTokens = 1600;

    /// <summary>抽事实要稳，温度压低。</summary>
    private const double ExtractTemperature = 0.2;

    /// <summary>
    /// 分批抽取：长对话切块，每块各问一次，结果先堆起来（去重在后面统一做）。
    /// 单阶段和两段式的第一段都用它，差别只在提示词与模型。
    /// </summary>
    private static async Task<(List<string> Items, string LastRaw, string? Error)> ExtractAsync(
        LlmClient llm,
        CharacterRecord card,
        string userName,
        IReadOnlyList<(MessageRole Role, string Text)> history,
        string systemPrompt,
        MemoryModel model,
        CancellationToken cancellationToken)
    {
        var collected = new List<string>();
        var lastRaw = "";

        foreach (var chunk in SplitHistory(history))
        {
            var transcript = MemoryService.BuildTranscript(
                chunk.Select(h => (Role: h.Role.ToString(), Content: h.Text)).ToList(),
                card.Name, userName);

            var request = new ChatRequest(
                model.Endpoint,
                model.ApiKey,
                model.ModelId,
                new List<ChatTurn>
                {
                    new("system", systemPrompt),
                    new("user", transcript)
                },
                Temperature: ExtractTemperature,
                MaxTokens: ExtractMaxTokens,
                Stream: false,
                ReasoningEffort: model.ReasoningEffort,
                ExtraParams: model.ExtraParams);

            try
            {
                lastRaw = await CompleteOrRetryAsync(llm, request, cancellationToken);
            }
            catch (Exception ex)
            {
                return (collected, lastRaw, ex.Message);
            }

            collected.AddRange(MemoryService.Parse(lastRaw));
        }

        return (collected, lastRaw, null);
    }

    /// <summary>入库：文本完全相同就算重复，返回新增与跳过数。</summary>
    private static (int Added, int Skipped) SaveNew(
        Db db,
        CharacterRecord card,
        IEnumerable<string> items,
        string? sourceMessageId)
    {
        // 既有记忆用「列表」而不是哈希集合：除了完全相同，还要挡住换了说法的同一条。
        // 否则同一段对话整理两次，库里会出现「用户不擅长跟人打交道」和
        // 「用户不太擅长跟人打交道」两条。
        var existing = db.GetMemories(card.Id)
            .Select(m => m.Content.Trim())
            .ToList();

        var added = 0;
        var skipped = 0;

        foreach (var text in items)
        {
            if (existing.Any(e => e == text || TooSimilar(e, text)))
            {
                skipped++;
                continue;
            }

            db.SaveMemory(new MemoryItem("", card.Id, null, text, false, true,
                Loc.Instance.Pick("整理", "整理"), 0, 0, sourceMessageId));
            existing.Add(text);
            added++;
        }

        return (added, skipped);
    }

    /// <summary>两段式要报「总花了多少」，所以两段用量相加。</summary>
    private static Usage Add(Usage a, Usage b) => new(
        a.PromptTokens + b.PromptTokens,
        a.CompletionTokens + b.CompletionTokens,
        a.TotalTokens + b.TotalTokens,
        a.CacheHit + b.CacheHit,
        a.CacheMiss + b.CacheMiss);

    /// <summary>
    /// 两段式：副脑抽取（不带记忆、不带人格）→ 前脑审核（认识角色与用户）。
    ///
    /// 这是「双脑」真正的样子：副脑只负责捞事实，判断值不值得记是前脑的事。
    /// 代价是一次整理要花两次调用。
    /// </summary>
    public static async Task<Result> ComposeTwoStageAsync(
        Db db,
        LlmClient llm,
        CharacterRecord card,
        string chatId,
        string userName,
        IReadOnlyList<(MessageRole Role, string Text)> history,
        string knownWorld,
        string? sourceMessageId,
        MemoryModel extractModel,
        MemoryModel reviewModel,
        CancellationToken cancellationToken = default)
    {
        var userNameSafe = string.IsNullOrWhiteSpace(userName) ? "你" : userName;

        var transcript = MemoryService.BuildTranscript(
            history.Where(h => h.Role != MessageRole.System)
                   .Select(h => (Role: h.Role.ToString(), Content: h.Text))
                   .ToList(),
            card.Name, userNameSafe);

        // ── 第一段：副脑抽取 ──
        var extract = await ExtractAsync(
            llm, card, userNameSafe, history,
            MemoryService.BuildExtractPrompt(knownWorld), extractModel, cancellationToken);

        if (extract.Error is not null)
        {
            return new Result(0, 0, 0, "", llm.LastUsage, extract.Error, extractModel.ModelId, "");
        }

        var extractUsage = llm.LastUsage;
        var candidates = MergeCandidates(extract.Items, MemoryService.MaxItems);

        if (candidates.Count == 0)
        {
            LogRaw(db, "extract-empty", extractModel.ModelId, extract.LastRaw);
            return new Result(0, 0, 0, extract.LastRaw, extractUsage, null, extractModel.ModelId, "");
        }

        // ── 第二段：前脑审核 ──
        var reviewPrompt = MemoryService.BuildReviewPrompt(candidates);
        var reviewRequest = new ChatRequest(
            reviewModel.Endpoint,
            reviewModel.ApiKey,
            reviewModel.ModelId,
            new List<ChatTurn>
            {
                new("system", reviewPrompt),
                new("user", transcript)
            },
            Temperature: 0.1,
            MaxTokens: 2000,
            Stream: false);

        string rawReview;
        Usage reviewUsage;
        try
        {
            rawReview = await CompleteOrRetryAsync(llm, reviewRequest, cancellationToken);
            reviewUsage = llm.LastUsage;
        }
        catch (Exception ex)
        {
            // 审核挂了但抽取成功：不冒险入库，回报错误让用户决定
            return new Result(0, 0, candidates.Count, extract.LastRaw, extractUsage,
                ex.Message, reviewModel.ModelId, reviewPrompt);
        }

        var kept = MemoryService.ParseReview(rawReview);
        var fellBack = false;

        // 审核模型没吐出可解析的结果（返回空字符串、或格式跑偏）：
        // 不能因此把整批候选丢掉——抽取那次调用已经花过钱了，
        // 而且「审核失效」和「全部不合格」是两件事。
        if (kept.Count == 0 && candidates.Count > 0)
        {
            LogRaw(db, "review-fallback", reviewModel.ModelId, rawReview);
            kept = candidates.ToList();
            fellBack = true;
        }

        var (added, skipped) = SaveNew(db, card, kept, sourceMessageId);

        return new Result(added, skipped, candidates.Count, extract.LastRaw,
            Add(extractUsage, reviewUsage), null, reviewModel.ModelId, reviewPrompt)
        {
            ReviewFallback = fellBack
        };
    }

    /// <summary>
    /// 单阶段：一个模型，既抽又判。召回比两段式高，但杂讯也多。
    /// 手动整理走这条（要的是「别漏」，不是「别脏」）。
    /// </summary>
    public static async Task<Result> ComposeAsync(
        Db db,
        LlmClient llm,
        CharacterRecord card,
        string chatId,
        string userName,
        IReadOnlyList<(MessageRole Role, string Text)> history,
        string knownWorld,
        string? sourceMessageId,
        MemoryModel model,
        CancellationToken cancellationToken = default)
    {
        var userNameSafe = string.IsNullOrWhiteSpace(userName) ? "你" : userName;
        var prompt = MemoryService.BuildPrompt(card.Name, userNameSafe, knownWorld);

        var extract = await ExtractAsync(
            llm, card, userNameSafe, history, prompt, model, cancellationToken);

        if (extract.Error is not null)
        {
            return new Result(0, 0, 0, "", llm.LastUsage, extract.Error, model.ModelId, prompt);
        }

        var usage = llm.LastUsage;
        var items = MergeCandidates(extract.Items, MemoryService.MaxItems);

        if (items.Count == 0)
        {
            LogRaw(db, "compose-empty", model.ModelId, extract.LastRaw);
            return new Result(0, 0, 0, extract.LastRaw, usage, null, model.ModelId, prompt);
        }

        var (added, skipped) = SaveNew(db, card, items, sourceMessageId);

        return new Result(added, skipped, items.Count, extract.LastRaw,
            usage, null, model.ModelId, prompt);
    }
}
