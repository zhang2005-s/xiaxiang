using System.Text;
using AiChatClient.Localization;
using AiChatClient.Models;

namespace AiChatClient.Services;

/// <summary>
/// 挑哪些记忆进提示词。
///
/// 顺序是：
///   1. 只取启用的
///   2. 挂在当前对话上的，只能在这条对话里用
///   3. 置顶的排最前
///   4. 最近消息里提过的排在前面（字面命中，不需要模型）
///   5. 其余按新的在前
/// 装满字数上限就停。
/// </summary>
public static class MemoryMatcher
{
    /// <summary>记忆段的上限（字元），大约 400 token。</summary>
    public const int DefaultCharBudget = 600;

    /// <summary>只看最近这几条消息有没有提到过某条记忆。</summary>
    private const int RecentWindow = 8;

    /// <summary>共用词达到这个数量，就算「最近聊到过」。</summary>
    private const int HitMinimum = 1;

    /// <summary>
    /// 按预算挑出这轮真正会带上的记忆。
    /// 界面要显示「共几条 / 实际带几条」，所以和 BuildBlock 共用同一份判断。
    /// </summary>
    public static List<MemoryItem> Pick(
        IReadOnlyList<MemoryItem> memories,
        string? chatId,
        int charBudget = DefaultCharBudget,
        IReadOnlyList<string>? recentTexts = null)
    {
        var usable = memories
            .Where(m => m.Enabled)
            .Where(m => m.ChatId is null || m.ChatId == chatId)
            .Where(m => !string.IsNullOrWhiteSpace(m.Content))
            .ToList();

        if (usable.Count == 0)
        {
            return new List<MemoryItem>();
        }

        var recent = BuildRecentSet(recentTexts);

        // 出现在很多条记忆里的词（「用户」「今天」）没有区分度，
        // 拿它们当命中依据等于随机排序，所以先算出「稀有词」的界限
        var rareLimit = Math.Max(2, (int)(usable.Count * 0.3));
        var docFreq = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var memory in usable)
        {
            foreach (var gram in Bigrams(memory.Content))
            {
                docFreq[gram] = docFreq.TryGetValue(gram, out var n) ? n + 1 : 1;
            }
        }

        // 置顶优先，其次「最近聊到过」，最后按时间新旧
        var ordered = usable
            .Select(m => new { Memory = m, Hit = recent.Count == 0 ? 0 : HitCount(m.Content, recent, docFreq, rareLimit) })
            .OrderByDescending(x => x.Memory.Pinned)
            .ThenByDescending(x => x.Hit)
            .ThenByDescending(x => x.Memory.CreatedAt)
            .Select(x => x.Memory)
            .ToList();

        // 扣掉表头占的字数，跟 BuildBlock 保持一致
        var used = Loc.Instance.Pick("【你记得的事】\n", "【你記得的事】\n").Length;
        var picked = new List<MemoryItem>();

        foreach (var memory in ordered)
        {
            var line = "- " + memory.Content.Trim() + "\n";
            if (used + line.Length > charBudget)
            {
                // 太长就跳过，不 break：后面的短句还有机会塞进来
                continue;
            }

            picked.Add(memory);
            used += line.Length;
        }

        return picked;
    }

    public static string BuildBlock(
        IReadOnlyList<MemoryItem> memories,
        string? chatId,
        int charBudget = DefaultCharBudget,
        IReadOnlyList<string>? recentTexts = null)
    {
        var picked = Pick(memories, chatId, charBudget, recentTexts);
        if (picked.Count == 0)
        {
            return "";
        }

        var sb = new StringBuilder();
        sb.Append(Loc.Instance.Pick("【你记得的事】\n", "【你記得的事】\n"));

        foreach (var memory in picked)
        {
            sb.Append("- ").Append(memory.Content.Trim()).Append('\n');
        }

        return sb.ToString().TrimEnd() + "\n";
    }

    /// <summary>
    /// 把最近几条消息拆成二字词集合。
    /// 中文没有空格，用二元组是最省事又不依赖分词器的做法。
    /// </summary>
    private static HashSet<string> BuildRecentSet(IReadOnlyList<string>? recentTexts)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (recentTexts is null || recentTexts.Count == 0)
        {
            return set;
        }

        var start = Math.Max(0, recentTexts.Count - RecentWindow);
        for (var i = start; i < recentTexts.Count; i++)
        {
            foreach (var gram in Bigrams(recentTexts[i]))
            {
                set.Add(gram);
            }
        }

        return set;
    }

    /// <summary>
    /// 这条记忆和最近消息共用了几个「稀有」二字词。
    /// 太常见的词（一半以上的记忆里都有）不计分，否则等于乱排。
    /// </summary>
    private static int HitCount(
        string content,
        HashSet<string> recent,
        IReadOnlyDictionary<string, int> docFreq,
        int rareLimit)
    {
        var hits = 0;
        foreach (var gram in Bigrams(content))
        {
            if (!recent.Contains(gram))
            {
                continue;
            }

            // 稀有词命中一次就算数；常见词要点够数量才认
            docFreq.TryGetValue(gram, out var freq);
            if (freq <= rareLimit)
            {
                return HitMinimum;
            }

            hits++;
        }

        return hits >= 3 ? hits : 0;
    }

    /// <summary>
    /// 取二字词：只保留中日韩文字、字母和数字，
    /// 标点与空白先当分隔符，避免「，我」这种组合混进来。
    /// </summary>
    private static IEnumerable<string> Bigrams(string text)
    {
        var run = new StringBuilder();

        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch))
            {
                run.Append(char.ToLowerInvariant(ch));
                continue;
            }

            foreach (var gram in Flush(run))
            {
                yield return gram;
            }
        }

        foreach (var gram in Flush(run))
        {
            yield return gram;
        }
    }

    private static IEnumerable<string> Flush(StringBuilder run)
    {
        var s = run.ToString();
        run.Clear();

        for (var i = 0; i + 1 < s.Length; i++)
        {
            yield return s.Substring(i, 2);
        }
    }
}
