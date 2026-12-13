using System.IO;
using System.Text.Json;
using AiChatClient.Data;
using AiChatClient.Models;

namespace AiChatClient.Services;

/// <summary>
/// 世界书汇入。支援两种格式：
///  1. 自制格式：{ "name": "...", "entries": [ { keys, content, always } ] }
///  2. SillyTavern World Info：entries 是「以 uid 为键的物件」，
///     关键字在 key 阵列、常驻是 constant、停用是 disable、标题是 comment。
/// </summary>
public static class WorldBookImporter
{
    public static string ImportFile(Db db, string path, string? fallbackName = null)
    {
        var json = File.ReadAllText(path);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var name = fallbackName ?? Path.GetFileNameWithoutExtension(path);
        JsonElement entries = default;

        if (root.ValueKind == JsonValueKind.Object)
        {
            if (root.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(nameEl.GetString()))
            {
                name = nameEl.GetString()!;
            }

            if (root.TryGetProperty("entries", out var e))
            {
                entries = e;
            }
        }
        else
        {
            entries = root;
        }

        var bookId = db.SaveWorldBook(new WorldBook("", name, ""));

        foreach (var item in EnumerateEntries(entries))
        {
            var keys = ReadKeys(item);
            var content = ReadString(item, "content");
            if (content.Length == 0)
            {
                continue;
            }

            var always = ReadBool(item, "constant") || ReadBool(item, "always");
            var disabled = ReadBool(item, "disable");
            var order = ReadInt(item, "order");
            var stPosition = ReadInt(item, "position");

            // 酒馆：0 = 角色设定之前（系统级）、4 = 指定深度插入（对话级）、其余 馀视为角色级
            var position = stPosition switch
            {
                0 => 0,
                4 => 2,
                _ => 1
            };

            db.SaveWorldEntry(bookId, new WorldEntry("", keys, content, !disabled, always, order, position));
        }

        return bookId;
    }

    /// <summary>entries 可能是阵列，也可能是以 uid 为键的物件（SillyTavern）。</summary>
    private static IEnumerable<JsonElement> EnumerateEntries(JsonElement entries)
    {
        if (entries.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in entries.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object)
                {
                    yield return item;
                }
            }

            yield break;
        }

        if (entries.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in entries.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Object)
                {
                    yield return prop.Value;
                }
            }
        }
    }

    /// <summary>关键字：ST 用 key 阵列，自制格式用 keys 字串。</summary>
    private static string ReadKeys(JsonElement item)
    {
        if (item.TryGetProperty("key", out var key) && key.ValueKind == JsonValueKind.Array)
        {
            var parts = new List<string>();
            foreach (var k in key.EnumerateArray())
            {
                if (k.ValueKind == JsonValueKind.String)
                {
                    var s = k.GetString();
                    if (!string.IsNullOrWhiteSpace(s))
                    {
                        parts.Add(s.Trim());
                    }
                }
            }

            return string.Join(", ", parts);
        }

        return ReadString(item, "keys");
    }

    private static string ReadString(JsonElement item, string name) =>
        item.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String
            ? el.GetString() ?? ""
            : "";

    private static bool ReadBool(JsonElement item, string name) =>
        item.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.True;

    private static int ReadInt(JsonElement item, string name) =>
        item.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var v)
            ? v
            : 0;
}
