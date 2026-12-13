using System.IO;
using System.Text;
using System.Text.Json;
using AiChatClient.Localization;

namespace AiChatClient.Services;

/// <summary>
/// 解析角色卡。目前支援：
///  - V2 / V3 PNG（tEXt 或 iTXt 区块里的 chara / ccv3，base64 内嵌 JSON）
///  - JSON 档（V1 / V2 / V3 皆可）
/// </summary>
public static class CardImporter
{
    public record Result(
        string Name,
        string Description,
        string Personality,
        string Scenario,
        string FirstMessage,
        string ExampleDialogue,
        string RawJson,
        string Spec);

    public static Result FromFile(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".png" => FromPng(path),
            ".json" => FromJson(File.ReadAllText(path, Encoding.UTF8)),
            _ => throw new NotSupportedException(Loc.Instance.Pick("只支持 PNG 与 JSON 角色卡", "只支援 PNG 與 JSON 角色卡"))
        };
    }

    public static Result FromPng(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length < 8 || bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47)
        {
            throw new InvalidDataException(Loc.Instance.Pick("不是有效的 PNG 文件", "不是有效的 PNG 檔"));
        }

        var pos = 8;
        string? json = null;

        while (pos + 8 <= bytes.Length)
        {
            var length = ReadInt32BigEndian(bytes, pos);
            var type = Encoding.ASCII.GetString(bytes, pos + 4, 4);
            var dataStart = pos + 8;

            if (length < 0 || dataStart + length + 4 > bytes.Length)
            {
                break;
            }

            if (type is "tEXt" or "iTXt")
            {
                var text = type == "tEXt"
                    ? ReadTextChunk(bytes, dataStart, length)
                    : ReadInternationalTextChunk(bytes, dataStart, length);

                if (text is { } kv && (kv.Key.Equals("chara", StringComparison.OrdinalIgnoreCase) ||
                                       kv.Key.Equals("ccv3", StringComparison.OrdinalIgnoreCase)))
                {
                    json = kv.Value;
                    // ccv3 优先，但先看到 chara 也先记着，继续找
                }
            }

            pos = dataStart + length + 4;
            if (type == "IEND")
            {
                break;
            }
        }

        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidDataException(Loc.Instance.Pick("这张 PNG 里没有角色卡数据（找不到 chara 或 ccv3 区块）", "这张 PNG 里没有角色卡资料（找不到 chara 或 ccv3 区块）"));
        }

        var decoded = TryBase64(json) ?? json;
        return FromJson(decoded);
    }

    public static Result FromJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var data = root;
        var spec = "v1";

        if (root.TryGetProperty("spec", out var specEl) && specEl.ValueKind == JsonValueKind.String)
        {
            spec = specEl.GetString() ?? "v1";
            spec = spec.Replace("chara_card_", "");
        }

        if (root.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object)
        {
            data = d;
        }

        string Str(string name)
        {
            if (data.TryGetProperty(name, out var v))
            {
                if (v.ValueKind == JsonValueKind.String)
                {
                    return v.GetString() ?? "";
                }
            }

            return "";
        }

        var name = Str("name");
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidDataException(Loc.Instance.Pick("角色卡缺少名字", "角色卡缺少名字"));
        }

        return new Result(
            name.Trim(),
            Str("description"),
            Str("personality"),
            Str("scenario"),
            Str("first_mes"),
            Str("mes_example"),
            json,
            spec);
    }

    private static string? TryBase64(string s)
    {
        try
        {
            var bytes = Convert.FromBase64String(s.Trim());
            var text = Encoding.UTF8.GetString(bytes);
            return text.TrimStart().StartsWith('{') ? text : null;
        }
        catch
        {
            return null;
        }
    }

    private static (string Key, string Value)? ReadTextChunk(byte[] bytes, int start, int length)
    {
        var slice = new ReadOnlySpan<byte>(bytes, start, length);
        var zero = slice.IndexOf((byte)0);
        if (zero <= 0)
        {
            return null;
        }

        var key = Encoding.Latin1.GetString(slice[..zero]);
        var value = Encoding.UTF8.GetString(slice[(zero + 1)..]);
        return (key, value);
    }

    private static (string Key, string Value)? ReadInternationalTextChunk(byte[] bytes, int start, int length)
    {
        var slice = new ReadOnlySpan<byte>(bytes, start, length);
        var zero = slice.IndexOf((byte)0);
        if (zero <= 0 || zero + 3 > slice.Length)
        {
            return null;
        }

        var key = Encoding.Latin1.GetString(slice[..zero]);
        var p = zero + 3; // 跳过 compressionFlag 与 compressionMethod
        var langEnd = slice[p..].IndexOf((byte)0);
        if (langEnd < 0)
        {
            return null;
        }

        p += langEnd + 1;
        var transEnd = slice[p..].IndexOf((byte)0);
        if (transEnd < 0)
        {
            return null;
        }

        p += transEnd + 1;
        var value = Encoding.UTF8.GetString(slice[p..]);
        return (key, value);
    }

    private static int ReadInt32BigEndian(byte[] b, int offset) =>
        (b[offset] << 24) | (b[offset + 1] << 16) | (b[offset + 2] << 8) | b[offset + 3];
}
