using System.Globalization;
using System.Text;

using AnWaImapArchiver.Core.Mail;

using Microsoft.Data.Sqlite;

namespace AnWaImapArchiver.Core.Archive;

/// <summary>A mail folder in the index. <c>Path</c> holds the names from the root to the folder.</summary>
public sealed record IndexedFolder(long Id, string AccountIdentity, string FullName, IReadOnlyList<string> Path);

/// <summary>An archived message in the index. <c>Path</c> is relative to the archive folder.</summary>
public sealed record IndexedMessage(
    long Id,
    long FolderId,
    string FolderName,
    string Path,
    string Sha256,
    string? MessageId,
    string Subject,
    string Sender,
    DateTimeOffset Date,
    long Size,
    bool HasAttachments,
    string Recipients);

/// <summary>A search. Empty text finds all messages.</summary>
public sealed record SearchRequest(string Text = "", string? AccountIdentity = null, long? FolderId = null, bool OnlyWithAttachments = false, int Limit = 500,
    IReadOnlyCollection<long>? FolderIds = null);

/// <summary>Matches, newest first and at most <see cref="SearchRequest.Limit"/>, and the number of all matches.</summary>
public sealed record SearchResult(IReadOnlyList<IndexedMessage> Messages, int TotalCount);

/// <summary>Number of messages and bytes in the archive.</summary>
public sealed record ArchiveTotals(long Messages, long Bytes);

/// <summary>
/// SQLite index of the archive for the full-text search and for the server messages that are already archived. It lives
/// on the local disk, because SQLite is not safe on network or synchronised folders, and can always be rebuilt from
/// the archive. Every member opens its own pooled connection, so that searching works while a run is writing.
/// </summary>
public sealed class ArchiveIndex
{
    private const int SchemaVersion = 2;
    private const int MaxIndexedBody = 500_000;

    private const string MessageColumns = "m.id, m.folder_id, f.name, m.path, m.sha256, m.message_id, m.subject, m.sender, m.date, m.size, m.has_attachments, m.recipients";

    private readonly string _connectionString;

