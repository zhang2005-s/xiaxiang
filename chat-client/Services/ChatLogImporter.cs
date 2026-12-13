using System.Globalization;
using System.IO;
using System.Text.Json;

namespace AiChatClient.Services;

/// <summary>
/// 汇入酒馆的聊天记录（.jsonl 或 .json）。
///
/// jsonl：一行一条消息，第一行是 metadata（没有 mes 栏位）。
/// 栏位：name / is_user / is_system / mes / send_date（ISO 时间）。
/// </summary>
public static class ChatLogImporter
{
    public record Entry(string Role, string Content, long CreatedAt);

    public static List<Entry> ParseFile(string path)
    {
        var text = File.ReadAllText(path);
        var entries = new List<Entry>();

        // .json 可能是整份阵列；.jsonl 是逐行
        if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
            text.TrimStart().StartsWith('['))
        {
            using var doc = JsonDocument.Parse(text);
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                AddEntry(entries, item);
            }

            return entries;
        }

        foreach (var line in text.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || !trimmed.StartsWith('{'))
            {
                continue;
            }

            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                AddEntry(entries, doc.RootElement);
            }
            catch (JsonException)
            {
                // 坏行跳过，不要整份失败
            }
        }

        return entries;
    }

    private static void AddEntry(List<Entry> entries, JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object ||
            !item.TryGetProperty("mes", out var mesEl) ||
            mesEl.ValueKind != JsonValueKind.String)
        {
            return; // metadata 行沒有 mes
        }

        var content = mesEl.GetString() ?? "";
        if (content.Trim().Length == 0)
        {
            return;
        }

        var isSystem = ReadBool(item, "is_system");
        var isUser = ReadBool(item, "is_user");

        var role = isSystem ? "system" : isUser ? "user" : "assistant";
        var createdAt = ReadTime(item);

        entries.Add(new Entry(role, content, createdAt));
    }

    private static bool ReadBool(JsonElement item, string name) =>
        item.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.True;

    /// <summary>send_date 是 ISO 8601；解析失败就用现在时间。</summary>
    private static long ReadTime(JsonElement item)
    {
        if (item.TryGetProperty("send_date", out var el) && el.ValueKind == JsonValueKind.String)
        {
            var raw = el.GetString();
            if (!string.IsNullOrWhiteSpace(raw) &&
                DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
            {
                return parsed.ToUnixTimeMilliseconds();
            }
        }

        return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }
}
