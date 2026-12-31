using System.IO;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Linked.Core;
using Forms = System.Windows.Forms;

namespace Linked.App;

public partial class App : Application
{
    private Session _session = null!;
    private MainWindow _main = null!;
    private Forms.NotifyIcon? _tray;
    private GlobalHotkey _hotkey = null!;
    private EventWaitHandle? _show;
    private Mutex? _single;
    private BookmarkDialog? _quick;
    private bool _toldAboutTray;

    public static new App Current => (App)Application.Current;
    public bool HotkeyFailed { get; private set; }
    public bool Exiting { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var folder = Environment.GetEnvironmentVariable("LINKED_DATA") is { Length: > 0 } custom ? Path.GetFullPath(custom)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Linked");

        // a second start only brings the first window forward
        var id = "Linked-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder.ToLowerInvariant())))[..16];
        _show = new(false, EventResetMode.AutoReset, id + "-show");
        _single = new(true, id, out var first);
        if (!first) { _show.Set(); Shutdown(); return; }

        DispatcherUnhandledException += (_, a) => { a.Handled = true; Problem(a.Exception); };
        SessionEnding += (_, _) => Quit(false);
        try { _session = new(folder); }
        catch (Exception x)
        {
            MessageBox.Show($"Linked can't open your bookmarks file.\n\n{Path.Combine(folder, "bookmarks.db")}\n\n{x.Message}\n\nNothing was changed. Your backups are normally in {Path.Combine(folder, "Backups")}.", "Linked", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        _main = new(_session);
        MainWindow = _main;
        _hotkey = new();
        _hotkey.Pressed += QuickAdd;
        _session.SettingsChanged += ApplyQuickAdd;
        ApplyQuickAdd();
        ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => Dispatcher.BeginInvoke(ShowMain), null, -1, false);
        _main.Show();

        NetworkChange.NetworkAvailabilityChanged += (_, a) => { if (a.IsAvailable) Dispatcher.BeginInvoke(() => _ = _session.FindMissingTitles()); };
        _ = _session.FindMissingTitles();
        var hourly = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        hourly.Tick += (_, _) => AutoBackup();
        hourly.Start();
        Dispatcher.BeginInvoke(AutoBackup, DispatcherPriority.ApplicationIdle);
    }

    private void AutoBackup() { if (_session.AutoBackup() is { } problem) _main.BackupFailed(problem); }

    private static void Problem(Exception x) =>
        MessageBox.Show($"That didn't work.\n\n{x.Message}", "Linked", MessageBoxButton.OK, MessageBoxImage.Warning);

    private void ApplyQuickAdd()
    {
        var s = _session.Settings;
        HotkeyFailed = !_hotkey.Set(s.QuickAdd ? s.QuickAddKeys : null);
        if (!s.QuickAdd) { _tray?.Dispose(); _tray = null; return; }
        if (_tray is not null) return;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Linked", null, (_, _) => ShowMain());
        menu.Items.Add("Quick add", null, (_, _) => QuickAdd());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => Quit(true));
        using var icon = GetResourceStream(new Uri("pack://application:,,,/linked.ico")).Stream;
        _tray = new() { Icon = new(icon, Forms.SystemInformation.SmallIconSize), Text = "Linked", ContextMenuStrip = menu, Visible = true };
        _tray.MouseClick += (_, a) => { if (a.Button == Forms.MouseButtons.Left) ShowMain(); };
    }

    public void ShowMain()
    {
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
    }

    /// <summary>Called when the window is closed. Returns true when the app keeps running near the clock.</summary>
    public bool StayInTray()
    {
        if (Exiting) return false;
        if (_tray is null) { Quit(true); return false; }
        _session.AutoBackup(closing: true);
        _main.Hide();
        _main.HidePrivate(quiet: true);
        if (!_toldAboutTray) { _toldAboutTray = true; _tray.ShowBalloonTip(4000, "Linked is still running", $"Press {_session.Settings.QuickAddKeys} to save a copied link. To quit, right-click this icon.", Forms.ToolTipIcon.None); }
        return true;
    }

    public void Quit(bool backup)
    {
        if (Exiting) return;
        Exiting = true;
        if (backup) _session.AutoBackup(closing: true);
        _main.SaveSize();
        Shutdown();
    }

    public void QuickAdd()
    {
        if (_quick is not null) { _quick.Activate(); return; }
        if (Windows.OfType<Window>().FirstOrDefault(w => w is DialogWindow && w.IsVisible) is { } open) { open.Activate(); return; }
        string? copied = null;
        try { copied = Links.Normalize(Clipboard.GetText()); } catch (System.Runtime.InteropServices.ExternalException) { }
        _quick = new(_session, null, quickLink: copied, quick: true);
        try { if (_quick.ShowDialog() == true) _main.Say($"Saved to {_quick.Saved!.Folder}", true, _quick.Saved.Id); }
        finally { _quick = null; }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _hotkey?.Dispose();
        _session?.Dispose();
        _single?.Dispose();
        base.OnExit(e);
    }
}
