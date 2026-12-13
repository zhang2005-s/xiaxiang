using System.Text;
using AiChatClient.Localization;
using AiChatClient.Models;

namespace AiChatClient.Services;

/// <summary>世界书命中后被拆成三段，分别插到提示词的不同位置。</summary>
public record WorldBlocks(string System, string Character, string Chat)
{
    public static WorldBlocks Empty { get; } = new("", "", "");

    public int TotalChars => System.Length + Character.Length + Chat.Length;
}

/// <summary>
/// 世界书注入：关键字命中才塞进提示词，always 条目无条件塞。
/// 只扫最近几条消息，避免老消息一直把条目勾起来。
///
/// 命中之后按 Entry.Position 分三段（系统级 / 角色级 / 对话级），
/// 三段共用同一个字数上限，按 0 → 1 → 2 的顺序先到先得。
/// </summary>
public static class WorldBookMatcher
{
    /// <summary>默认上限（字元）。大约 800 token，之后可以做成设定。</summary>
    public const int DefaultCharBudget = 1200;

    /// <summary>只扫最近这么多条消息做关键字比对。</summary>
    public const int ScanMessageCount = 8;

    public static WorldBlocks BuildBlocks(
        IReadOnlyList<(string BookName, WorldEntry Entry)> entries,
        IReadOnlyList<string> recentMessages,
        int charBudget = DefaultCharBudget)
    {
        if (entries.Count == 0)
        {
            return WorldBlocks.Empty;
        }

        var haystack = string.Join("\n", recentMessages.TakeLast(ScanMessageCount)).ToLowerInvariant();

        var picked = entries
            .Where(item => item.Entry.Always || Matches(item.Entry.Keys, haystack))
            .ToList();

        if (picked.Count == 0)
        {
            return WorldBlocks.Empty;
        }

        var used = 0;

        string Build(int position)
        {
            var group = picked.Where(p => Math.Clamp(p.Entry.Position, 0, 2) == position).ToList();
            if (group.Count == 0)
            {
                return "";
            }

            var sb = new StringBuilder();

            foreach (var book in group.GroupBy(p => p.BookName))
            {
                var header = Loc.Instance.Pick("【世界设定 · ", "【世界設定 · ") + book.Key + "】\n";
                if (used + header.Length > charBudget)
                {
                    break;
                }

                var headerWritten = false;

                foreach (var (_, entry) in book)
                {
                    var line = "- " + entry.Content.Trim() + "\n";

                    if (used + header.Length + line.Length > charBudget)
                    {
                        break;
                    }

                    if (!headerWritten)
                    {
                        sb.Append(header);
                        used += header.Length;
                        headerWritten = true;
                    }

                    sb.Append(line);
                    used += line.Length;
                }
            }

            return sb.ToString();
        }

        var system = Build(0);
        var character = Build(1);
        var chat = Build(2);

        return new WorldBlocks(system, character, chat);
    }

    private static bool Matches(string keys, string haystack)
    {
        foreach (var raw in keys.Split(new[] { ',', '，', '、', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var key = raw.Trim().ToLowerInvariant();
            if (key.Length > 0 && haystack.Contains(key, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