    public ArchiveIndex(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true, DefaultTimeout = 30 }.ToString();
        using SqliteConnection connection = Open();
        long version = (long)Command(connection, "PRAGMA user_version").ExecuteScalar()!;
        if (version != SchemaVersion)
        {
            CreateSchema(connection);
            NeedsRebuild = true;
        }
        else
        {
            NeedsRebuild = (long)Command(connection, "SELECT count(*) FROM state WHERE complete = 1").ExecuteScalar()! == 0;
        }
    }

    /// <summary>True for a new index and after an interrupted rebuild, until <see cref="MarkComplete"/>.</summary>
    public bool NeedsRebuild { get; private set; }

    public void MarkComplete()
    {
        using SqliteConnection connection = Open();
        Command(connection, "INSERT INTO state(complete) VALUES (1)").ExecuteNonQuery();
        NeedsRebuild = false;
    }

    /// <summary>Lets the next start rebuild the index unless <see cref="MarkComplete"/> follows.</summary>
    public void MarkIncomplete()
    {
        using SqliteConnection connection = Open();
        Command(connection, "DELETE FROM state").ExecuteNonQuery();
    }

    /// <summary>Empties the index before a rebuild.</summary>
    public void Clear()
    {
        using SqliteConnection connection = Open();
        CreateSchema(connection);
        NeedsRebuild = true;
    }

    public long GetOrAddFolder(string accountIdentity, string fullName)
    {
        using SqliteConnection connection = Open();
        Command(connection, "INSERT OR IGNORE INTO folders(account, name) VALUES ($account, $name)", ("$account", accountIdentity), ("$name", fullName)).ExecuteNonQuery();
        return (long)Command(connection, "SELECT id FROM folders WHERE account = $account AND name = $name", ("$account", accountIdentity), ("$name", fullName)).ExecuteScalar()!;
    }

    public IReadOnlyList<IndexedFolder> GetFolders()
    {
        using SqliteConnection connection = Open();
        using SqliteDataReader reader = Command(connection, "SELECT f.id, f.account, f.name, (SELECT m.path FROM messages m WHERE m.folder_id = f.id LIMIT 1) FROM folders f ORDER BY f.account, f.name COLLATE NOCASE").ExecuteReader();
        var result = new List<IndexedFolder>();
        while (reader.Read())
        {
            // A file lies in <account>\<folder>\<subfolder>, one level for every name of the folder.
            int depth = reader.IsDBNull(3) ? 1 : reader.GetString(3).Split('\\', '/').Length - 2;
            string name = reader.GetString(2);
            result.Add(new IndexedFolder(reader.GetInt64(0), reader.GetString(1), name, FolderTree.Split(name, depth)));
        }

        return result;
    }

    /// <summary>Server messages of a folder that are archived: UID and message in the index.</summary>
    public IReadOnlyDictionary<uint, long> GetArchivedUids(long folderId, uint uidValidity)
    {
        using SqliteConnection connection = Open();
        using SqliteDataReader reader = Command(connection, "SELECT uid, message FROM uids WHERE folder_id = $folder AND uid_validity = $validity",
            ("$folder", folderId), ("$validity", (long)uidValidity)).ExecuteReader();
        var result = new Dictionary<uint, long>();
        while (reader.Read())
        {
            result.Add((uint)reader.GetInt64(0), reader.GetInt64(1));
        }

        return result;
    }

    /// <summary>Adds a message, optionally with the server message it was loaded from; returns its number.</summary>
    public long Add(long folderId, string path, string sha256, long size, DateTimeOffset date, MessageContent content, MessageOrigin? origin)
    {
        ArgumentNullException.ThrowIfNull(content);
        using SqliteConnection connection = Open();
        using SqliteTransaction transaction = connection.BeginTransaction();
        string attachments = string.Join('\n', content.Attachments.Select(a => a.FileName));
        long id = (long)Command(connection, """
            INSERT INTO messages(folder_id, path, sha256, message_id, subject, sender, date, size, has_attachments, recipients)
            VALUES ($folder, $path, $sha256, $messageId, $subject, $sender, $date, $size, $attachments, $recipients) RETURNING id
            """,
            ("$folder", folderId), ("$path", path), ("$sha256", sha256), ("$messageId", content.MessageId), ("$subject", content.Subject),
            ("$sender", content.Sender), ("$date", date.ToUnixTimeSeconds()), ("$size", size), ("$attachments", content.Attachments.Count > 0 ? 1 : 0), ("$recipients", content.Recipients)).ExecuteScalar()!;
        string body = content.Body.Length > MaxIndexedBody ? content.Body[..MaxIndexedBody] : content.Body;
        Command(connection, "INSERT INTO search(rowid, subject, sender, recipients, body, attachments) VALUES ($id, $subject, $sender, $recipients, $body, $attachments)",
            ("$id", id), ("$subject", content.Subject), ("$sender", content.Sender), ("$recipients", content.Recipients), ("$body", body), ("$attachments", attachments)).ExecuteNonQuery();
        if (origin is not null)
        {
            Link(connection, folderId, origin.UidValidity, origin.Uid, id);
        }

        transaction.Commit();
        return id;
    }

    /// <summary>Records that a server message is archived as an existing message.</summary>
    public void LinkUid(long folderId, uint uidValidity, uint uid, long messageId)
    {
        using SqliteConnection connection = Open();
        Link(connection, folderId, uidValidity, uid, messageId);
    }

    /// <summary>The server messages of a folder that the messages now in this folder were loaded from, by message.</summary>
    public ILookup<long, MessageLocation> GetOrigins(long folderId)
    {
        using SqliteConnection connection = Open();
        using SqliteDataReader reader = Command(connection, "SELECT u.message, u.uid_validity, u.uid FROM uids u JOIN messages m ON m.id = u.message WHERE u.folder_id = $folder AND m.folder_id = $folder",
            ("$folder", folderId)).ExecuteReader();
        var result = new List<(long Message, MessageLocation Origin)>();
        while (reader.Read())
        {
            result.Add((reader.GetInt64(0), new MessageLocation((uint)reader.GetInt64(1), (uint)reader.GetInt64(2))));
        }

        return result.ToLookup(r => r.Message, r => r.Origin);
    }

    /// <summary>Puts a message into another folder. It stays the archived copy of its server messages.</summary>
    public void Move(long messageId, long folderId, string path)
    {
        using SqliteConnection connection = Open();
        Command(connection, "UPDATE messages SET folder_id = $folder, path = $path WHERE id = $id", ("$id", messageId), ("$folder", folderId), ("$path", path)).ExecuteNonQuery();
    }

    /// <summary>Forgets which server messages a message was loaded from, so that the next run loads it again.</summary>
    public void UnlinkUids(long messageId)
    {
        using SqliteConnection connection = Open();
        Command(connection, "DELETE FROM uids WHERE message = $id", ("$id", messageId)).ExecuteNonQuery();
    }

    public void Remove(long messageId)
    {
        using SqliteConnection connection = Open();
        using SqliteTransaction transaction = connection.BeginTransaction();
        Command(connection, "DELETE FROM search WHERE rowid = $id", ("$id", messageId)).ExecuteNonQuery();
        Command(connection, "DELETE FROM messages WHERE id = $id", ("$id", messageId)).ExecuteNonQuery();
        transaction.Commit();
    }

    public IndexedMessage? Get(long messageId) => Query("WHERE m.id = $id", ("$id", messageId)).FirstOrDefault();

    /// <summary>A message of the folder with the same content, or null.</summary>
    public IndexedMessage? FindByHash(long folderId, string sha256) =>
        Query("WHERE m.folder_id = $folder AND m.sha256 = $sha256", ("$folder", folderId), ("$sha256", sha256)).FirstOrDefault();

    /// <summary>A message of the whole archive with the same content, or null.</summary>
    public IndexedMessage? FindByHash(string sha256) => Query("WHERE m.sha256 = $sha256 LIMIT 1", ("$sha256", sha256)).FirstOrDefault();

    public IReadOnlyList<IndexedMessage> GetAll() => Query("ORDER BY m.path");

    /// <summary>Numbers and sizes of the messages by folder.</summary>
    public IReadOnlyDictionary<long, Dictionary<long, long>> GetSizesByFolder(string? accountIdentity)
    {
        using SqliteConnection connection = Open();
        using SqliteDataReader reader = Command(connection, "SELECT m.folder_id, m.id, m.size FROM messages m JOIN folders f ON f.id = m.folder_id WHERE $account IS NULL OR f.account = $account",
            ("$account", accountIdentity)).ExecuteReader();
        var result = new Dictionary<long, Dictionary<long, long>>();
        while (reader.Read())
        {
            long folder = reader.GetInt64(0);
            if (!result.TryGetValue(folder, out Dictionary<long, long>? sizes))
            {
                result.Add(folder, sizes = []);
            }

            sizes.Add(reader.GetInt64(1), reader.GetInt64(2));
        }

        return result;
    }

    public ArchiveTotals GetTotals()
    {
        using SqliteConnection connection = Open();
        using SqliteDataReader reader = Command(connection, "SELECT count(*), coalesce(sum(size), 0) FROM messages").ExecuteReader();
        reader.Read();
        return new ArchiveTotals(reader.GetInt64(0), reader.GetInt64(1));
    }

    public SearchResult Search(SearchRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var conditions = new List<string>();
        var parameters = new List<(string, object?)>();
        if (ToMatchExpression(request.Text) is { } match)
        {
            conditions.Add("m.id IN (SELECT rowid FROM search WHERE search MATCH $match)");
            parameters.Add(("$match", match));
        }
        else if (!string.IsNullOrWhiteSpace(request.Text))
        {
            return new SearchResult([], 0);
        }

        if (request.AccountIdentity is not null)
        {
            conditions.Add("f.account = $account");
            parameters.Add(("$account", request.AccountIdentity));
        }

        if (request.FolderId is not null)
        {
            conditions.Add("m.folder_id = $folder");
            parameters.Add(("$folder", request.FolderId));
        }

        if (request.FolderIds is not null)
        {
            conditions.Add("m.folder_id IN (SELECT value FROM json_each($folders))");
            parameters.Add(("$folders", $"[{string.Join(',', request.FolderIds)}]"));
        }

        if (request.OnlyWithAttachments)
        {
            conditions.Add("m.has_attachments = 1");
        }

        string where = conditions.Count == 0 ? string.Empty : "WHERE " + string.Join(" AND ", conditions);
        int total;
        using (SqliteConnection connection = Open())
        {
            total = Convert.ToInt32(Command(connection, $"SELECT count(*) FROM messages m JOIN folders f ON f.id = m.folder_id {where}", [.. parameters]).ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        parameters.Add(("$limit", request.Limit));
        return new SearchResult(Query($"{where} ORDER BY m.date DESC, m.id DESC LIMIT $limit", [.. parameters]), total);
    }

    /// <summary>
    /// Turns user text into an FTS5 expression: all words must occur, each as the beginning of a word. Characters with
    /// a meaning in FTS5 are separators, so that no input is a syntax error. Null when the text has no word.
    /// </summary>
    internal static string? ToMatchExpression(string text)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        foreach (char c in text + " ")
        {
            if (char.IsLetterOrDigit(c) || char.IsSurrogate(c) || char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark)
            {
                word.Append(c);
            }
            else if (word.Length > 0)
            {
                words.Add($"\"{word}\"*");
                word.Clear();
            }
        }

        return words.Count == 0 ? null : string.Join(' ', words);
    }

    private static void Link(SqliteConnection connection, long folderId, uint uidValidity, uint uid, long messageId) =>
        Command(connection, "INSERT OR REPLACE INTO uids(folder_id, uid_validity, uid, message) VALUES ($folder, $validity, $uid, $message)",
            ("$folder", folderId), ("$validity", (long)uidValidity), ("$uid", (long)uid), ("$message", messageId)).ExecuteNonQuery();

    private List<IndexedMessage> Query(string clause, params (string Name, object? Value)[] parameters)
    {
        using SqliteConnection connection = Open();
        using SqliteDataReader reader = Command(connection, $"SELECT {MessageColumns} FROM messages m JOIN folders f ON f.id = m.folder_id {clause}", parameters).ExecuteReader();
        var result = new List<IndexedMessage>();
        while (reader.Read())
        {
            result.Add(new IndexedMessage(reader.GetInt64(0), reader.GetInt64(1), reader.GetString(2), reader.GetString(3), reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetString(6), reader.GetString(7),
                DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(8)), reader.GetInt64(9), reader.GetInt64(10) != 0, reader.GetString(11)));
        }

        return result;
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        Command(connection, "PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL;").ExecuteNonQuery();
        return connection;
    }

    private static SqliteCommand Command(SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        foreach ((string name, object? value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }

    private static void CreateSchema(SqliteConnection connection)
    {
        using SqliteTransaction transaction = connection.BeginTransaction();
        Command(connection, $"""
            DROP TABLE IF EXISTS uids;
            DROP TABLE IF EXISTS search;
            DROP TABLE IF EXISTS messages;
            DROP TABLE IF EXISTS folders;
            DROP TABLE IF EXISTS state;
            CREATE TABLE state(complete INTEGER NOT NULL);
            CREATE TABLE folders(
                id INTEGER PRIMARY KEY,
                account TEXT NOT NULL,
                name TEXT NOT NULL,
                UNIQUE(account, name));
            CREATE TABLE messages(
                id INTEGER PRIMARY KEY,
                folder_id INTEGER NOT NULL REFERENCES folders(id),
                path TEXT NOT NULL UNIQUE COLLATE NOCASE,
                sha256 TEXT NOT NULL,
                message_id TEXT,
                subject TEXT NOT NULL,
                sender TEXT NOT NULL,
                date INTEGER NOT NULL,
                size INTEGER NOT NULL,
                has_attachments INTEGER NOT NULL,
                recipients TEXT NOT NULL);
            CREATE INDEX messages_hash ON messages(folder_id, sha256);
            CREATE INDEX messages_sha ON messages(sha256);
            CREATE INDEX messages_date ON messages(date);
            CREATE TABLE uids(
                folder_id INTEGER NOT NULL REFERENCES folders(id),
                uid_validity INTEGER NOT NULL,
                uid INTEGER NOT NULL,
                message INTEGER NOT NULL REFERENCES messages(id) ON DELETE CASCADE,
                PRIMARY KEY(folder_id, uid_validity, uid)) WITHOUT ROWID;
            CREATE INDEX uids_message ON uids(message);
            CREATE VIRTUAL TABLE search USING fts5(subject, sender, recipients, body, attachments,
                content='', contentless_delete=1, tokenize="unicode61 remove_diacritics 2");
            PRAGMA user_version = {SchemaVersion};
            """).ExecuteNonQuery();
        transaction.Commit();
    }
}
