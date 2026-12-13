using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using AiChatClient.Models;

namespace AiChatClient.Services;

/// <summary>
/// 记忆的交换格式（reverie-memory）。
///
/// 刻意不套世界书的 JSON：世界书是作者的设定，记忆是使用者自己的经历。
/// 用同一个格式，等于把私事变成别人世界书里的「设定」——所以宁可自己定义一份。
/// </summary>
public static class MemoryExchange
{
    public const string FormatId = "reverie-memory";
    public const int FormatVersion = 1;

    public record Entry(
        string Content,
        bool Pinned,
        bool Enabled,
        bool ChatScoped,
        string? SourceMessageId,
        long CreatedAt);

    public record Bundle(
        string CharacterName,
        string? ChatId,
        List<Entry> Entries);

    /// <summary>汇出：只写内容与状态，不写本机的 id（导入时重新发）。</summary>
    public static string ToJson(string characterName, string? chatId, IReadOnlyList<MemoryItem> memories)
    {
        var entries = new JsonArray();

        foreach (var m in memories)
        {
            entries.Add(new JsonObject
            {
                ["content"] = m.Content,
                ["pinned"] = m.Pinned,
                ["enabled"] = m.Enabled,
                ["scope"] = m.ChatId is null ? "character" : "chat",
                ["source_message_id"] = m.SourceMessageId,
                ["created_at"] = DateTimeOffset.FromUnixTimeMilliseconds(m.CreatedAt).ToLocalTime().ToString("o")
            });
        }

        var root = new JsonObject
        {
            ["format"] = FormatId,
            ["version"] = FormatVersion,
            ["exported_at"] = DateTimeOffset.Now.ToString("o"),
            ["character"] = characterName,
            ["chat_id"] = chatId,
            ["entries"] = entries
        };

        return root.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true,
            // 中文不要转成 \uXXXX：这份文件是给人看、也可能给人手改的
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
    }

    /// <summary>读回来。格式不对就抛，让调用端显示原因。</summary>
    public static Bundle Parse(string json)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("不是有效的 JSON：" + ex.Message, ex);
        }

        if (root is not JsonObject obj)
        {
            throw new InvalidDataException("文件内容不是一个 JSON 对象。");
        }

        if (obj["format"]?.GetValue<string>() != FormatId)
        {
            throw new InvalidDataException("这不是 Reverie 的记忆文件。");
        }

        var version = obj["version"]?.GetValue<int>() ?? 0;
        if (version > FormatVersion)
        {
            throw new InvalidDataException($"这份文件来自更新的版本（v{version}），当前只认到 v{FormatVersion}。");
        }

        var list = new List<Entry>();
        if (obj["entries"] is JsonArray array)
        {
            foreach (var node in array)
            {
                if (node is not JsonObject e)
                {
                    continue;
                }

                var content = (e["content"]?.GetValue<string>() ?? "").Trim();
                if (content.Length == 0)
                {
                    continue;
                }

                var createdAt = DateTimeOffset.TryParse(e["created_at"]?.GetValue<string>(), out var at)
                    ? at.ToUnixTimeMilliseconds()
                    : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

                list.Add(new Entry(
                    content,
                    e["pinned"]?.GetValue<bool>() ?? false,
                    e["enabled"]?.GetValue<bool>() ?? true,
                    e["scope"]?.GetValue<string>() == "chat",
                    e["source_message_id"]?.GetValue<string>(),
                    createdAt));
            }
        }

        return new Bundle(
            obj["character"]?.GetValue<string>() ?? "",
            obj["chat_id"]?.GetValue<string>(),
            list);
    }

    /// <summary>去重用的键：去掉空白与标点差异，避免「用户怕打雷。」和「用户怕打雷」被当成两条。</summary>
    public static string DedupeKey(string content)
    {
        var sb = new System.Text.StringBuilder(content.Length);
        foreach (var ch in content)
        {
            if (char.IsWhiteSpace(ch) || char.IsPunctuation(ch))
            {
                continue;
            }

            sb.Append(char.ToLowerInvariant(ch));
        }

        return sb.ToString();
    }
}
