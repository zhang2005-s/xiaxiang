using System.IO;
using AiChatClient.Models;
using Microsoft.Data.Sqlite;

namespace AiChatClient.Data;

public record CharacterRecord(
    string Id,
    string Name,
    string AvatarPath,
    string Description,
    string Personality,
    string Scenario,
    string FirstMessage,
    string ExampleDialogue,
    string RawJson);

public class Db
{
    private readonly string _connectionString;

    /// <summary>
    /// 旧版文件夹叫过 AiChatClient、后来叫 Reverie，现在叫 Xiaxiang。
    /// 第一次用新名字启动时把资料复制过来——复制而不是搬，旧的留着当备份。
    /// </summary>
    private static void MigrateLegacyDataIfNeeded(string target)
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var newDb = Path.Combine(target, "data.db");

        if (File.Exists(newDb))
        {
            return;
        }

        foreach (var legacyName in new[] { "Reverie", "AiChatClient" })
        {
            var legacy = Path.Combine(root, legacyName);
            var oldDb = Path.Combine(legacy, "data.db");

            if (!File.Exists(oldDb))
            {
                continue;
            }

            try
            {
                Directory.CreateDirectory(target);
                File.Copy(oldDb, newDb, false);

                var oldAvatars = Path.Combine(legacy, "avatars");
                if (Directory.Exists(oldAvatars))
                {
                    var newAvatars = Path.Combine(target, "avatars");
                    Directory.CreateDirectory(newAvatars);
                    foreach (var file in Directory.GetFiles(oldAvatars))
                    {
                        File.Copy(file, Path.Combine(newAvatars, Path.GetFileName(file)), false);
                    }
                }
            }
            catch (IOException)
            {
                // 搬不过去就让用户从旧文件夹手动处理，不要因此开不了程式
            }

            return; // 只搬最近的那一份，不要叠加上去
        }
    }
    public string DataDirectory { get; }

    public Db(string? dataDirectory = null)
    {
        // 测试与截图用：可以用环境变数指定另一份文件夹，不碰真实的库
        var overrideDir = Environment.GetEnvironmentVariable("XIAXIANG_DATA_DIR");
        if (string.IsNullOrWhiteSpace(overrideDir))
        {
            overrideDir = null;
        }

        DataDirectory = dataDirectory ?? overrideDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Xiaxiang");

        if (dataDirectory is null && overrideDir is null)
        {
            MigrateLegacyDataIfNeeded(DataDirectory);
        }
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(Path.Combine(DataDirectory, "avatars"));

        var dbPath = Path.Combine(DataDirectory, "data.db");
        _connectionString = new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString();
    }

    private SqliteConnection Open()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var pragma = conn.CreateCommand();
        // secure_delete：改写或删除後，旧内容在页里被清零，不会留下明文残影
        pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON; PRAGMA secure_delete=ON;";
        pragma.ExecuteNonQuery();
        return conn;
    }

    public void Init()
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS characters(
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                avatar_path TEXT,
                description TEXT,
                personality TEXT,
                scenario TEXT,
                first_mes TEXT,
                mes_example TEXT,
                raw_json TEXT,
                created_at INTEGER,
                updated_at INTEGER
            );

            CREATE TABLE IF NOT EXISTS chats(
                id TEXT PRIMARY KEY,
                character_id TEXT NOT NULL,
                title TEXT,
                created_at INTEGER,
                updated_at INTEGER,
                last_message_at INTEGER
            );

            CREATE TABLE IF NOT EXISTS messages(
                id TEXT PRIMARY KEY,
                chat_id TEXT NOT NULL,
                role TEXT NOT NULL,
                content TEXT NOT NULL,
                parent_id TEXT,
                created_at INTEGER
            );

            CREATE TABLE IF NOT EXISTS settings(
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS worldbooks(
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                note TEXT,
                created_at INTEGER NOT NULL
            );

            CREATE TABLE IF NOT EXISTS world_entries(
                id TEXT PRIMARY KEY,
                book_id TEXT NOT NULL,
                keys TEXT NOT NULL,
                content TEXT NOT NULL,
                enabled INTEGER NOT NULL DEFAULT 1,
                always INTEGER NOT NULL DEFAULT 0,
                priority INTEGER NOT NULL DEFAULT 0,
                created_at INTEGER NOT NULL
            );

            CREATE TABLE IF NOT EXISTS character_worldbooks(
                character_id TEXT NOT NULL,
                book_id TEXT NOT NULL,
                PRIMARY KEY(character_id, book_id)
            );
            CREATE TABLE IF NOT EXISTS personas(
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                description TEXT,
                avatar_path TEXT,
                is_default INTEGER NOT NULL DEFAULT 0,
                created_at INTEGER NOT NULL
            );

            CREATE TABLE IF NOT EXISTS assets(
                id TEXT PRIMARY KEY,
                kind TEXT,
                path TEXT NOT NULL,
                bytes INTEGER,
                created_at INTEGER
            );


            CREATE TABLE IF NOT EXISTS memories(
                id TEXT PRIMARY KEY,
                character_id TEXT NOT NULL,
                chat_id TEXT,
                content TEXT NOT NULL,
                pinned INTEGER NOT NULL DEFAULT 0,
                enabled INTEGER NOT NULL DEFAULT 1,
                source TEXT,
                created_at INTEGER NOT NULL,
                source_message_id TEXT,
                updated_at INTEGER NOT NULL
            );

            CREATE INDEX IF NOT EXISTS idx_memories_character ON memories(character_id, chat_id);
            CREATE INDEX IF NOT EXISTS idx_messages_chat ON messages(chat_id, created_at);
            CREATE INDEX IF NOT EXISTS idx_chats_character ON chats(character_id);
            """;
        cmd.ExecuteNonQuery();

        EnsurePinnedColumn(conn);
        EnsureUsageColumn(conn);
        EnsurePersonaAvatarColumn(conn);
        EnsureWorldEntryPositionColumn(conn);
        EnsureMemorySourceColumn(conn);
    }

    /// <summary>personas 的头像栏位（身份头像是后来加的）。</summary>
    /// <summary>world_entries 的插入位置栏位（系统级／角色级／对话级）。</summary>
    private static void EnsureWorldEntryPositionColumn(SqliteConnection conn)
    {
        using var check = conn.CreateCommand();
        check.CommandText = "SELECT count(*) FROM pragma_table_info('world_entries') WHERE name='position';";
        if (Convert.ToInt64(check.ExecuteScalar() ?? 0L) > 0)
        {
            return;
        }

        using var alter = conn.CreateCommand();
        alter.CommandText = "ALTER TABLE world_entries ADD COLUMN position INTEGER NOT NULL DEFAULT 1;";
        alter.ExecuteNonQuery();
    }

    private static void EnsurePersonaAvatarColumn(SqliteConnection conn)
    {
        using var check = conn.CreateCommand();
        check.CommandText = "SELECT count(*) FROM pragma_table_info('personas') WHERE name='avatar_path';";
        if (Convert.ToInt64(check.ExecuteScalar() ?? 0L) > 0)
        {
            return;
        }

        using var alter = conn.CreateCommand();
        alter.CommandText = "ALTER TABLE personas ADD COLUMN avatar_path TEXT;";
        alter.ExecuteNonQuery();
    }
    /// <summary>messages 的 usage 栏位（token 统计）也是后来加的。</summary>
    private static void EnsureUsageColumn(SqliteConnection conn)
    {
        using var check = conn.CreateCommand();
        check.CommandText = "SELECT count(*) FROM pragma_table_info('messages') WHERE name='usage';";
        var exists = Convert.ToInt64(check.ExecuteScalar() ?? 0L) > 0;
        if (exists)
        {
            return;
        }

        using var alter = conn.CreateCommand();
        alter.CommandText = "ALTER TABLE messages ADD COLUMN usage TEXT;";
        alter.ExecuteNonQuery();
    }

    /// <summary>旧资料库没有 pinned 栏位，补上（置顶功能是后来加的）。</summary>
    private static void EnsurePinnedColumn(SqliteConnection conn)
    {
        using var check = conn.CreateCommand();
        check.CommandText = "SELECT count(*) FROM pragma_table_info('characters') WHERE name='pinned';";
        var exists = Convert.ToInt64(check.ExecuteScalar() ?? 0L) > 0;
        if (exists)
        {
            return;
        }

        using var alter = conn.CreateCommand();
        alter.CommandText = "ALTER TABLE characters ADD COLUMN pinned INTEGER NOT NULL DEFAULT 0;";
        alter.ExecuteNonQuery();
    }

    public void SetPinned(string id, bool pinned)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE characters SET pinned=$p WHERE id=$id;";
        cmd.Parameters.AddWithValue("$p", pinned ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public void SaveCharacter(CharacterRecord c, string? avatarFile = null, int avatarBytes = 0)
    {
        using var conn = Open();
        using var tx = conn.BeginTransaction();

        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO characters(id,name,avatar_path,description,personality,scenario,first_mes,mes_example,raw_json,created_at,updated_at)
                VALUES($id,$name,$avatar,$desc,$pers,$scen,$first,$example,$raw,$created,$updated)
                ON CONFLICT(id) DO UPDATE SET
                    name=$name, avatar_path=coalesce($avatar, avatar_path), description=$desc, personality=$pers,
                    scenario=$scen, first_mes=$first, mes_example=$example, raw_json=$raw, updated_at=$updated;
                """;
            cmd.Parameters.AddWithValue("$id", c.Id);
            cmd.Parameters.AddWithValue("$name", c.Name);
            cmd.Parameters.AddWithValue("$avatar", (object?)avatarFile ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$desc", c.Description);
            cmd.Parameters.AddWithValue("$pers", c.Personality);
            cmd.Parameters.AddWithValue("$scen", c.Scenario);
            cmd.Parameters.AddWithValue("$first", c.FirstMessage);
            cmd.Parameters.AddWithValue("$example", c.ExampleDialogue);
            cmd.Parameters.AddWithValue("$raw", c.RawJson);
            cmd.Parameters.AddWithValue("$created", now);
            cmd.Parameters.AddWithValue("$updated", now);
            cmd.ExecuteNonQuery();
        }

        if (avatarFile is not null)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO assets(id,kind,path,bytes,created_at) VALUES($id,'avatar',$path,$bytes,$created)
                ON CONFLICT(id) DO UPDATE SET path=$path, bytes=$bytes;
                """;
            cmd.Parameters.AddWithValue("$id", c.Id + ":avatar");
            cmd.Parameters.AddWithValue("$path", avatarFile);
            cmd.Parameters.AddWithValue("$bytes", avatarBytes);
            cmd.Parameters.AddWithValue("$created", now);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    public CharacterRecord? GetCharacter(string id)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM characters WHERE id=$id LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? Map(r) : null;
    }

    public CharacterRecord? GetLastCharacter()
    {
        var id = GetSetting("last_character");
        if (string.IsNullOrEmpty(id))
        {
            return null;
        }

        return GetCharacter(id);
    }

    public List<CharacterRecord> GetAllCharacters()
    {
        var list = new List<CharacterRecord>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM characters ORDER BY updated_at DESC;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(Map(r));
        }

        return list;
    }

    private static CharacterRecord Map(SqliteDataReader r) => new(
        r.GetString(r.GetOrdinal("id")),
        r.GetString(r.GetOrdinal("name")),
        GetStr(r, "avatar_path"),
        GetStr(r, "description"),
        GetStr(r, "personality"),
        GetStr(r, "scenario"),
        GetStr(r, "first_mes"),
        GetStr(r, "mes_example"),
        GetStr(r, "raw_json"));

    private static string GetStr(SqliteDataReader r, string column)
    {
        var i = r.GetOrdinal(column);
        return r.IsDBNull(i) ? "" : r.GetString(i);
    }

    /// <summary>取得（或建立）这个角色唯一的对话串。</summary>
    public string EnsureChat(string characterId)
    {
        using var conn = Open();
        using var find = conn.CreateCommand();
        find.CommandText = "SELECT id FROM chats WHERE character_id=$c ORDER BY created_at LIMIT 1;";
        find.Parameters.AddWithValue("$c", characterId);
        var existing = find.ExecuteScalar() as string;
        if (!string.IsNullOrEmpty(existing))
        {
            return existing;
        }

        return CreateChat(characterId);
    }

    /// <summary>替这个角色开一条新对话（不会自动塞开场白，交给呼叫端）。</summary>
    public string CreateChat(string characterId, string? title = null)
    {
        var id = Guid.NewGuid().ToString("N");
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        using var conn = Open();
        using var insert = conn.CreateCommand();
        insert.CommandText = """
            INSERT INTO chats(id,character_id,title,created_at,updated_at,last_message_at)
            VALUES($id,$c,$t,$n,$n,$n);
            """;
        insert.Parameters.AddWithValue("$id", id);
        insert.Parameters.AddWithValue("$c", characterId);
        insert.Parameters.AddWithValue("$t", (object?)title ?? DBNull.Value);
        insert.Parameters.AddWithValue("$n", now);
        insert.ExecuteNonQuery();
        return id;
    }

    public List<ChatSummary> GetChats(string characterId)
    {
        var list = new List<ChatSummary>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT ch.id, ch.title, coalesce(ch.last_message_at, ch.created_at) AS last_at,
                   (SELECT count(*) FROM messages m WHERE m.chat_id = ch.id) AS cnt
            FROM chats ch
            WHERE ch.character_id = $c
            ORDER BY last_at DESC;
            """;
        cmd.Parameters.AddWithValue("$c", characterId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new ChatSummary(
                r.GetString(0),
                r.IsDBNull(1) ? "" : r.GetString(1),
                r.GetInt64(2),
                r.GetInt32(3)));
        }

        return list;
    }

    /// <summary>把一条对话挂到另一个角色底下（消息不动，只换归属）。</summary>
    public void MoveChat(string chatId, string targetCharacterId)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE chats SET character_id=$c WHERE id=$id;";
        cmd.Parameters.AddWithValue("$c", targetCharacterId);
        cmd.Parameters.AddWithValue("$id", chatId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>这条对话属于 於哪个角色。</summary>
    public string? GetChatCharacterId(string chatId)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT character_id FROM chats WHERE id=$id;";
        cmd.Parameters.AddWithValue("$id", chatId);
        return cmd.ExecuteScalar() as string;
    }
    public void RenameChat(string chatId, string title)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE chats SET title=$t, updated_at=$n WHERE id=$id;";
        cmd.Parameters.AddWithValue("$t", title);
        cmd.Parameters.AddWithValue("$n", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$id", chatId);
        cmd.ExecuteNonQuery();
    }

    public void DeleteChat(string chatId)
    {
        using var conn = Open();
        using var tx = conn.BeginTransaction();

        using (var delMsg = conn.CreateCommand())
        {
            delMsg.Transaction = tx;
            delMsg.CommandText = "DELETE FROM messages WHERE chat_id=$id;";
            delMsg.Parameters.AddWithValue("$id", chatId);
            delMsg.ExecuteNonQuery();
        }

        using (var delChat = conn.CreateCommand())
        {
            delChat.Transaction = tx;
            delChat.CommandText = "DELETE FROM chats WHERE id=$id;";
            delChat.Parameters.AddWithValue("$id", chatId);
            delChat.ExecuteNonQuery();
        }

        tx.Commit();
    }

    /// <summary>汇入旧对话用：可以指定时间，让聊天记录保持原本的顺序与时间。</summary>
    public string AddMessageAt(string chatId, string role, string content, long createdAt)
    {
        var id = Guid.NewGuid().ToString("N");

        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO messages(id,chat_id,role,content,parent_id,created_at) VALUES($id,$chat,$role,$content,NULL,$t);";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$chat", chatId);
        cmd.Parameters.AddWithValue("$role", role);
        cmd.Parameters.AddWithValue("$content", content);
        cmd.Parameters.AddWithValue("$t", createdAt);
        cmd.ExecuteNonQuery();

        using var touch = conn.CreateCommand();
        touch.CommandText = "UPDATE chats SET last_message_at=$t WHERE id=$id;";
        touch.Parameters.AddWithValue("$t", createdAt);
        touch.Parameters.AddWithValue("$id", chatId);
        touch.ExecuteNonQuery();

        return id;
    }

    public string AddMessage(string chatId, string role, string content, string? usage = null)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var id = Guid.NewGuid().ToString("N");
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO messages(id,chat_id,role,content,parent_id,created_at,usage) VALUES($id,$chat,$role,$content,NULL,$t,$u);";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$chat", chatId);
        cmd.Parameters.AddWithValue("$role", role);
        cmd.Parameters.AddWithValue("$content", content);
        cmd.Parameters.AddWithValue("$t", now);
        cmd.Parameters.AddWithValue("$u", (object?)usage ?? DBNull.Value);
        cmd.ExecuteNonQuery();

        using var touch = conn.CreateCommand();
        touch.CommandText = "UPDATE chats SET last_message_at=$t, updated_at=$t WHERE id=$id;";
        touch.Parameters.AddWithValue("$t", now);
        touch.Parameters.AddWithValue("$id", chatId);
        touch.ExecuteNonQuery();
        return id;
    }

    public void DeleteMessage(string messageId)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM messages WHERE id=$id;";
        cmd.Parameters.AddWithValue("$id", messageId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>改一条消息的内容（编辑功能用）。</summary>
    public void UpdateMessageContent(string messageId, string content)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE messages SET content=$c WHERE id=$id;";
        cmd.Parameters.AddWithValue("$c", content);
        cmd.Parameters.AddWithValue("$id", messageId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// 删掉这条消息之后的所有消息（编辑后重新生成用）。
    /// 按 created_at + rowid 排序，同一毫秒写入的也不会漏。
    /// </summary>
    public void DeleteMessagesAfter(string chatId, string messageId)
    {
        using var conn = Open();

        long createdAt;
        long rowId;
        using (var find = conn.CreateCommand())
        {
            find.CommandText = "SELECT created_at, rowid FROM messages WHERE id=$id;";
            find.Parameters.AddWithValue("$id", messageId);
            using var reader = find.ExecuteReader();
            if (!reader.Read())
            {
                return;
            }

            createdAt = reader.GetInt64(0);
            rowId = reader.GetInt64(1);
        }

        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "DELETE FROM messages WHERE chat_id=$c AND (created_at > $t OR (created_at = $t AND rowid > $r));";
        cmd.Parameters.AddWithValue("$c", chatId);
        cmd.Parameters.AddWithValue("$t", createdAt);
        cmd.Parameters.AddWithValue("$r", rowId);
        cmd.ExecuteNonQuery();
    }

public List<(string Id, string Role, string Content, long CreatedAt, string Usage)> GetMessages(string chatId)
    {
        var list = new List<(string, string, string, long, string)>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, role, content, created_at, usage FROM messages WHERE chat_id=$c ORDER BY created_at;";
        cmd.Parameters.AddWithValue("$c", chatId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add((r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3),
                r.IsDBNull(4) ? "" : r.GetString(4)));
        }

        return list;
    }

    // ── 世界书 ───────────────────────────────────────────

    public List<WorldBook> GetWorldBooks()
    {
        var list = new List<WorldBook>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, coalesce(note,'') FROM worldbooks ORDER BY created_at;";

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new WorldBook(reader.GetString(0), reader.GetString(1), reader.GetString(2)));
        }

        return list;
    }

    /// <summary>
    /// 从某条消息处开分支：把这句及它之前的所有消息复制到一条新对话。
    /// 不动 messages 里的 parent_id——分支按「对话」切，不是在同一对话里长树。
    /// </summary>
    public string ForkChat(string sourceChatId, string upToMessageId, string title)
    {
        var newChatId = CreateChat(
            GetChatCharacterId(sourceChatId) ?? "",
            title);

        using var conn = Open();
        using var tx = conn.BeginTransaction();

        // 找出分界：created_at 之外还要 rowid——
        // 同一毫秒写入的几条消息 created_at 相同，只比时间会把目标之后的也复制过来
        long cutAt;
        long cutRow;
        using (var find = conn.CreateCommand())
        {
            find.Transaction = tx;
            find.CommandText = "SELECT created_at, rowid FROM messages WHERE id=$id;";
            find.Parameters.AddWithValue("$id", upToMessageId);
            using var reader = find.ExecuteReader();
            if (!reader.Read())
            {
                reader.Close();
                tx.Rollback();
                return newChatId;
            }

            cutAt = reader.GetInt64(0);
            cutRow = reader.GetInt64(1);
        }

        using (var copy = conn.CreateCommand())
        {
            copy.Transaction = tx;
            copy.CommandText = @"
INSERT INTO messages (id, chat_id, role, content, parent_id, created_at, usage)
SELECT lower(hex(randomblob(16))), $new, role, content, NULL, created_at, usage
FROM messages
WHERE chat_id = $src AND (created_at < $cut OR (created_at = $cut AND rowid <= $row))
ORDER BY created_at, rowid;";
            copy.Parameters.AddWithValue("$new", newChatId);
            copy.Parameters.AddWithValue("$src", sourceChatId);
            copy.Parameters.AddWithValue("$cut", cutAt);
            copy.Parameters.AddWithValue("$row", cutRow);
            copy.ExecuteNonQuery();
        }

        using (var stamp = conn.CreateCommand())
        {
            stamp.Transaction = tx;
            stamp.CommandText = "UPDATE chats SET last_message_at = (SELECT MAX(created_at) FROM messages WHERE chat_id=$new) WHERE id=$new;";
            stamp.Parameters.AddWithValue("$new", newChatId);
            stamp.ExecuteNonQuery();
        }

        tx.Commit();
        return newChatId;
    }
    public string SaveWorldBook(WorldBook book)
    {
        var id = string.IsNullOrWhiteSpace(book.Id) ? Guid.NewGuid().ToString("N") : book.Id;

        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            INSERT INTO worldbooks(id, name, note, created_at) VALUES($id, $name, $note, $t)
            ON CONFLICT(id) DO UPDATE SET name=$name, note=$note;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$name", book.Name);
        cmd.Parameters.AddWithValue("$note", book.Note ?? "");
        cmd.Parameters.AddWithValue("$t", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        cmd.ExecuteNonQuery();

        return id;
    }

    public void DeleteWorldBook(string id)
    {
        using var conn = Open();
        using var tx = conn.BeginTransaction();

        foreach (var sql in new[]
        {
            "DELETE FROM world_entries WHERE book_id=$id;",
            "DELETE FROM character_worldbooks WHERE book_id=$id;",
            "DELETE FROM worldbooks WHERE id=$id;"
        })
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    public List<WorldEntry> GetWorldEntries(string bookId)
    {
        var list = new List<WorldEntry>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT id, keys, content, enabled, always, priority, position FROM world_entries
            WHERE book_id=$b ORDER BY priority DESC, created_at;";
        cmd.Parameters.AddWithValue("$b", bookId);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new WorldEntry(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3) == 1,
                reader.GetInt32(4) == 1,
                reader.GetInt32(5)));
        }

        return list;
    }

    public string SaveWorldEntry(string bookId, WorldEntry entry)
    {
        var id = string.IsNullOrWhiteSpace(entry.Id) ? Guid.NewGuid().ToString("N") : entry.Id;

        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            INSERT INTO world_entries(id, book_id, keys, content, enabled, always, priority, position, created_at)
            VALUES($id, $book, $keys, $content, $en, $always, $prio, $pos, $t)
            ON CONFLICT(id) DO UPDATE SET keys=$keys, content=$content, enabled=$en, always=$always, priority=$prio, position=$pos;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$book", bookId);
        cmd.Parameters.AddWithValue("$keys", entry.Keys);
        cmd.Parameters.AddWithValue("$content", entry.Content);
        cmd.Parameters.AddWithValue("$en", entry.Enabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$always", entry.Always ? 1 : 0);
        cmd.Parameters.AddWithValue("$prio", entry.Priority);
        cmd.Parameters.AddWithValue("$pos", entry.Position);
        cmd.Parameters.AddWithValue("$t", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        cmd.ExecuteNonQuery();

        return id;
    }

    public void DeleteWorldEntry(string id)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM world_entries WHERE id=$id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public List<string> GetBoundWorldBooks(string characterId)
    {
        var list = new List<string>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT book_id FROM character_worldbooks WHERE character_id=$c;";
        cmd.Parameters.AddWithValue("$c", characterId);

        using var reader = cmd.ExecuteReader();
        while (reader.Read()) { list.Add(reader.GetString(0)); }

        return list;
    }

    public void SetBoundWorldBooks(string characterId, IEnumerable<string> bookIds)
    {
        using var conn = Open();
        using var tx = conn.BeginTransaction();

        using (var del = conn.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM character_worldbooks WHERE character_id=$c;";
            del.Parameters.AddWithValue("$c", characterId);
            del.ExecuteNonQuery();
        }

        foreach (var bookId in bookIds)
        {
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR IGNORE INTO character_worldbooks(character_id, book_id) VALUES($c, $b);";
            cmd.Parameters.AddWithValue("$c", characterId);
            cmd.Parameters.AddWithValue("$b", bookId);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    /// <summary>取某角色绑定的所有条目（只回已启用的）。</summary>
    public List<(string BookName, WorldEntry Entry)> GetActiveWorldEntries(string characterId)
    {
        var list = new List<(string, WorldEntry)>();

        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT b.name, e.id, e.keys, e.content, e.enabled, e.always, e.priority, e.position
            FROM world_entries e
            JOIN worldbooks b ON b.id = e.book_id
            JOIN character_worldbooks cw ON cw.book_id = e.book_id
            WHERE cw.character_id = $c AND e.enabled = 1
            ORDER BY e.priority DESC, e.created_at;";
        cmd.Parameters.AddWithValue("$c", characterId);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add((reader.GetString(0), new WorldEntry(
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetInt32(4) == 1,
                reader.GetInt32(5) == 1,
                reader.GetInt32(6),
                reader.GetInt32(7))));
        }


        return list;
    }

    // ── 身份（用户自己的人设）────────────────────────

    public List<Persona> GetPersonas()
    {
        var list = new List<Persona>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, description, is_default, avatar_path FROM personas ORDER BY is_default DESC, created_at;";

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new Persona(
                reader.GetString(0),
                reader.GetString(1),
                reader.IsDBNull(2) ? "" : reader.GetString(2),
                reader.IsDBNull(4) ? "" : reader.GetString(4),
                reader.GetInt32(3) == 1));
        }

        return list;
    }

    public Persona? GetDefaultPersona()
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, description, is_default, avatar_path FROM personas ORDER BY is_default DESC, created_at LIMIT 1;";

        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return new Persona(
            reader.GetString(0),
            reader.GetString(1),
            reader.IsDBNull(2) ? "" : reader.GetString(2),
            reader.IsDBNull(4) ? "" : reader.GetString(4),
            reader.GetInt32(3) == 1);
    }

    public string SavePersona(Persona persona)
    {
        var id = string.IsNullOrWhiteSpace(persona.Id) ? Guid.NewGuid().ToString("N") : persona.Id;

        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            INSERT INTO personas(id, name, description, avatar_path, is_default, created_at)
            VALUES($id, $name, $desc, $avatar, $def, $t)
            ON CONFLICT(id) DO UPDATE SET name=$name, description=$desc,
                avatar_path=coalesce($avatar, avatar_path), is_default=$def;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$name", persona.Name);
        cmd.Parameters.AddWithValue("$desc", persona.Description ?? "");
        cmd.Parameters.AddWithValue("$avatar",
            string.IsNullOrWhiteSpace(persona.AvatarPath) ? DBNull.Value : persona.AvatarPath);
        cmd.Parameters.AddWithValue("$def", persona.IsDefault ? 1 : 0);
        cmd.Parameters.AddWithValue("$t", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        cmd.ExecuteNonQuery();

        if (persona.IsDefault)
        {
            SetDefaultPersona(id);
        }

        return id;
    }

    public void SetDefaultPersona(string id)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE personas SET is_default = CASE WHEN id=$id THEN 1 ELSE 0 END;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public void DeletePersona(string id)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM personas WHERE id=$id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public int CountPersonas()
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM personas;";
        return Convert.ToInt32(cmd.ExecuteScalar() ?? 0);
    }
    // ── 记忆 ────────────────────────────────────────────────────────────
    // chat_id 为空 = 角色级（所有对话共享）；有值 = 只在那条对话里生效。

    public List<MemoryItem> GetMemories(string characterId)
    {
        var list = new List<MemoryItem>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, character_id, chat_id, content, pinned, enabled, coalesce(source,''),
                   created_at, updated_at, source_message_id
            FROM memories WHERE character_id = $c
            ORDER BY pinned DESC, created_at DESC;
            """;
        cmd.Parameters.AddWithValue("$c", characterId);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new MemoryItem(
                reader.GetString(0),
                reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.GetString(3),
                reader.GetInt32(4) != 0,
                reader.GetInt32(5) != 0,
                reader.GetString(6),
                reader.GetInt64(7),
                reader.GetInt64(8),
                reader.IsDBNull(9) ? null : reader.GetString(9)));
        }

        return list;
    }

    /// <summary>Id 为空就新建，回传实际 Id。</summary>
    public string SaveMemory(MemoryItem item)
    {
        var id = string.IsNullOrWhiteSpace(item.Id) ? Guid.NewGuid().ToString("N") : item.Id;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO memories(id, character_id, chat_id, content, pinned, enabled, source,
                                 source_message_id, created_at, updated_at)
            VALUES($id, $c, $chat, $content, $pinned, $enabled, $source, $srcmsg, $created, $updated)
            ON CONFLICT(id) DO UPDATE SET
                content = $content, pinned = $pinned, enabled = $enabled,
                chat_id = $chat, source = $source, source_message_id = $srcmsg, updated_at = $updated;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$c", item.CharacterId);
        cmd.Parameters.AddWithValue("$chat", (object?)item.ChatId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$content", item.Content);
        cmd.Parameters.AddWithValue("$pinned", item.Pinned ? 1 : 0);
        cmd.Parameters.AddWithValue("$enabled", item.Enabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$source", item.Source);
        cmd.Parameters.AddWithValue("$srcmsg", (object?)item.SourceMessageId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$created", item.CreatedAt == 0 ? now : item.CreatedAt);
        cmd.Parameters.AddWithValue("$updated", now);
        cmd.ExecuteNonQuery();
        return id;
    }

    public void DeleteMemory(string id)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM memories WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    /// <summary>某条对话最近一次整理时，对话里有多少条消息（用来判断要不要再整理）。</summary>
    public int GetMemoryMark(string chatId)
    {
        var raw = GetSetting("memmark_" + chatId);
        return int.TryParse(raw, out var n) ? n : 0;
    }

    /// <summary>上次整理到的最后一条消息 id。消息被删了会找不到，调用端要从头重来。</summary>
    public string GetMemoryMarkId(string chatId) => GetSetting("memmark_id_" + chatId) ?? "";

    public void SetMemoryMarkId(string chatId, string messageId) =>
        SetSetting("memmark_id_" + chatId, messageId);
    public void SetMemoryMark(string chatId, int messageCount) =>
        SetSetting("memmark_" + chatId, messageCount.ToString());
    /// <summary>读敏感设定（API Key 等）：资料库里是密文，这里解密後回传明文。</summary>
    public string GetSecret(string key) => Services.SecretStore.Unprotect(GetSetting(key));

    /// <summary>写敏感设定：明文进来，密文存档。</summary>
    public void SetSecret(string key, string plain) => SetSetting(key, Services.SecretStore.Protect(plain));

    /// <summary>把旧的明文设定就地加密（只做一次，之後就是密文）。</summary>
    public void MigrateSecrets()
    {
        var changed = false;

        foreach (var key in new[] { "api_key", "provider_presets" })
        {
            var raw = GetSetting(key) ?? "";
            if (raw.Length == 0 || Services.SecretStore.IsProtected(raw))
            {
                continue;
            }

            SetSecret(key, raw);
            changed = true;
        }

        if (changed)
        {
            PurgePlaintextRemnants();
        }
    }

    /// <summary>
    /// 加密只改写「资料列」，旧明文还可能留在 WAL 与已删除的页里。
    /// checkpoint + VACUUM 才能真的从磁碟抹掉。
    /// </summary>
    /// <summary>旧库补 source_message_id：没有这一列的话，记忆追溯不到是哪条消息来的。</summary>
    private void EnsureMemorySourceColumn(SqliteConnection conn)
    {
        using var check = conn.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM pragma_table_info('memories') WHERE name = 'source_message_id';";
        var exists = Convert.ToInt64(check.ExecuteScalar() ?? 0L) > 0;

        if (exists)
        {
            return;
        }

        using var alter = conn.CreateCommand();
        alter.CommandText = "ALTER TABLE memories ADD COLUMN source_message_id TEXT;";
        alter.ExecuteNonQuery();
    }
    private void PurgePlaintextRemnants()
    {
        using var conn = Open();

        using (var wal = conn.CreateCommand())
        {
            wal.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            wal.ExecuteNonQuery();
        }

        using (var vacuum = conn.CreateCommand())
        {
            vacuum.CommandText = "VACUUM;";
            vacuum.ExecuteNonQuery();
        }

        // VACUUM 的结果会先进 WAL，再 checkpoint 一次才真的落回主档
        using (var wal2 = conn.CreateCommand())
        {
            wal2.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            wal2.ExecuteNonQuery();
        }
    }
    public void SetSetting(string key, string value)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO settings(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v;";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }

    public void RemoveSetting(string key)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM settings WHERE key=$k;";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.ExecuteNonQuery();
    }

    public string? GetSetting(string key)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE key=$k LIMIT 1;";
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteScalar() as string;
    }

    /// <summary>左侧角色栏用的摘要；置顶的排最前面。</summary>
    public List<CharacterSummary> GetCharacterSummaries()
    {
        var list = new List<CharacterSummary>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        // 排序刻意只看 pinned 与「角色本身的建立时间」。
        // 之前用「最后消息时间」排，结果开一条新对话（塞入开场白）就把角色顶到最上面，
        // 用户看到的是「卡片会乱跳」。时间仍然显示，只是不参与排序。
        cmd.CommandText = """
            SELECT c.id, c.name, c.avatar_path, c.pinned,
                   coalesce((SELECT max(m.created_at)
                             FROM messages m JOIN chats ch ON m.chat_id = ch.id
                             WHERE ch.character_id = c.id), c.created_at) AS last_at,
                   c.created_at
            FROM characters c
            ORDER BY c.pinned DESC, c.created_at DESC, c.name;
            """;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var id = r.GetString(0);
            var name = r.GetString(1);
            var avatar = r.IsDBNull(2) ? "" : r.GetString(2);
            var pinned = !r.IsDBNull(3) && r.GetInt64(3) != 0;
            var lastAt = r.IsDBNull(4) ? 0L : r.GetInt64(4);
            list.Add(new CharacterSummary(
                id,
                name,
                avatar,
                name.Length > 0 ? name[..1] : "?",
                lastAt,
                pinned));
        }

        return list;
    }

    /// <summary>只换头像：更新 characters.avatar_path 与 assets 记录，其他栏位不动。</summary>
    public void UpdateCharacterAvatar(string id, string path, int bytes)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        using var conn = Open();
        using var tx = conn.BeginTransaction();

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE characters SET avatar_path=$p, updated_at=$t WHERE id=$id;";
            cmd.Parameters.AddWithValue("$p", path);
            cmd.Parameters.AddWithValue("$t", now);
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = @"
                INSERT INTO assets(id,kind,path,bytes,created_at) VALUES($id,'avatar',$path,$bytes,$created)
                ON CONFLICT(id) DO UPDATE SET path=$path, bytes=$bytes;";
            cmd.Parameters.AddWithValue("$id", id + ":avatar");
            cmd.Parameters.AddWithValue("$path", path);
            cmd.Parameters.AddWithValue("$bytes", bytes);
            cmd.Parameters.AddWithValue("$created", now);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }
    /// <summary>只改名字，卡的其他内容不动。</summary>
    public void RenameCharacter(string id, string name)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE characters SET name=$n, updated_at=$t WHERE id=$id;";
        cmd.Parameters.AddWithValue("$n", name);
        cmd.Parameters.AddWithValue("$t", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    /// <summary>人物设定面板按下储存时，把可编辑的栏位整批写回。</summary>
    public void UpdateCharacter(CharacterRecord c)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE characters SET
                name=$name, description=$desc, personality=$pers, scenario=$scen,
                first_mes=$first, mes_example=$example, raw_json=$raw, updated_at=$updated
            WHERE id=$id;
            """;
        cmd.Parameters.AddWithValue("$name", c.Name);
        cmd.Parameters.AddWithValue("$desc", c.Description);
        cmd.Parameters.AddWithValue("$pers", c.Personality);
        cmd.Parameters.AddWithValue("$scen", c.Scenario);
        cmd.Parameters.AddWithValue("$first", c.FirstMessage);
        cmd.Parameters.AddWithValue("$example", c.ExampleDialogue);
        cmd.Parameters.AddWithValue("$raw", c.RawJson);
        cmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        cmd.Parameters.AddWithValue("$id", c.Id);
        cmd.ExecuteNonQuery();
    }

    /// <summary>清掉一条对话串里的所有消息（角色本身保留）。</summary>
    public void ClearChat(string chatId)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM messages WHERE chat_id=$c;";
        cmd.Parameters.AddWithValue("$c", chatId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>删角色连同它的对话；呼叫前务必确认过。</summary>
    public void DeleteCharacter(string id)
    {
        using var conn = Open();
        using var tx = conn.BeginTransaction();

        using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                DELETE FROM messages WHERE chat_id IN (SELECT id FROM chats WHERE character_id = $id);
                DELETE FROM chats WHERE character_id = $id;
                DELETE FROM assets WHERE id = $avatarId;
                DELETE FROM characters WHERE id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$avatarId", id + ":avatar");
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }
}

public record CharacterSummary(
    string Id,
    string Name,
    string AvatarPath,
    string Initial,
    long LastAt,
    bool Pinned)
{
    public string TimeLabel => LastAt <= 0
        ? ""
        : DateTimeOffset.FromUnixTimeMilliseconds(LastAt).LocalDateTime.ToString("MM-dd HH:mm");

    /// <summary>置顶的在时间前面加一个小记号。</summary>
    public string TimeLabelWithPin => Pinned ? "??" : TimeLabel;
}

public record ChatSummary(string Id, string Title, long LastAt, int MessageCount)
{
    public string TimeLabel => LastAt <= 0
        ? ""
        : DateTimeOffset.FromUnixTimeMilliseconds(LastAt).LocalDateTime.ToString("MM-dd HH:mm");

    /// <summary>画面上显示的名字：有标题用标题，没有就用「新对话」。</summary>
    public string Display => string.IsNullOrWhiteSpace(Title) ? Localization.Loc.Instance.T("NewChat") : Title;
}
