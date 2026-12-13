using System.Text;
using AiChatClient.Data;
using AiChatClient.Localization;
using AiChatClient.Models;

namespace AiChatClient.Services;

/// <summary>
/// 提示词组装 v0：卡片栏位 + 人设 + 最近 N 条历史。
/// 不做世界书、不做指令模板；裁切按字数粗略估算（1 token ≈ 1.5 中文字）。
/// </summary>
public static class PromptBuilder
{
    /// <summary>旧默认值，实际用 TokenBudget 里由 usage 校准出来的系数。</summary>
    private const double CharsPerToken = 1.5;

    public static List<ChatTurn> Build(
        CharacterRecord card,
        GenSettings settings,
        IReadOnlyList<(MessageRole Role, string Text)> history,
        int contextTokens,
        string worldSystem = "",
        string worldCharacter = "",
        string worldChat = "",
        string memory = "",
        double charsPerToken = 1.2)
    {
        var system = ComposeSystem(card, settings, worldSystem, worldCharacter, memory);
        var start = PickStartIndex(system, history, contextTokens, charsPerToken);

        var turns = new List<ChatTurn>
        {
            new("system", system)
        };

        var picked = new List<string>();
        for (var i = start; i < history.Count; i++)
        {
            picked.Add(history[i].Text);
        }

        // 被裁掉的话，至少保留最后一条
        if (picked.Count == 0 && history.Count > 0)
        {
            picked.Add(history[^1].Text);
            start = history.Count - 1;
        }
        for (var i = 0; i < picked.Count; i++)
        {
            var role = history[start + i].Role == MessageRole.User ? "user" : "assistant";
            turns.Add(new ChatTurn(role, picked[i]));
        }

        // 对话级：压在最后一条消息之后，作为强制指令
        if (!string.IsNullOrWhiteSpace(worldChat))
        {
            turns.Add(new ChatTurn("system", worldChat));
        }

        return MergeAdjacentSameRole(turns);
    }

    /// <summary>
    /// 拼系统提示词：角色卡 + 记忆 + 世界书。
    /// 抽出来是为了让「这次会挤出几条」的估算和真正组装用的是同一份文字。
    /// </summary>
    public static string ComposeSystem(
        CharacterRecord card,
        GenSettings settings,
        string worldSystem = "",
        string worldCharacter = "",
        string memory = "")
    {
        var system = BuildSystemPrompt(card, settings);

        // 系统级：压在角色卡之前，作为世界观背景
        if (!string.IsNullOrWhiteSpace(worldSystem))
        {
            system = worldSystem + "\n" + system;
        }

        // 记忆：角色级，紧跟在角色卡后面。放在世界书之前，
        // 因为「这个人记得你」比「这个世界长什么样」更接近角色本身。
        if (!string.IsNullOrWhiteSpace(memory))
        {
            system += "\n" + memory + "\n";
        }

        // 角色级：接在角色卡之后，作为补充说明
        if (!string.IsNullOrWhiteSpace(worldCharacter))
        {
            system += "\n" + worldCharacter + "\n";
        }

        return system;
    }

    /// <summary>
    /// 按预算从最新往回取，回传「从第几条开始」。
    /// 传回的是索引，等于「前面有这么多条会被挤掉」。
    /// </summary>
    public static int PickStartIndex(
        string system,
        IReadOnlyList<(MessageRole Role, string Text)> history,
        int contextTokens,
        double charsPerToken = 1.2)
    {
        if (history.Count == 0)
        {
            return 0;
        }

        var budget = Math.Max(300, (int)(contextTokens * charsPerToken) - system.Length);
        var kept = 0;

        for (var i = history.Count - 1; i >= 0; i--)
        {
            var text = history[i].Text;
            if (text.Length > budget)
            {
                break;
            }

            budget -= text.Length;
            kept++;
        }

        // 一条都放不下时也保留最后一条
        if (kept == 0)
        {
            return history.Count - 1;
        }

        return history.Count - kept;
    }
    /// <summary>
    /// 删掉中间某条消息后，可能出现连续两条同角色（例如两条 user）。
    /// 合并成一段，避免模型看到空的一轮。
    /// </summary>
    private static List<ChatTurn> MergeAdjacentSameRole(List<ChatTurn> turns)
    {
        var merged = new List<ChatTurn>(turns.Count);

        foreach (var turn in turns)
        {
            if (merged.Count > 0 && merged[^1].Role == turn.Role)
            {
                merged[^1] = merged[^1] with { Content = merged[^1].Content + "\n\n" + turn.Content };
            }
            else
            {
                merged.Add(turn);
            }
        }

        return merged;
    }

    private static string BuildSystemPrompt(CharacterRecord card, GenSettings settings)
    {
        var sb = new StringBuilder();
        sb.Append(Loc.Instance.Pick("你正在扮演「", "你正在扮演「")).Append(card.Name).Append(Loc.Instance.Pick("」，与使用者对话。", "」，與使用者對話。"));
        sb.Append(Loc.Instance.Pick("维持角色个性与语气，不要提到自己是 AI，不要跳出角色。", "維持角色個性與語氣，不要提到自己是 AI，不要跳出角色。"));
        // 回覆語言跟著介面走。英文模式直接寫英文，不繞 Pick。
        sb.Append(Loc.Instance.IsEnglish
            ? "Reply in English, at a natural length, and don't turn every reply into a summary.\n\n"
            : Loc.Instance.Pick(
                "回覆用简体中文，长度自然，不要每句都写成一段总结。\n\n",
                "回覆用繁體中文，長度自然，不要每句都寫成一段總結。\n\n"));
        AppendField(sb, Loc.Instance.Pick("角色描述", "角色描述"), card.Description);
        AppendField(sb, Loc.Instance.Pick("性格", "性格"), card.Personality);
        AppendField(sb, Loc.Instance.Pick("场景", "場景"), card.Scenario);
        AppendField(sb, Loc.Instance.Pick("对话范例", "對話範例"), card.ExampleDialogue);

        var persona = string.IsNullOrWhiteSpace(settings.PersonaName) ? "我" : settings.PersonaName;
        sb.Append(Loc.Instance.Pick("\n用户扮演「", "\n使用者扮演「")).Append(persona).Append(Loc.Instance.Pick("」。\n", "」。\n"));

        if (!string.IsNullOrWhiteSpace(settings.PersonaDescription))
        {
            sb.Append(Loc.Instance.Pick("关于「我」：", "關於「我」：")).Append(settings.PersonaDescription.Trim()).Append("\\n");
        }

        return sb.ToString();
    }

    private static void AppendField(StringBuilder sb, string title, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        sb.Append("【").Append(title).Append("】\n").Append(value.Trim()).Append("\n\n");
    }
}
