using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;

namespace WechatViewer.Tests;

public sealed class ArchiveFixture : WebApplicationFactory<Program>
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("wechat-viewer-tests-");
    private readonly string readOnlyConnectionString;

    public ArchiveFixture()
    {
        var database = Path.Combine(root.FullName, "archive.db");
        readOnlyConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = database,
            Mode = SqliteOpenMode.ReadOnly
        }.ToString();

        try
        {
            SQLitePCL.Batteries_V2.Init();
            SeedDatabase(database);
            var media = root.CreateSubdirectory("media");
            File.WriteAllBytes(Path.Combine(media.FullName, "photo.png"), Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jUioAAAAASUVORK5CYII="));
            File.WriteAllText(Path.Combine(media.FullName, "note.html"), "<p>archive fixture</p>");
            File.WriteAllText(Path.Combine(root.FullName, "keys.json"), "{}");
            if (!OperatingSystem.IsWindows())
                File.CreateSymbolicLink(Path.Combine(media.FullName, "linked.db"), database);
        }
        catch
        {
            root.Delete(recursive: true);
            throw;
        }
    }

    public DateTime DatabaseWriteTime => File.GetLastWriteTimeUtc(Path.Combine(root.FullName, "archive.db"));

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting("Archive:Path", root.FullName);

    public override async ValueTask DisposeAsync()
    {
        try
        {
            await base.DisposeAsync();
        }
        finally
        {
            using var db = new SqliteConnection(readOnlyConnectionString);
            SqliteConnection.ClearPool(db);
            root.Delete(recursive: true);
        }
    }

    private static void SeedDatabase(string path)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        db.Open();
        using var transaction = db.BeginTransaction();
        using var sql = db.CreateCommand();
        sql.Transaction = transaction;
        sql.CommandText = """
            CREATE TABLE sessions(talker TEXT PRIMARY KEY, name TEXT, msg_count INTEGER, last_ts INTEGER);
            CREATE TABLE media(id TEXT PRIMARY KEY, status TEXT);
            CREATE TABLE messages(uid TEXT PRIMARY KEY, talker TEXT, talker_name TEXT, sender TEXT,
                sender_name TEXT, is_self INTEGER, ts INTEGER, kind TEXT, text TEXT, url TEXT,
                quoted TEXT, media_path TEXT);
            CREATE INDEX idx_msg_ts ON messages(ts);
            CREATE INDEX idx_msg_talker ON messages(talker, ts);
            CREATE VIRTUAL TABLE msg_fts USING fts5(text, talker_name, uid UNINDEXED, tokenize='trigram');

            INSERT INTO messages VALUES
                ('old', 'friends@chatroom', '周末讨论组', 'friend', '阿青', 0, 1700000000, 'text', '示例历史', '', '', ''),
                ('one', 'friends@chatroom', '周末讨论组', 'friend', '阿青', 0, 1700000300, 'text', '周末集合点 "北门"', '', '', ''),
                ('two', 'friends@chatroom', '周末讨论组', 'friend', '阿青', 0, 1700000600, 'image', '', '', '', 'media/photo.png'),
                ('three', 'friends@chatroom', '周末讨论组', 'self', '我', 1, 1700000600, 'quote', '收到，到时见！', '', '周末集合点', ''),
                ('four', 'friends@chatroom', '周末讨论组', 'friend', '阿青', 0, 1700000600, 'text', '记得带雨伞。', '', '', ''),
                ('other', 'contact', '小林', 'contact', '小林', 0, 1700000100, 'text', '周末集合点有变化吗？', '', '', '');
            INSERT INTO sessions
                SELECT talker, talker_name, count(*), max(ts) FROM messages GROUP BY talker;
            INSERT INTO msg_fts(text, talker_name, uid) SELECT text, talker_name, uid FROM messages;
            INSERT INTO media VALUES ('two', 'ok');
            """;
        sql.ExecuteNonQuery();
        transaction.Commit();
    }
}
