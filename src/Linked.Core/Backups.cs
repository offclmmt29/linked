using System.Globalization;
using System.IO.Compression;
using System.Text.Json;

namespace Linked.Core;

public sealed record BackupInfo(string Path, DateTime When, int Count, long Size);

/// <summary>Full backups: a zip with the bookmarks file, the settings and a small summary.</summary>
public sealed class Backups(Database db, Func<string> folder, string settingsPath)
{
    private const string Prefix = "linked-backup-";
    private const string Stamp = "yyyy-MM-dd-HHmmss";
    private sealed record Summary(int Bookmarks, string Version);

    public string Create(int count, DateTime? at = null)
    {
        var dir = folder();
        Directory.CreateDirectory(dir);
        var path = System.IO.Path.Combine(dir, Prefix + (at ?? DateTime.Now).ToString(Stamp, CultureInfo.InvariantCulture) + ".zip");
        var temp = Directory.CreateTempSubdirectory("linked").FullName;
        try
        {
            var copy = System.IO.Path.Combine(temp, "bookmarks.db");
            db.CopyTo(copy);
            var part = System.IO.Path.Combine(temp, "backup.zip");
            using (var zip = ZipFile.Open(part, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(copy, "bookmarks.db");
                if (File.Exists(settingsPath)) zip.CreateEntryFromFile(settingsPath, "settings.json");
                using var w = zip.CreateEntry("summary.json").Open();
                JsonSerializer.Serialize(w, new Summary(count, typeof(Backups).Assembly.GetName().Version?.ToString(3) ?? ""));
            }
            File.Copy(part, path + ".tmp", true);
            File.Move(path + ".tmp", path, true);
        }
        finally { Directory.Delete(temp, true); }
        return path;
    }

    /// <summary>Backups in the folder, newest first. Unreadable files are left out.</summary>
    public IReadOnlyList<BackupInfo> List()
    {
        var dir = folder();
        if (!Directory.Exists(dir)) return [];
        List<BackupInfo> list = [];
        foreach (var f in Directory.EnumerateFiles(dir, Prefix + "*.zip"))
        {
            if (!DateTime.TryParseExact(System.IO.Path.GetFileNameWithoutExtension(f)[Prefix.Length..], Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out var when)) continue;
            try
            {
                using var zip = ZipFile.OpenRead(f);
                using var s = zip.GetEntry("summary.json")?.Open();
                if (s is null) continue;
                list.Add(new(f, when, JsonSerializer.Deserialize<Summary>(s)?.Bookmarks ?? 0, new FileInfo(f).Length));
            }
            catch (Exception e) when (e is IOException or InvalidDataException or JsonException or UnauthorizedAccessException) { }
        }
        return [.. list.OrderByDescending(b => b.When)];
    }

    public static LibraryState Read(string path) => ReadAll(path).State;

    /// <summary>Everything in a backup, with its private folders still locked.</summary>
    public static (LibraryState State, IReadOnlyList<HiddenFolder> Hidden) ReadAll(string path)
    {
        var temp = Directory.CreateTempSubdirectory("linked").FullName;
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var entry = zip.GetEntry("bookmarks.db") ?? throw new InvalidDataException("This file is not a Linked backup.");
            var copy = System.IO.Path.Combine(temp, "bookmarks.db");
            entry.ExtractToFile(copy);
            return (Database.ReadFile(copy), Database.HiddenIn(copy));
        }
        finally { Directory.Delete(temp, true); }
    }

    /// <summary>Deletes the oldest backups. Only files that are certainly Linked backups are touched.</summary>
    public void Prune(int keep)
    {
        foreach (var b in List().Skip(Math.Max(1, keep))) File.Delete(b.Path);
    }

    public static bool IsDue(BackupFrequency f, DateTime? last, DateTime now, bool closing) => f switch
    {
        BackupFrequency.OnClose => closing,
        BackupFrequency.Weekly => last is null || now - last >= TimeSpan.FromDays(7),
        _ => last is null || last.Value.Date < now.Date,
    };
}
