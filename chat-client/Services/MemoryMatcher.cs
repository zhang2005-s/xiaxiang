using System.Text;
using AiChatClient.Localization;
using AiChatClient.Models;

namespace AiChatClient.Services;

/// <summary>
/// 挑哪些记忆进提示词。
///
/// 规则简单，但要能预测：
///   1. 只取启用的
///   2. 挂在当前对话上的，只能在这条对话里用
///   3. 置顶的永远带上
///   4. 其余按新的在前，塞到字数上限为止
/// </summary>
public static class MemoryMatcher
{
    /// <summary>记忆段的上限（字元），大约 400 token。</summary>
    public const int DefaultCharBudget = 600;

    public static string BuildBlock(
        IReadOnlyList<MemoryItem> memories,
        string? chatId,
        int charBudget = DefaultCharBudget)
    {
        var usable = memories
            .Where(m => m.Enabled)
            .Where(m => m.ChatId is null || m.ChatId == chatId)
            .Where(m => !string.IsNullOrWhiteSpace(m.Content))
            .ToList();

        if (usable.Count == 0)
        {
            return "";
        }

        // 置顶优先，然后新的在前（GetMemories 已经是这个顺序，这里再保险一次）
        var ordered = usable
            .OrderByDescending(m => m.Pinned)
            .ThenByDescending(m => m.CreatedAt)
            .ToList();

        var sb = new StringBuilder();
        var header = Loc.Instance.Pick("【你记得的事】\n", "【你記得的事】\n");
        sb.Append(header);

        var used = header.Length;
        var count = 0;

        foreach (var memory in ordered)
        {
            var line = "- " + memory.Content.Trim() + "\n";
            if (used + line.Length > charBudget)
            {
                break;
            }

            sb.Append(line);
            used += line.Length;
            count++;
        }

        return count == 0 ? "" : sb.ToString().TrimEnd() + "\n";
    }
}
