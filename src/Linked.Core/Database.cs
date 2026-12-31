using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Linked.Core;

/// <summary>The bookmarks file on disk (SQLite). Only what changed is written, in one transaction.</summary>
public sealed class Database : IDisposable
{
    private const int SchemaVersion = 2;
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
            Run("PRAGMA journal_mode=TRUNCATE; PRAGMA synchronous=FULL; PRAGMA busy_timeout=4000; PRAGMA secure_delete=ON;");
            var v = Version(_con);
            if (v > SchemaVersion) throw new InvalidDataException("This bookmarks file was made by a newer version of Linked.");
            if (v < SchemaVersion)
                Run($"""
                    BEGIN;
                    CREATE TABLE IF NOT EXISTS folders(name TEXT PRIMARY KEY, position INTEGER NOT NULL);
                    CREATE TABLE IF NOT EXISTS bookmarks(id INTEGER PRIMARY KEY, title TEXT NOT NULL, url TEXT NOT NULL, folder TEXT NOT NULL,
                        tags TEXT NOT NULL, notes TEXT NOT NULL, added TEXT NOT NULL, needs_title INTEGER NOT NULL);
                    CREATE TABLE IF NOT EXISTS hidden(id TEXT PRIMARY KEY, salt BLOB NOT NULL, data BLOB NOT NULL);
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
        var (wasPrivate, isPrivate) = (Names(from), Names(to));
        SavePrivate(from, to, tx);
        if (!ReferenceEquals(from.Folders, to.Folders) || !ReferenceEquals(from.Open, to.Open))
        {
            using var clear = Command("DELETE FROM folders", tx);
            clear.ExecuteNonQuery();
            using var add = Command("INSERT INTO folders VALUES($n,$p)", tx, "$n", "$p");
            for (var i = 0; i < to.Folders.Count; i++) if (!isPrivate.Contains(to.Folders[i])) { Set(add, to.Folders[i], i); add.ExecuteNonQuery(); }
        }
        if (!ReferenceEquals(from.Bookmarks, to.Bookmarks) || !ReferenceEquals(from.Open, to.Open))
        {
            using var del = Command("DELETE FROM bookmarks WHERE id=$i", tx, "$i");
            foreach (var (id, old) in from.Bookmarks)
                if (!wasPrivate.Contains(old.Folder) && !(to.Bookmarks.TryGetValue(id, out var now) && !isPrivate.Contains(now.Folder))) { Set(del, id); del.ExecuteNonQuery(); }
            using var put = Command("INSERT OR REPLACE INTO bookmarks VALUES($i,$t,$u,$f,$g,$n,$a,$x)", tx, "$i", "$t", "$u", "$f", "$g", "$n", "$a", "$x");
            foreach (var (id, b) in to.Bookmarks)
            {
                if (isPrivate.Contains(b.Folder) || (from.Bookmarks.TryGetValue(id, out var old) && ReferenceEquals(old, b) && !wasPrivate.Contains(old.Folder))) continue;
                Set(put, id, b.Title, b.Url, b.Folder, JsonSerializer.Serialize(b.Tags), b.Notes, b.Added.ToString("O", CultureInfo.InvariantCulture), b.NeedsTitle ? 1 : 0);
                put.ExecuteNonQuery();
            }
        }
        tx.Commit();
    }

    /// <summary>Private folders are only ever written locked. One that is no longer private, or was deleted, loses its locked copy.</summary>
    private void SavePrivate(LibraryState from, LibraryState to, SqliteTransaction tx)
    {
        foreach (var p in from.Open.Where(p => to.Open.All(x => x.Id != p.Id)))
        {
            using var del = Command("DELETE FROM hidden WHERE id=$i", tx, "$i");
            Set(del, p.Id);
            del.ExecuteNonQuery();
        }
        foreach (var p in to.Open)
        {
            var items = Inside(to, p);
            if (from.Open.FirstOrDefault(x => x.Id == p.Id) is { } before && ReferenceEquals(before, p) && items.SequenceEqual(Inside(from, before), ReferenceEqualityComparer.Instance)) continue;
            Put(Vault.Close(p, items), tx, "INSERT OR REPLACE");
        }
    }

    private static List<Bookmark> Inside(LibraryState s, PrivateFolder p) => [.. s.Bookmarks.Values.Where(b => b.Folder == p.Name).OrderBy(b => b.Id)];
    private static HashSet<string> Names(LibraryState s) => [.. s.Open.Select(p => p.Name)];

    private void Put(HiddenFolder h, SqliteTransaction? tx, string how)
    {
        using var put = Command(how + " INTO hidden VALUES($i,$s,$d)", tx, "$i", "$s", "$d");
        Set(put, h.Id, h.Salt, h.Data);
        put.ExecuteNonQuery();
    }

    public IReadOnlyList<HiddenFolder> Hidden() => ReadHidden(_con);

    /// <summary>Private folders in another bookmarks file, such as a backup.</summary>
    public static IReadOnlyList<HiddenFolder> HiddenIn(string path)
    {
        using var con = Open(path, SqliteOpenMode.ReadOnly);
        return ReadHidden(con);
    }

    /// <summary>Adds private folders from a backup. Ones that are here already stay as they are.</summary>
    public void KeepHidden(IEnumerable<HiddenFolder> items) { foreach (var h in items) Put(h, null, "INSERT OR IGNORE"); }

    private static List<HiddenFolder> ReadHidden(SqliteConnection con)
    {
        List<HiddenFolder> list = [];
        if (Version(con) < 2) return list;
        using var c = con.CreateCommand();
        c.CommandText = "SELECT id,salt,data FROM hidden ORDER BY id";
        using var r = c.ExecuteReader();
        while (r.Read()) list.Add(new(r.GetString(0), (byte[])r[1], (byte[])r[2]));
        return list;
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
