using Microsoft.Data.Sqlite;

sealed class Archive(string root)
{
    public string Root => root;

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(root, "archive.db"),
            Mode = SqliteOpenMode.ReadOnly
        }.ToString());
        try
        {
            db.Open();
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    public void Verify()
    {
        using var db = Open();
        using var sql = db.CreateCommand();
        sql.CommandText = """
            SELECT uid, quoted, media_path FROM messages LIMIT 0;
            SELECT talker, msg_count FROM sessions LIMIT 0;
            SELECT id, status FROM media LIMIT 0;
            SELECT uid FROM msg_fts LIMIT 0;
            """;
        sql.ExecuteNonQuery();
    }

    public List<Session> Sessions()
    {
        using var db = Open();
        using var sql = db.CreateCommand();
        sql.CommandText = """
            SELECT s.talker, coalesce(nullif(s.name,''), s.talker), s.msg_count, s.last_ts,
                   coalesce(m.kind,''), coalesce(substr(m.text,1,120),''),
                   coalesce(m.sender_name,''), coalesce(m.is_self,0), coalesce(m.sender,'')
            FROM sessions s
            LEFT JOIN messages m ON m.rowid = (
                SELECT rowid FROM messages WHERE talker = s.talker AND ts = s.last_ts ORDER BY rowid DESC LIMIT 1
            )
            ORDER BY s.last_ts DESC, s.talker
            """;
        using var rows = sql.ExecuteReader();
        var result = new List<Session>();
        while (rows.Read())
            result.Add(new(rows.GetString(0), rows.GetString(1), rows.GetInt64(2), rows.GetInt64(3),
                rows.GetString(4), rows.GetString(5), rows.GetString(6), rows.GetBoolean(7), rows.GetString(8)));
        return result;
    }

    private const string MessageColumns = """
        m.uid, m.talker, coalesce(nullif(s.name,''), nullif(m.talker_name,''), m.talker),
        coalesce(m.sender,''), coalesce(m.sender_name,''), coalesce(m.is_self,0),
        m.ts, m.rowid, coalesce(m.kind,''), coalesce(m.text,''), coalesce(m.url,''),
        coalesce(m.quoted,''), coalesce(m.media_path,''), coalesce(a.status,'')
        """;
    private const string MessageJoins = """
        LEFT JOIN sessions s ON s.talker = m.talker
        LEFT JOIN media a ON a.id = m.uid
        """;

    public Page Messages(string talker, Cursor? cursor, bool inclusive, int limit)
    {
        using var db = Open();
        using var sql = db.CreateCommand();
        sql.CommandText = $"""
            SELECT {MessageColumns} FROM messages m {MessageJoins}
            WHERE m.talker = $talker {CursorCondition(cursor, inclusive)}
            ORDER BY m.ts DESC, m.rowid DESC LIMIT $limit
            """;
        sql.Parameters.AddWithValue("$talker", talker);
        return ReadPage(sql, cursor, limit, chronological: true);
    }

    public Page Search(string query, Cursor? cursor, int limit)
    {
        using var db = Open();
        using var sql = db.CreateCommand();
        var useIndex = query.EnumerateRunes().Count() >= 3;
        // A quoted FTS phrase treats punctuation and operators as literal search text.
        var source = useIndex ? "msg_fts JOIN messages m ON m.uid = msg_fts.uid" : "messages m";
        var filter = useIndex ? "msg_fts.text MATCH $query" : "instr(lower(m.text), lower($query)) > 0";
        sql.CommandText = $"""
            SELECT {MessageColumns} FROM {source} {MessageJoins}
            WHERE {filter} {CursorCondition(cursor, false)}
            ORDER BY m.ts DESC, m.rowid DESC LIMIT $limit
            """;
        sql.Parameters.AddWithValue("$query", useIndex ? $"\"{query.Replace("\"", "\"\"")}\"" : query);
        return ReadPage(sql, cursor, limit, chronological: false);
    }

    private static string CursorCondition(Cursor? cursor, bool inclusive) => cursor is null ? "" :
        inclusive ? "AND m.ts <= $ts AND (m.ts < $ts OR m.rowid <= $row)" :
                    "AND m.ts <= $ts AND (m.ts < $ts OR m.rowid < $row)";

    private static Page ReadPage(SqliteCommand sql, Cursor? cursor, int limit, bool chronological)
    {
        if (cursor is { } key)
        {
            sql.Parameters.AddWithValue("$ts", key.Ts);
            sql.Parameters.AddWithValue("$row", key.Row);
        }
        sql.Parameters.AddWithValue("$limit", limit + 1);
        using var rows = sql.ExecuteReader();
        var messages = new List<Message>();
        while (messages.Count < limit && rows.Read())
            messages.Add(new(rows.GetString(0), rows.GetString(1), rows.GetString(2), rows.GetString(3),
                rows.GetString(4), rows.GetBoolean(5), rows.GetInt64(6),
                new Cursor(rows.GetInt64(6), rows.GetInt64(7)).ToString(), rows.GetString(8),
                rows.GetString(9), rows.GetString(10), rows.GetString(11),
                MediaName(rows.GetString(12)), rows.GetString(13)));
        var next = rows.Read() ? messages[^1].Cursor : null;
        if (chronological)
            messages.Reverse();
        return new(messages, next);
    }

    private static bool SafeName(string name) => name.Length is > 0 and <= 255 &&
        !name.StartsWith('.') && !name.Any(c => c is '/' or '\\' or ':' || char.IsControl(c));

    private static string? MediaName(string mediaPath) =>
        mediaPath.StartsWith("media/", StringComparison.Ordinal) && SafeName(mediaPath[6..]) ? mediaPath[6..] : null;

    public string? MediaPath(string name)
    {
        if (!SafeName(name))
            return null;
        var directory = new DirectoryInfo(Path.Combine(root, "media"));
        if (!directory.Exists || directory.LinkTarget is not null)
            return null;
        var file = new FileInfo(Path.Combine(directory.FullName, name));
        return file.Exists && file.LinkTarget is null ? file.FullName : null;
    }
}

readonly record struct Cursor(long Ts, long Row)
{
    public override string ToString() => FormattableString.Invariant($"{Ts}:{Row}");

    public static bool TryParse(string? value, out Cursor? result)
    {
        result = null;
        if (value is null)
            return true;
        var parts = value.Split(':', 3);
        if (parts.Length != 2 || !long.TryParse(parts[0], out var ts) ||
            !long.TryParse(parts[1], out var row) || row <= 0)
            return false;
        result = new(ts, row);
        return true;
    }
}

sealed record Session(string Talker, string Name, long Count, long LastTs, string Kind, string Text, string SenderName, bool IsSelf, string Sender);
sealed record Message(string Uid, string Talker, string TalkerName, string Sender, string SenderName, bool IsSelf,
    long Ts, string Cursor, string Kind, string Text, string Url, string Quoted, string? MediaName, string MediaStatus);
sealed record Page(List<Message> Items, string? Next);
