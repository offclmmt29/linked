using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Linked.Core;

/// <summary>The bookmarks file on disk (SQLite). Only what changed is written, in one transaction.</summary>
public sealed class Database : IDisposable
{
    private const int SchemaVersion = 1;
    private readonly SqliteConnection _con;

    public string Path { get; }

    public Database(string path)
    {
        Path = path;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        _con = Open(path, SqliteOpenMode.ReadWriteCreate);
        try
        {
            // A single-file journal, because Documents is often synced by OneDrive and extra WAL files don't sync safely.
            Run("PRAGMA journal_mode=TRUNCATE; PRAGMA synchronous=FULL; PRAGMA busy_timeout=4000;");
            var v = Version(_con);
            if (v > SchemaVersion) throw new InvalidDataException("This bookmarks file was made by a newer version of Linked.");
            if (v == 0)
                Run($"""
                    BEGIN;
                    CREATE TABLE IF NOT EXISTS folders(name TEXT PRIMARY KEY, position INTEGER NOT NULL);
                    CREATE TABLE IF NOT EXISTS bookmarks(id INTEGER PRIMARY KEY, title TEXT NOT NULL, url TEXT NOT NULL, folder TEXT NOT NULL,
                        tags TEXT NOT NULL, notes TEXT NOT NULL, added TEXT NOT NULL, needs_title INTEGER NOT NULL);
                    PRAGMA user_version={SchemaVersion};
                    COMMIT;
                    """);
        }
        catch { _con.Dispose(); throw; }
    }

    public LibraryState Load() => Read(_con);

    /// <summary>Reads a bookmarks file without changing it.</summary>
    public static LibraryState ReadFile(string path)
    {
        using var con = Open(path, SqliteOpenMode.ReadOnly);
        if (Version(con) is 0 or > SchemaVersion) throw new InvalidDataException("This is not a Linked bookmarks file this version can read.");
        return Read(con);
    }

    public void Save(LibraryState from, LibraryState to)
    {
        using var tx = _con.BeginTransaction();
        if (!ReferenceEquals(from.Folders, to.Folders))
        {
            using var clear = Command("DELETE FROM folders", tx);
            clear.ExecuteNonQuery();
            using var add = Command("INSERT INTO folders VALUES($n,$p)", tx, "$n", "$p");
            for (var i = 0; i < to.Folders.Count; i++) { Set(add, to.Folders[i], i); add.ExecuteNonQuery(); }
        }
        if (!ReferenceEquals(from.Bookmarks, to.Bookmarks))
        {
            using var del = Command("DELETE FROM bookmarks WHERE id=$i", tx, "$i");
            foreach (var id in from.Bookmarks.Keys)
                if (!to.Bookmarks.ContainsKey(id)) { Set(del, id); del.ExecuteNonQuery(); }
            using var put = Command("INSERT OR REPLACE INTO bookmarks VALUES($i,$t,$u,$f,$g,$n,$a,$x)", tx, "$i", "$t", "$u", "$f", "$g", "$n", "$a", "$x");
            foreach (var (id, b) in to.Bookmarks)
            {
                if (from.Bookmarks.TryGetValue(id, out var old) && ReferenceEquals(old, b)) continue;
                Set(put, id, b.Title, b.Url, b.Folder, JsonSerializer.Serialize(b.Tags), b.Notes, b.Added.ToString("O", CultureInfo.InvariantCulture), b.NeedsTitle ? 1 : 0);
                put.ExecuteNonQuery();
            }
        }
        tx.Commit();
    }

    /// <summary>Writes a clean copy to a new file, safe while the app is running.</summary>
    public void CopyTo(string path)
    {
        using var c = Command("VACUUM INTO $p", null, "$p");
        Set(c, path);
        c.ExecuteNonQuery();
    }

    public void Dispose() => _con.Dispose();

    private static LibraryState Read(SqliteConnection con)
    {
        var folders = ImmutableList.CreateBuilder<string>();
        using (var c = con.CreateCommand())
        {
            c.CommandText = "SELECT name FROM folders ORDER BY position";
            using var r = c.ExecuteReader();
            while (r.Read()) folders.Add(r.GetString(0));
        }
        var items = ImmutableDictionary.CreateBuilder<long, Bookmark>();
        using (var c = con.CreateCommand())
        {
            c.CommandText = "SELECT id,title,url,folder,tags,notes,added,needs_title FROM bookmarks";
            using var r = c.ExecuteReader();
            while (r.Read())
            {
                var b = new Bookmark
                {
                    Id = r.GetInt64(0), Title = r.GetString(1), Url = r.GetString(2), Folder = r.GetString(3),
                    Tags = [.. JsonSerializer.Deserialize<string[]>(r.GetString(4)) ?? []], Notes = r.GetString(5),
                    Added = DateTime.Parse(r.GetString(6), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind), NeedsTitle = r.GetInt64(7) != 0,
                };
                items[b.Id] = b;
                if (!folders.Contains(b.Folder)) folders.Add(b.Folder);
            }
        }
        return new(items.ToImmutable(), folders.ToImmutable());
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var con = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString());
        con.Open();
        return con;
    }

    private static long Version(SqliteConnection con)
    {
        using var c = con.CreateCommand();
        c.CommandText = "PRAGMA user_version";
        return (long)c.ExecuteScalar()!;
    }

    private void Run(string sql) { using var c = _con.CreateCommand(); c.CommandText = sql; c.ExecuteNonQuery(); }

    private SqliteCommand Command(string sql, SqliteTransaction? tx, params string[] names)
    {
        var c = _con.CreateCommand();
        c.CommandText = sql;
        c.Transaction = tx;
        foreach (var n in names) { var p = c.CreateParameter(); p.ParameterName = n; c.Parameters.Add(p); }
        return c;
    }

    private static void Set(SqliteCommand c, params object[] values) { for (var i = 0; i < values.Length; i++) c.Parameters[i].Value = values[i]; }
}
