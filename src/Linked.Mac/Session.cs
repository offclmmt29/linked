using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Reflection;
using Linked.Core;

namespace Linked.Mac;

/// <summary>What the whole app shares: the library, settings, backups and web helpers. Used from the UI thread only.</summary>
public sealed class Session : IDisposable
{
    public string DataFolder { get; }
    public string DatabasePath { get; }
    public Settings Settings { get; private set; }
    public Library Library { get; }
    public Backups Backups { get; }
    public TitleFetcher Titles { get; } = new();
    public Updates Updates { get; } = new(assetSuffix: System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "-mac-arm64.dmg" : "-mac-intel.dmg");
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
        Settings = Macify(Settings.Load(_settingsPath));
        _db = new(DatabasePath);
        try { Library = new(_db); }
        catch { _db.Dispose(); throw; }
        Backups = new(_db, () => BackupFolder, _settingsPath);
        ReadLastBackup();
    }

    /// <summary>The same settings file works on both systems; a Mac shows its Command key where Windows has Ctrl.</summary>
    private static Settings Macify(Settings s) => s.QuickAddKeys.Contains("Ctrl") ? s with { QuickAddKeys = s.QuickAddKeys.Replace("Ctrl", "Cmd") } : s;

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
        var path = Backups.Create(Library.Count);
        ReadLastBackup();
        BackupsChanged?.Invoke();
        return path;
    }

    /// <summary>Makes the automatic backup when it is time. Gives the problem as text, or null when all is well.</summary>
    public string? AutoBackup(bool closing = false)
    {
        // an empty library is skipped, so it can't push out good backups
        if (!Settings.AutoBackup || Library.Count == 0 || !Core.Backups.IsDue(Settings.Frequency, LastBackup, DateTime.Now, closing)) return null;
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

    private static string? AppName(OpenWith b) => b switch { OpenWith.Edge => "Microsoft Edge", OpenWith.Chrome => "Google Chrome", OpenWith.Firefox => "Firefox", OpenWith.Brave => "Brave Browser", OpenWith.Safari => "Safari", _ => null };

    public void OpenInBrowser(string url)
    {
        if (Links.Normalize(url) is not { } safe) return; // only web addresses are ever started
        var start = new ProcessStartInfo("/usr/bin/open") { UseShellExecute = false };
        if (AppName(Settings.OpenWith) is { } app && IsInstalled(Settings.OpenWith)) { start.ArgumentList.Add("-a"); start.ArgumentList.Add(app); }
        start.ArgumentList.Add(safe);
        Run(start);
    }

    public static void ShowFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        var start = new ProcessStartInfo("/usr/bin/open") { UseShellExecute = false };
        start.ArgumentList.Add(folder);
        Run(start);
    }

    private static void Run(ProcessStartInfo start)
    {
        try { Process.Start(start)?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException) { } // not a Mac, so there is nothing to open with
    }

    public static bool IsInstalled(OpenWith b) =>
        AppName(b) is not { } app || b == OpenWith.Safari
        || Directory.Exists($"/Applications/{app}.app") || Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications", app + ".app"));

    public void Dispose() { Titles.Dispose(); Updates.Dispose(); _db.Dispose(); }
}
