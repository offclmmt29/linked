using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Linked.Core;
using Linked.Mac;

[assembly: AvaloniaTestApplication(typeof(Linked.MacTests.TestApp))]

namespace Linked.MacTests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>Opens the real Mac screens without a display, clicks through them and saves a picture of each.
/// Set LINKED_SHOTS to the folder for pictures.</summary>
public sealed class MacTests : IDisposable
{
    private static readonly string Shots = Directory.CreateDirectory(Environment.GetEnvironmentVariable("LINKED_SHOTS") ?? Path.Combine(Path.GetTempPath(), "linked-mac-shots")).FullName;
    private readonly string _data = Path.Combine(Directory.CreateTempSubdirectory("linkedmac").FullName, "Linked");
    private Session? _s;

    public void Dispose() { _s?.Dispose(); }

    private static void Settle() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); }

    private (MainWindow Window, Session Session) Open(int bookmarks = 30)
    {
        App.Quiet = true;
        _s = new Session(_data);
        for (var i = 0; i < bookmarks; i++)
            _s.Library.Add(new Bookmark { Title = i % 7 == 0 ? $"Dotnet guide {i}" : $"Site number {i}", Url = $"https://site{i}.example.com/page", Folder = _s.Library.Folders[0], Tags = i % 3 == 0 ? ["docs", "tool", "later"] : i % 3 == 1 ? ["news"] : [] });
        var w = new MainWindow(_s) { Width = 1100, Height = 700 };
        w.Show();
        Settle();
        return (w, _s);
    }

    private static void Shot(Window w, string name) { Settle(); w.CaptureRenderedFrame()?.Save(Path.Combine(Shots, name + ".png")); }
    private static IEnumerable<T> All<T>(Visual v) where T : Visual => v.GetVisualDescendants().OfType<T>();
    private static Button ButtonNamed(Visual v, string name) => All<Button>(v).First(b => Avalonia.Automation.AutomationProperties.GetName(b) == name);
    private static void Click(Button b) { b.Focus(); b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Settle(); }

    [AvaloniaFact]
    public void Main_window_shows_the_library()
    {
        var (w, s) = Open();
        Assert.StartsWith("Linked v", w.Title);
        var list = All<ListBox>(w).First();
        Assert.Equal(30, list.ItemCount);
        Assert.Contains(All<TextBlock>(w), t => t.Text == "30 bookmarks");
        Shot(w, "mac-main");
    }

    [AvaloniaFact]
    public void Search_narrows_the_list()
    {
        var (w, _) = Open();
        var box = All<TextBox>(w).First(t => t.Watermark?.StartsWith("Search") == true);
        box.Text = "dotnet";
        Settle();
        Assert.Equal(5, All<ListBox>(w).First().ItemCount);
        Assert.Contains(All<TextBlock>(w), t => t.Text == "Showing 5 of 30");
        Shot(w, "mac-search");
        box.Text = "nothing matches this";
        Settle();
        Assert.Contains(All<TextBlock>(w), t => t.Text == "Nothing found");
        Shot(w, "mac-search-empty");
    }

    [AvaloniaFact]
    public void Selecting_rows_shows_the_many_toolbar_and_delete_can_be_undone()
    {
        var (w, s) = Open();
        var list = All<ListBox>(w).First();
        list.SelectedItems!.Add(list.Items[0]);
        list.SelectedItems.Add(list.Items[1]);
        Settle();
        Assert.Contains(All<TextBlock>(w), t => t.Text == "2 selected");
        Shot(w, "mac-selected");
        s.Library.Delete([.. list.SelectedItems.Cast<Row>().Select(r => r.Id)]);
        Settle();
        Assert.Equal(28, s.Library.Count);
        Assert.True(s.Library.Undo());
        Assert.Equal(30, s.Library.Count);
    }

    [AvaloniaFact]
    public void Sidebar_lists_folders_and_tags_and_filters()
    {
        var (w, s) = Open();
        Assert.Contains(All<TextBlock>(w), t => t.Text == "docs");
        Assert.Contains(All<TextBlock>(w), t => t.Text == "news");
        Click(All<Button>(w).First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Tag news"));
        Assert.Equal(10, All<ListBox>(w).First().ItemCount);
        Shot(w, "mac-tag-filter");
    }

    [AvaloniaFact]
    public void Settings_import_and_export_pages_open()
    {
        var (w, s) = Open();
        Click(ButtonNamed(w, "Settings"));
        Assert.Contains(All<TextBlock>(w), t => t.Text == "Quick add shortcut");
        Assert.Contains(All<TextBlock>(w), t => t.Text == "Version " + Session.VersionText);
        Shot(w, "mac-settings");
        Click(ButtonNamed(w, "Import"));
        Assert.Contains(All<TextBlock>(w), t => t.Text == "Drop your bookmarks HTML file here");
        Shot(w, "mac-import");
        Click(ButtonNamed(w, "Export and backup"));
        Assert.Contains(All<TextBlock>(w), t => t.Text == "Backups");
        Shot(w, "mac-export");
    }

    [AvaloniaFact]
    public void Pasted_links_are_checked_before_they_are_saved()
    {
        var (w, s) = Open(0);
        s.Change(s.Settings with { AutoFetchTitles = false });
        Click(ButtonNamed(w, "Import"));
        var box = All<TextBox>(w).First(t => t.Watermark?.StartsWith("https://example.com") == true);
        box.Text = "https://one.example.org\nhttps://two.example.org\nnot a link";
        Settle();
        Click(All<Button>(w).First(b => Avalonia.Automation.AutomationProperties.GetAutomationId(b) == "CheckLinks"));
        for (var i = 0; i < 20 && !All<TextBlock>(w).Any(t => t.Text?.Contains("will be added") == true); i++) { Thread.Sleep(50); Settle(); }
        Assert.Contains(All<TextBlock>(w), t => t.Text == "2 bookmarks will be added, 1 skipped.");
        Shot(w, "mac-paste-check");
        Click(All<Button>(w).First(b => Avalonia.Automation.AutomationProperties.GetAutomationId(b) == "AddLinks"));
        Assert.Equal(2, s.Library.Count);
    }

    [AvaloniaFact]
    public void Add_dialog_saves_a_bookmark()
    {
        var (w, s) = Open(0);
        var d = new BookmarkDialog(s, null);
        d.Show(w);
        Settle();
        Shot(d, "mac-add-dialog");
        var boxes = All<TextBox>(d).ToList();
        boxes[0].Text = "https://example.org/hello";
        Settle();
        Assert.True(All<Button>(d).First(b => b.Content as string == "Save").IsEnabled);
        boxes[1].Text = "Hello page";
        Click(All<Button>(d).First(b => b.Content as string == "Save"));
        Assert.Equal("Hello page", Assert.Single(s.Library.State.Bookmarks.Values).Title);
    }

    [AvaloniaFact]
    public void The_app_is_called_Linked_everywhere_the_mac_shows_a_name()
    {
        // the Mac names the menu bar after this; without it, it says "Avalonia Application"
        Assert.Equal("Linked", Application.Current!.Name);
        var (w, _) = Open(0);
        Assert.StartsWith("Linked", w.Title);
        var plist = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "../../../../../installer/mac/build-dmg.sh"));
        Assert.Contains("<key>CFBundleName</key><string>Linked</string>", plist);
        Assert.Contains("<key>CFBundleDisplayName</key><string>Linked</string>", plist);
    }

    [Fact]
    public void Shortcut_text_becomes_the_keys_a_mac_understands()
    {
        Assert.Equal((11u, 256u | 2048u), GlobalHotkey.Parse("Cmd + Alt + B"));
        Assert.Equal((101u, 256u | 512u), GlobalHotkey.Parse("Cmd + Shift + F9"));
        Assert.Null(GlobalHotkey.Parse("B"));
        Assert.Null(GlobalHotkey.Parse("Cmd + Alt + ?"));
    }

    [Fact]
    public void A_settings_file_from_windows_gets_the_command_key()
    {
        var folder = Directory.CreateTempSubdirectory("linkedmac2").FullName;
        using var s = new Session(folder);
        Assert.Equal("Cmd + Alt + B", s.Settings.QuickAddKeys);
    }
}
