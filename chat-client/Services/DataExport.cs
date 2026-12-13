using System.IO;
using System.IO.Compression;
using System.Text;
using AiChatClient.Data;
using AiChatClient.Localization;
using Microsoft.Data.Sqlite;

namespace AiChatClient.Services;

/// <summary>汇出对话（Markdown）与整包备份（zip）。</summary>
public static class DataExport
{
    public static string ChatToMarkdown(CharacterRecord card, ChatSummary chat, IReadOnlyList<(string Id, string Role, string Content, long CreatedAt, string Usage)> messages)
    {
        var sb = new StringBuilder();
        sb.Append("# ").Append(card.Name);

        if (!string.IsNullOrWhiteSpace(chat.Title))
        {
            sb.Append(" · ").Append(chat.Title);
        }

        sb.AppendLine();
        sb.AppendLine();
        sb.AppendLine($"> {Loc.Instance.Pick("导出于 ", "汇出於 ")}" + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        sb.AppendLine();

        foreach (var (_, role, content, createdAt, _) in messages)
        {
            var who = role == "user" ? "我" : card.Name;
            var time = DateTimeOffset.FromUnixTimeMilliseconds(createdAt).LocalDateTime.ToString("MM-dd HH:mm");
            sb.Append("**").Append(who).Append("**（").Append(time).Append("）  \n");
            sb.AppendLine(content.Trim());
            sb.AppendLine();
        }

        return sb.ToString();
    }

    public static string AllToMarkdown(Db db)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# " + Loc.Instance.Pick("全部对话导出", "全部对话汇出"));
        sb.AppendLine();
        sb.AppendLine("> " + Loc.Instance.Pick("导出于 ", "汇出於 ") + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        sb.AppendLine();

        foreach (var card in db.GetAllCharacters())
        {
            foreach (var chat in db.GetChats(card.Id))
            {
                sb.AppendLine(ChatToMarkdown(card, chat, db.GetMessages(chat.Id)));
                sb.AppendLine("---");
                sb.AppendLine();
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// 整包备份：资料库用 SQLite 的 backup API 复制一份（避免 WAL 还没落盘），
    /// 连头像一起压成 zip。
    /// </summary>
    public static void BackupTo(Db db, string zipPath)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "AiChatClient-backup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var tempDb = Path.Combine(tempDir, "data.db");

            using (var source = new SqliteConnection($"Data Source={Path.Combine(db.DataDirectory, "data.db")};Pooling=False"))
            using (var target = new SqliteConnection($"Data Source={tempDb};Pooling=False"))
            {
                source.Open();
                target.Open();
                source.BackupDatabase(target);
            }

            // 连线池会把档案握着，清掉才能压缩
            SqliteConnection.ClearAllPools();

            var avatarDir = Path.Combine(db.DataDirectory, "avatars");
            if (Directory.Exists(avatarDir))
            {
                CopyDirectory(avatarDir, Path.Combine(tempDir, "avatars"));
            }

            if (File.Exists(zipPath))
            {
                File.Delete(zipPath);
            }

            ZipFile.CreateFromDirectory(tempDir, zipPath, CompressionLevel.Optimal, false);
        }
        finally
        {
            try
            {
                Directory.Delete(tempDir, true);
            }
            catch (IOException)
            {
                // 暂存目录清不掉就算了，不影响备份结果
            }
        }
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
        }
    }

    /// <summary>
    /// 从 zip 还原。呼叫端必须先确认过。
    /// 流程：验证 → 先备份现况 → 解压到暂存 → 关闭连线 → 换档 → 回传安全备份路径。
    /// </summary>
    public static string RestoreFrom(Db db, string zipPath)
    {
        using var archive = ZipFile.OpenRead(zipPath);

        var dbEntry = archive.Entries.FirstOrDefault(e => e.FullName == "data.db")
                      ?? throw new InvalidDataException(
                          Loc.Instance.Pick("这个 zip 里没有 data.db，不是本程序产生的备份。",
                                            "这个 zip 里没有 data.db，不是本程式产生的备份。"));

        // 1. 先保命：把现在的资料备一份
        var safety = Path.Combine(
            Path.GetDirectoryName(zipPath) ?? db.DataDirectory,
            $"before-restore-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
        BackupTo(db, safety);

        // 2. 解压到暂存
        var tempDir = Path.Combine(Path.GetTempPath(), "AiChatClient-restore-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            dbEntry.ExtractToFile(Path.Combine(tempDir, "data.db"), true);

            var avatarDir = Path.Combine(tempDir, "avatars");
            foreach (var entry in archive.Entries.Where(e => e.FullName.StartsWith("avatars/", StringComparison.OrdinalIgnoreCase) && e.Length > 0))
            {
                Directory.CreateDirectory(avatarDir);
                entry.ExtractToFile(Path.Combine(avatarDir, Path.GetFileName(entry.FullName)), true);
            }

            // 3. 关闭连线池，换档
            SqliteConnection.ClearAllPools();

            var liveDb = Path.Combine(db.DataDirectory, "data.db");
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                var file = liveDb + suffix;
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }

            File.Copy(Path.Combine(tempDir, "data.db"), liveDb, true);

            if (Directory.Exists(avatarDir))
            {
                CopyDirectory(avatarDir, Path.Combine(db.DataDirectory, "avatars"));
            }

            return safety;
        }
        finally
        {
            try
            {
                Directory.Delete(tempDir, true);
            }
            catch (IOException)
            {
                // 暂存清不掉不影响结果
            }
        }
    }
}
