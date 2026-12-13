using AiChatClient.Models;

namespace AiChatClient.Services;

/// <summary>
/// 记忆整理：把一段对话压成几条短期内不会再变的事实。
///
/// 刻意只做「抽取」，不做「总结剧情」——剧情在历史里已经有了，
/// 记忆真正值钱的地方是那些历史滚出上下文之后还想记得的东西：
/// 用户的偏好、约定、称呼、发生过的重要事件。
/// </summary>
public static class MemoryService
{
    /// <summary>送进模型的最多消息条数，太多会烧钱，太少抽不出东西。</summary>
    public const int WindowMessages = 40;

    /// <summary>一次最多要几条，模型很容易一口气写十条，反而稀释重点。</summary>
    public const int MaxItems = 12;

    /// <summary>已经写在世界书里的设定，塞给模型让它别重复抽成记忆。</summary>
    public const int KnownWorldCharBudget = 800;

    public static string BuildPrompt(string characterName, string userName, string knownWorld = "")
    {
        var knownSection = string.IsNullOrWhiteSpace(knownWorld)
            ? ""
            : "\n下面是已经在世界书里的设定（属于「世界本来就有的」），不要再把它们抽成记忆：\n"
              + knownWorld + "\n";

        return $"""
            你在帮一个角色扮演应用整理长期记忆。角色叫「{characterName}」，用户叫「{userName}」。

            读下面的对话，只抽「用户这一侧」以后还用得上、且短期不会变的事实，最多 {MaxItems} 条：
            - 用户的偏好、习惯、称呼、忌讳
            - 用户身边的固定设定：养的宠物、住的地方、常去的地点、挂心的人或物
            - 双方明确约定过、之后要兑现的事（写成「双方约定…」，不要写成角色答应了什么）
            - 已经发生且不可逆的重要事件

            不要写（这些是角色的表演，不是用户的事实）：
            - 角色说的话、许的诺、做的动作、给的建议
            - 角色对用户的评价、角色的性格
            - 剧情复述（「他们聊了天气」这种）、临时的情绪

            正例：「用户养了一只三花猫，叫年糕。」「双方约定用户下次把年糕带到书店。」
            反例：「{characterName}答应帮用户打听。」「{characterName}让用户常来。」← 这些不要

            每条一句短句，第三人称，不超过 40 字，用「用户」指代对方。
            只输出条目本身，一行一条，不要编号，不要解释。
            """
             + knownSection;
    }

    /// <summary>
    /// 副脑用的抽取提示词：只给对话和世界书，不给角色设定、不给已有记忆。
    /// 它是一台事实抽取机，不需要知道「白露是个什么人」。
    /// </summary>
    public static string BuildExtractPrompt(string knownWorld = "")
    {
        var world = string.IsNullOrWhiteSpace(knownWorld)
            ? ""
            : "以下设定已经在世界书里，不要抽：\n" + knownWorld;

        return $"""
            从下面的对话里抽取「用户」的长期信息，最多 8 条（只抽这一段里出现的）。

            只输出条目本身：一行一条，第三人称，不超过 40 字，以「用户」指代。
            不要编号、不要解释、不要写前言或总结。
            每条以句号结尾。

            只抽稳定的事实：偏好、习惯、约定、称呼、重要事件、人际关系。
            不抽剧情复述、临时情绪、角色自己的话。
            {world}
            """;
    }

    /// <summary>前脑用的审核提示词：拿候选 + 原文，逐条判断能不能入库。</summary>
    public static string BuildReviewPrompt(IReadOnlyList<string> candidates)
    {
        var list = string.Join("\n", candidates.Select((x, i) => $"{i + 1}. {x}"));

        return $"""
            你在审核一份「记忆候选清单」。逐条判断能不能入库。

            判断标准：
            - 必须能在对话原文里找到依据。找不到 → 丢弃
            - 剧情复述、临时情绪、角色自己说的话 → 丢弃
            - 太笼统（「用户喜欢书」这种）→ 丢弃

            输出格式，每条一行，不要解释：
              保留 | 记忆内容
              丢弃 | 原因

            候选：
            {list}
            """;
    }

    /// <summary>解析审核结果：只留「保留」那些。</summary>
    public static List<string> ParseReview(string raw)
    {
        var list = new List<string>();

        foreach (var line in raw.Split('\n'))
        {
            var bar = line.IndexOf('|');
            if (bar < 0)
            {
                continue;
            }

            var verdict = line[..bar].Trim().TrimStart('-', '*', '·').Trim();
            var text = line[(bar + 1)..].Trim().Trim('「', '」');

            if (!verdict.Contains("保留"))
            {
                continue;
            }

            if (text.Length < 4 || text.Length > 80 || list.Contains(text))
            {
                continue;
            }

            list.Add(text);
        }

        return list;
    }
    /// <summary>把模型输出拆成干净的条目：去掉编号、项目符号、引号、空行。</summary>
    public static List<string> Parse(string raw)
    {
        var result = new List<string>();

        foreach (var line in raw.Split('\n'))
        {
            var text = line.Trim().TrimStart('-', '*', '·', '•').Trim();

            // 去掉「1. 」「1、」「(1)」这类编号
            var i = 0;
            while (i < text.Length && (char.IsDigit(text[i]) || text[i] == '(' || text[i] == ')' || text[i] == '.' || text[i] == '、'))
            {
                i++;
            }

            if (i > 0 && i < text.Length)
            {
                text = text[i..].Trim();
            }

            text = text.Trim('"', '“', '”', '「', '」').Trim();

            if (text.Length < 4 || text.Length > 80)
            {
                continue;
            }

            if (text.StartsWith("记忆") || text.StartsWith("記憶"))
            {
                continue;
            }

            if (!result.Contains(text))
            {
                result.Add(text);
            }

            if (result.Count >= MaxItems)
            {
                break;
            }
        }

        // 模型输出被 max_tokens 截断时，最後一条通常是半句，留著会变成残缺记忆
        if (result.Count > 0)
        {
            var last = result[^1];
            var endsWell = last.EndsWith('。') || last.EndsWith('！') || last.EndsWith('？')
                || last.EndsWith('!') || last.EndsWith('?') || last.EndsWith('…')
                || last.EndsWith('」') || last.EndsWith(')');

            if (!endsWell)
            {
                result.RemoveAt(result.Count - 1);
            }
        }

        return result;
    }

    /// <summary>把对话历史折成摘要用的文字（只取最后 WindowMessages 条）。</summary>
    public static string BuildTranscript(IReadOnlyList<(string Role, string Content)> history, string characterName, string userName)
    {
        var tail = history.Count > WindowMessages ? history.Skip(history.Count - WindowMessages) : history;

        var lines = tail.Select(turn =>
        {
            var who = turn.Role switch
            {
                "user" => userName,
                "assistant" => characterName,
                _ => "旁白"
            };

            // 单条太长就截断，摘要不需要完整台词
            var body = turn.Content.Length > 300 ? turn.Content[..300] + "…" : turn.Content;
            return $"{who}：{body.Replace("\r", "").Replace("\n", " ")}";
        });

        return string.Join("\n", lines);
    }
}
