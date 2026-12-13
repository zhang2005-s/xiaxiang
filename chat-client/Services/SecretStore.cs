using System.Security.Cryptography;
using System.Text;

namespace AiChatClient.Services;

/// <summary>
/// 敏感字串（API Key 等）的加解密。用 Windows DPAPI，范围 CurrentUser——
/// 只有同一台机器、同一个用户能解开，换个账号或复制走文件都读不出来。
///
/// 存进数据库的格式：dpapi:&lt;base64&gt;
/// 没有前缀的旧数据视为明文，读出来照样能用，启动时会自动迁移成加密。
/// </summary>
public static class SecretStore
{
    private const string Prefix = "dpapi:";

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Reverie.SecretStore.v1");

    public static bool IsProtected(string? value) =>
        value is not null && value.StartsWith(Prefix, StringComparison.Ordinal);

    public static string Protect(string plain)
    {
        if (plain.Length == 0)
        {
            return "";
        }

        var bytes = Encoding.UTF8.GetBytes(plain);
        var encrypted = ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser);
        return Prefix + Convert.ToBase64String(encrypted);
    }

    /// <summary>解不开 𫔭（换了用户、文件搬过机器）就回传空字串，不要抛。</summary>
    public static string Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored))
        {
            return "";
        }

        if (!IsProtected(stored))
        {
            return stored; // 舊的明文
        }

        try
        {
            var raw = Convert.FromBase64String(stored[Prefix.Length..]);
            var bytes = ProtectedData.Unprotect(raw, Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (CryptographicException)
        {
            return "";
        }
        catch (FormatException)
        {
            return "";
        }
    }
}
