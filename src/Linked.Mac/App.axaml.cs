using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Linked.Core;

namespace Linked.Mac;

public partial class App : Application
{
    private Session _session = null!;
    private MainWindow _main = null!;
    private TrayIcon? _tray;
    private GlobalHotkey? _hotkey;
    private FileStream? _lock;
    private BookmarkDialog? _quick;
    private DispatcherTimer? _hourly;

    public static new App Current => (App)Application.Current!;
    public bool HotkeyFailed { get; private set; }
    public bool Exiting { get; private set; }
    public Session Session => _session;
    /// <summary>Set by tests: no tray icon, no global keys, no folder is opened.</summary>
    public static bool Quiet { get; set; }
    public static string? DataFolderOverride { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            desktop.ShutdownRequested += (_, e) => { if (!Exiting) { e.Cancel = true; Quit(true); } };
            Start(desktop);
        }
        base.OnFrameworkInitializationCompleted();
    }

    private void Start(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var env = Environment.GetEnvironmentVariable("LINKED_DATA");
        var folder = DataFolderOverride ?? (env is { Length: > 0 } ? Path.GetFullPath(env) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Linked"));
        Directory.CreateDirectory(folder);

        // a second start must not run beside the first one
        try { _lock = new FileStream(Path.Combine(folder, ".linked.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { desktop.Shutdown(); return; }

        try { _session = new(folder); }
        catch (Exception x)
        {
            Problem($"Linked can't open your bookmarks file.\n\n{Path.Combine(folder, "bookmarks.db")}\n\n{x.Message}\n\nNothing was changed. Your backups are normally in {Path.Combine(folder, "Backups")}.", true);
            return;
        }

        _main = new(_session);
        desktop.MainWindow = _main;
        if (!Quiet)
        {
            _hotkey = new();
            _hotkey.Pressed += () => _ = QuickAdd();
            _session.SettingsChanged += ApplyQuickAdd;
            ApplyQuickAdd();
            try { (TryGetFeature(typeof(IActivatableLifetime)) as IActivatableLifetime)!.Activated += (_, e) => { if (e.Kind == ActivationKind.Reopen) ShowMain(); }; }
            catch (Exception e) when (e is NullReferenceException or NotSupportedException) { }
        }
        _main.Show();

        System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged += (_, a) => { if (a.IsAvailable) Dispatcher.UIThread.Post(() => _ = _session.FindMissingTitles()); };
        _ = _session.FindMissingTitles();
        _hourly = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        _hourly.Tick += (_, _) => AutoBackup();
        _hourly.Start();
        Dispatcher.UIThread.Post(AutoBackup, DispatcherPriority.ApplicationIdle);
    }

    private void AutoBackup() { if (_session.AutoBackup() is { } problem) _main.BackupFailed(problem); }

    public static void Problem(string text, bool quit = false)
    {
        // a plain window, since the Mac has no ready-made message box
        var w = new ConfirmDialog("Linked", text, "OK", "primary", false);
        if (quit) { w.Closed += (_, _) => Current.Quit(false); w.Show(); }
        else if (Current._main is { IsVisible: true } m) _ = w.ShowDialog<bool?>(m);
        else w.Show();
    }

    private void ApplyQuickAdd()
    {
        var s = _session.Settings;
        HotkeyFailed = !_hotkey!.Set(s.QuickAdd ? s.QuickAddKeys : null);
        if (!s.QuickAdd) { Hide(); return; }
        if (_tray is not null) return;
        var menu = new NativeMenu();
        var open = new NativeMenuItem("Open Linked"); open.Click += (_, _) => ShowMain();
        var quick = new NativeMenuItem("Quick add"); quick.Click += (_, _) => _ = QuickAdd();
        var exit = new NativeMenuItem("Quit Linked"); exit.Click += (_, _) => Quit(true);
        menu.Add(open); menu.Add(quick); menu.Add(new NativeMenuItemSeparator()); menu.Add(exit);
        _tray = new TrayIcon { Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://Linked/linked-tray.png"))), ToolTipText = "Linked", Menu = menu, IsVisible = true };
        TrayIcon.SetIcons(this, [_tray]);
    }

    private void Hide()
    {
        if (_tray is null) return;
        _tray.IsVisible = false;
        TrayIcon.SetIcons(this, []);
        _tray.Dispose();
        _tray = null;
    }

    public void ShowMain()
    {
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
    }

    /// <summary>Called when the window is closed. Returns true when the app keeps running in the menu bar.</summary>
    public bool StayInTray()
    {
        if (Exiting) return false;
        if (_tray is null) { Quit(true); return false; }
        _session.AutoBackup(closing: true);
        _main.Hide();
        return true;
    }

    public void Quit(bool backup)
    {
        if (Exiting) return;
        Exiting = true;
        if (backup && _session is not null) _session.AutoBackup(closing: true);
        _main?.SaveSize();
        _hourly?.Stop();
        Hide();
        _hotkey?.Dispose();
        _session?.Dispose();
        _lock?.Dispose();
        (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }

    public async Task QuickAdd()
    {
        if (_quick is not null) { _quick.Activate(); return; }
        ShowMain();
        string? copied = null;
        try { copied = Links.Normalize(await (_main.Clipboard?.GetTextAsync() ?? Task.FromResult<string?>(null)) ?? ""); } catch (Exception e) when (e is InvalidOperationException or NotSupportedException) { }
        _quick = new(_session, null, quickLink: copied, quick: true);
        try { if (await _quick.ShowDialog<bool?>(_main) == true) _main.Say($"Saved to {_quick.Saved!.Folder}", true, _quick.Saved.Id); }
        finally { _quick = null; }
    }
}
