using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Reflection;
using Linked.Core;
using Microsoft.Win32;

namespace Linked.App;

/// <summary>What the whole app shares: the library, settings, backups and web helpers. Used from the UI thread only.</summary>
public sealed class Session : IDisposable
{
    public string DataFolder { get; }
    public string DatabasePath { get; }
    public Settings Settings { get; private set; }
    public Library Library { get; }
    public Backups Backups { get; }
    public TitleFetcher Titles { get; } = new();
    public Updates Updates { get; } = new();
    public string BackupFolder => Settings.BackupFolder ?? Path.Combine(DataFolder, "Backups");
    public DateTime? LastBackup { get; private set; }
    public event Action? SettingsChanged;
    public event Action? BackupsChanged;

    private readonly Database _db;
    private readonly string _settingsPath;
    private bool _findingTitles;

    public static Version Version { get; } = Assembly.GetExecutingAssembly().GetName().Version!;
    public static string VersionText => $"{Version.Major}.{Version.Minor}" + (Version.Build > 0 ? $".{Version.Build}" : "");

    public Session(string dataFolder)
    {
        DataFolder = dataFolder;
        DatabasePath = Path.Combine(dataFolder, "bookmarks.db");
        _settingsPath = Path.Combine(dataFolder, "settings.json");
        Settings = Settings.Load(_settingsPath);
        _db = new(DatabasePath);
        try { Library = new(_db); }
        catch { _db.Dispose(); throw; }
        Backups = new(_db, () => BackupFolder, _settingsPath);
        ReadLastBackup();
    }

    public void Change(Settings s)
    {
        if (s == Settings) return;
        s.Save(_settingsPath);
        Settings = s;
        SettingsChanged?.Invoke();
    }

    public void ReadLastBackup()
    {
        try { LastBackup = Backups.List().FirstOrDefault()?.When; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { LastBackup = null; }
    }

    public string BackUpNow()
    {
        var path = Backups.Create(Library.PublicCount);
        ReadLastBackup();
        BackupsChanged?.Invoke();
        return path;
    }

    /// <summary>Makes the automatic backup when it is time. Gives the problem as text, or null when all is well.</summary>
    public string? AutoBackup(bool closing = false)
    {
        // an empty library is skipped, so it can't push out good backups
        if (!Settings.AutoBackup || Library.NothingSaved || !Core.Backups.IsDue(Settings.Frequency, LastBackup, DateTime.Now, closing)) return null;
        try
        {
            BackUpNow();
            Backups.Prune(Settings.KeepBackups);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException) { return e.Message; }
    }

    /// <summary>Gets titles for links that were saved while their page could not be reached.</summary>
    public async Task FindMissingTitles()
    {
        if (_findingTitles || !Settings.AutoFetchTitles || !NetworkInterface.GetIsNetworkAvailable()) return;
        _findingTitles = true;
        try
        {
            HashSet<long> tried = [];
            while (true)
            {
                var some = Library.State.Bookmarks.Values.Where(b => b.NeedsTitle && !tried.Contains(b.Id)).Take(4).ToList();
                if (some.Count == 0) break;
                await Task.WhenAll(some.Select(async b =>
                {
                    tried.Add(b.Id);
                    var (result, title) = await Titles.GetAsync(b.Url);
                    if (result != TitleResult.NotReached && Library.Find(b.Id)?.Url == b.Url) Library.SetFoundTitle(b.Id, result == TitleResult.Found ? title : b.Title);
                }));
            }
        }
        catch (ObjectDisposedException) { } // the app closed meanwhile
        finally { _findingTitles = false; }
    }

    public void OpenInBrowser(string url)
    {
        if (Links.Normalize(url) is not { } safe) return; // only web addresses are ever started
        var exe = Settings.OpenWith switch { OpenWith.Edge => "msedge.exe", OpenWith.Chrome => "chrome.exe", OpenWith.Firefox => "firefox.exe", OpenWith.Brave => "brave.exe", _ => null };
        if (exe is not null && AppPath(exe) is { } path)
        {
            var start = new ProcessStartInfo(path) { UseShellExecute = false };
            start.ArgumentList.Add(safe);
            Process.Start(start)?.Dispose();
        }
        else Process.Start(new ProcessStartInfo(safe) { UseShellExecute = true })?.Dispose();
    }

    public static void ShowFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
    }

    public static bool IsInstalled(OpenWith b) => b switch { OpenWith.Edge => AppPath("msedge.exe") is not null, OpenWith.Chrome => AppPath("chrome.exe") is not null, OpenWith.Firefox => AppPath("firefox.exe") is not null, OpenWith.Brave => AppPath("brave.exe") is not null, _ => true };

    private static string? AppPath(string exe)
    {
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var k = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\" + exe);
            if (k?.GetValue(null) is string p && File.Exists(p.Trim('"'))) return p.Trim('"');
        }
        if (exe == "brave.exe") // Brave does not always register itself, so also look in its usual folders
        {
            foreach (var env in new[] { "ProgramFiles", "ProgramFiles(x86)", "LocalAppData" })
            {
                if (Environment.GetEnvironmentVariable(env) is not { Length: > 0 } dir) continue;
                var p = Path.Combine(dir, "BraveSoftware", "Brave-Browser", "Application", "brave.exe");
                if (File.Exists(p)) return p;
            }
        }
        return null;
    }

    public void Dispose() { Titles.Dispose(); Updates.Dispose(); _db.Dispose(); }
}
