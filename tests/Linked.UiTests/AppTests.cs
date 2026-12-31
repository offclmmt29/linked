using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;
using Linked.Core;
using Application = FlaUI.Core.Application;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Linked.UiTests;

/// <summary>Runs the real app on Windows, clicks through it and saves pictures of each screen.
/// Set LINKED_EXE to the program to test and LINKED_SHOTS to the folder for pictures.</summary>
public sealed class AppTests : IDisposable
{
    private static readonly string Exe = Environment.GetEnvironmentVariable("LINKED_EXE") ?? throw new InvalidOperationException("Set LINKED_EXE first.");
    private static readonly string Shots = Directory.CreateDirectory(Environment.GetEnvironmentVariable("LINKED_SHOTS") ?? "shots").FullName;
    private readonly string _data = Path.Combine(Directory.CreateTempSubdirectory("linkedui").FullName, "Linked");
    /// <summary>LINKED_QUIET=1 is for a PC somebody is using: no mouse, no typing and no pictures of the screen.</summary>
    private static readonly bool Quiet = Environment.GetEnvironmentVariable("LINKED_QUIET") == "1";
    private readonly UIA3Automation _ui = new();
    private Application? _app;
    private HttpListener? _web;

    public void Dispose()
    {
        _web?.Close();
        if (_app is { HasExited: false }) _app.Kill();
        _app?.Dispose();
        _ui.Dispose();
    }

    // ---- helpers ----

    private Window Start()
    {
        var info = new System.Diagnostics.ProcessStartInfo(Exe) { UseShellExecute = false };
        info.Environment["LINKED_DATA"] = _data;
        _app = Application.Launch(info);
        var w = _app.GetMainWindow(_ui, TimeSpan.FromSeconds(30))!;
        Assert.StartsWith("Linked v", w.Title);
        Until(() => Find(w, "All bookmarks") is not null);
        return w;
    }

    private void Kill() { using var p = System.Diagnostics.Process.GetProcessById(_app!.ProcessId); p.Kill(); p.WaitForExit(); _app.Dispose(); _app = null; }

    private static void Until(Func<bool> ok, int seconds = 12, [CallerArgumentExpression(nameof(ok))] string what = "") =>
        Assert.True(Retry.WhileFalse(ok, TimeSpan.FromSeconds(seconds), TimeSpan.FromMilliseconds(120), ignoreException: true).Result, "Waited for: " + what);

    private static AutomationElement? Find(AutomationElement at, string name, ControlType? type = null) =>
        at.FindFirstDescendant(c => type is null ? c.ByName(name) : c.ByName(name).And(c.ByControlType(type.Value)));

    private static AutomationElement Get(AutomationElement at, string name, ControlType? type = null)
    {
        AutomationElement? e = null;
        if (!Retry.WhileFalse(() => (e = Find(at, name, type)) is not null, TimeSpan.FromSeconds(12), TimeSpan.FromMilliseconds(120), ignoreException: true).Result)
        {
            Shot("failed-" + string.Concat(name.Where(char.IsLetterOrDigit)));
            Assert.Fail($"Waited for \"{name}\". Buttons: {string.Join(" | ", at.FindAllDescendants(c => c.ByControlType(ControlType.Button)).Select(b => b.Name))}");
        }
        return e!;
    }

    private static void Press(AutomationElement at, string name)
    {
        var b = Get(at, name, ControlType.Button);
        Until(() => b.IsEnabled, what: name + " enabled");
        b.Patterns.Invoke.Pattern.Invoke();
    }

    private static string Id(AutomationElement at, string id) => at.FindFirstDescendant(c => c.ByAutomationId(id))?.Name ?? "";
    private static void PressId(AutomationElement at, string id) => at.FindFirstDescendant(c => c.ByAutomationId(id))!.Patterns.Invoke.Pattern.Invoke();
    private static void Type(AutomationElement at, string box, string text) => Get(at, box, ControlType.Edit).Patterns.Value.Pattern.SetValue(text);
    private static string Value(AutomationElement at, string box) => Get(at, box, ControlType.Edit).Patterns.Value.Pattern.Value.Value;
    /// <summary>Clicks the name, because the middle of a row can be a tag button.</summary>
    private static void ClickRow(AutomationElement w, string title) { var r = Row(w, title).BoundingRectangle; Mouse.Click(new System.Drawing.Point(r.X + 90, r.Y + r.Height / 2)); }
    private static AutomationElement Row(AutomationElement w, string title) => Get(w, title, ControlType.DataItem);
    private static void Choose(AutomationElement at, string combo, string item) { var c = Get(at, combo, ControlType.ComboBox).AsComboBox(); c.Select(item); c.Collapse(); }

    private Window Dialog(string title)
    {
        Window? d = null;
        Until(() => (d = _app!.GetAllTopLevelWindows(_ui).SelectMany(x => x.ModalWindows.Append(x)).FirstOrDefault(x => x.Title == title)) is not null, what: $"window \"{title}\"");
        return d!;
    }

    private static void Shot(string name) { if (Quiet) return; Thread.Sleep(450); using var i = Capture.Screen(); i.ToFile(Path.Combine(Shots, name + ".png")); }

    private static void Keys(params VirtualKeyShort[] keys) { Keyboard.TypeSimultaneously(keys); Wait.UntilInputIsProcessed(); }

    private string Web(string title)
    {
        _web = new();
        _web.Prefixes.Add("http://localhost:8931/");
        _web.Start();
        _ = Task.Run(async () =>
        {
            while (_web.IsListening)
                try
                {
                    var c = await _web.GetContextAsync();
                    c.Response.ContentType = "text/html; charset=utf-8";
                    c.Response.Close(Encoding.UTF8.GetBytes($"<html><title>{title}</title></html>"), true);
                }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { return; }
        });
        return "http://localhost:8931/";
    }

    private static readonly string[] Sample =
    [
        "GitHub Docs|https://docs.github.com|Dev|docs git", "MDN Web Docs|https://developer.mozilla.org|Dev|docs web", "Stack Overflow|https://stackoverflow.com|Dev|help",
        ".NET documentation|https://learn.microsoft.com/dotnet|Dev|docs windows csharp", "React|https://react.dev|Dev|docs web", "regex101|https://regex101.com|Dev|tool",
        "Figma|https://www.figma.com|Design|tool", "Dribbble|https://dribbble.com|Design|inspiration", "Fluent 2 Design System|https://fluent2.microsoft.design|Design|docs windows",
        "Coolors palette generator|https://coolors.co|Design|tool color", "Google Fonts|https://fonts.google.com|Design|fonts free", "Hacker News|https://news.ycombinator.com|News|daily tech",
        "The Verge|https://www.theverge.com|News|daily tech", "Ars Technica|https://arstechnica.com|News|tech", "BBC News|https://www.bbc.com/news|News|daily", "Aeon|https://aeon.co|Reading|essays",
        "Farnam Street|https://fs.blog|Reading|essays later", "Project Gutenberg|https://www.gutenberg.org|Reading|free books", "Amazon|https://www.amazon.com|Shopping|", "Newegg|https://www.newegg.com|Shopping|hardware",
        "Serious Eats|https://www.seriouseats.com|Recipes|cooking", "Budget Bytes|https://www.budgetbytes.com|Recipes|cooking weeknight", "Wikipedia|https://www.wikipedia.org|Reference|free", "Can I use|https://caniuse.com|Reference|web tool",
    ];

    private void Seed(int copies = 1)
    {
        using var db = new Database(Path.Combine(_data, "bookmarks.db"));
        var lib = new Library(db);
        lib.AddMany(Enumerable.Range(0, copies).SelectMany(n => Sample.Select(s => s.Split('|')).Select(p => new Bookmark
        { Title = n == 0 ? p[0] : $"{p[0]} {n}", Url = n == 0 ? p[1] : $"{p[1]}/{n}", Folder = p[2], Tags = [.. p[3].Split(' ', StringSplitOptions.RemoveEmptyEntries)] })));
        foreach (var f in Library.StarterFolders.Where(f => lib.State.Bookmarks.Values.All(b => b.Folder != f)).ToList()) lib.DeleteFolder(f, null);
    }

    private LibraryState Saved() => Database.ReadFile(Path.Combine(_data, "bookmarks.db"));

    // ---- tests ----

    [Fact]
    public void Add_edit_delete_and_undo()
    {
        var url = Web("Test &amp; Page");
        var w = Start();
        Get(w, "No bookmarks yet");
        Shot("01-first-start");
        Press(w, "Add");
        var d = Dialog("Add bookmark");
        Shot("02-add-empty");
        Type(d, "URL", url + "docs/one");
        Press(d, "Get title");
        Until(() => Value(d, "Title") == "Test & Page");
        Press(d, "+ docs");
        Assert.Equal("docs", Value(d, "Tags"));
        Shot("03-add-filled");
        Press(d, "Save");
        Row(w, "Test & Page");
        Assert.Equal("1 bookmark", Id(w, "Status"));

        Press(w, "Edit");
        d = Dialog("Edit bookmark");
        Type(d, "Title", "Changed");
        Press(d, "Save");
        Row(w, "Changed");

        Press(w, "Add");
        d = Dialog("Add bookmark");
        Type(d, "URL", url + "docs/one/");
        Get(d, "Edit that one");
        Press(d, "Edit that one");
        d = Dialog("Edit bookmark");
        Assert.Equal("Changed", Value(d, "Title"));
        Press(d, "Cancel");

        Press(w, "Delete");
        Press(Dialog("Delete bookmark?"), "Delete");
        Get(w, "No bookmarks yet");
        Press(w, "Undo");
        Row(w, "Changed");
        Assert.Equal("Changed", Assert.Single(Saved().Bookmarks.Values).Title);
    }

    [Fact]
    public void Search_select_many_folders_and_tags()
    {
        Seed();
        var w = Start();
        Row(w, "Aeon");
        Shot("04-main");
        Type(w, "Search", "docs win");
        Until(() => Id(w, "Status").StartsWith("Showing 2 of 24"));
        Shot("05-search");
        Type(w, "Search", "zzz");
        Get(w, "Nothing found");
        Shot("06-nothing-found");
        Press(w, "Show all bookmarks");
        Until(() => Id(w, "Status") == "24 bookmarks");

        foreach (var t in new[] { "Aeon", "Amazon", "BBC News" }) Get(w, "Select " + t, ControlType.CheckBox).AsCheckBox().Toggle();
        Get(w, "3 selected");
        Shot("07-three-selected");
        Press(w, "Move to folder");
        var d = Dialog("Move bookmarks");
        Choose(d, "Folder", "Recipes");
        Press(d, "Move");
        Until(() => Id(w, "Toast") == "Moved 3 bookmarks to Recipes");
        Assert.Equal(5, Saved().Bookmarks.Values.Count(b => b.Folder == "Recipes"));
        Press(w, "Undo");
        Until(() => Saved().Bookmarks.Values.Count(b => b.Folder == "Recipes") == 2);

        ClickRow(w, "Aeon");
        Keyboard.Press(VirtualKeyShort.SHIFT);
        ClickRow(w, "BBC News");
        Keyboard.Release(VirtualKeyShort.SHIFT);
        Get(w, "4 selected");
        Press(w, "Edit tags");
        d = Dialog("Edit tags");
        Type(d, "Add tags", "fresh");
        Press(d, "Remove tech");
        Shot("08-edit-tags");
        Press(d, "Save");
        Until(() => Saved().Bookmarks.Values.Count(b => b.Tags.Contains("fresh")) == 4);
        Assert.Empty(Saved().Bookmarks.Values.Single(b => b.Title == "Ars Technica").Tags.Remove("fresh"));

        Press(w, "New folder");
        d = Dialog("New folder");
        Type(d, "Folder name", "news");
        Press(d, "Create");
        Until(() => Id(d, "Problem").Contains("already have"));
        Shot("09-folder-name-used");
        Type(d, "Folder name", "Travel");
        Press(d, "Create");
        Get(w, "Folder Travel");

        void Menu(string item, string entry) { Press(w, "Options for " + item); var m = Retry.WhileNull(() => _ui.GetDesktop().FindFirstDescendant(c => c.ByName(entry).And(c.ByControlType(ControlType.MenuItem))), TimeSpan.FromSeconds(8)).Result!; if (entry == "Delete folder") Shot("10-folder-menu"); m.Patterns.Invoke.Pattern.Invoke(); }
        Menu("Folder Reading", "Rename");
        d = Dialog("Rename folder");
        Type(d, "Folder name", "Read later");
        Press(d, "Rename");
        Get(w, "Folder Read later");
        Menu("Folder Read later", "Delete folder");
        d = Dialog("Delete folder");
        Shot("11-delete-folder");
        Choose(d, "Move to", "Travel");
        Press(d, "Delete folder");
        Until(() => Saved().Bookmarks.Values.Count(b => b.Folder == "Travel") == 3 && !Saved().Folders.Contains("Read later"));
        Menu("Tag fresh", "Remove tag");
        Until(() => Saved().Bookmarks.Values.All(b => !b.Tags.Contains("fresh")));
        Press(w, "Folder Design");
        Until(() => Id(w, "Status").StartsWith("Showing 5 of 24"));
        Shot("12-folder");
    }

    private void Pick(string entry)
    {
        var m = Retry.WhileNull(() => _ui.GetDesktop().FindFirstDescendant(c => c.ByName(entry).And(c.ByControlType(ControlType.MenuItem))), TimeSpan.FromSeconds(8)).Result!;
        if (m.Patterns.Invoke.IsSupported) m.Patterns.Invoke.Pattern.Invoke(); else m.Patterns.Toggle.Pattern.Toggle();
        Wait.UntilInputIsProcessed();
    }

    private static string FirstRow(AutomationElement w) => w.FindFirstDescendant(c => c.ByControlType(ControlType.DataItem))?.Name ?? "";

    [Fact]
    public void Date_column_filter_and_name_width()
    {
        using (var db = new Database(Path.Combine(_data, "bookmarks.db")))
        {
            var lib = new Library(db);
            Bookmark Old(string t, int days) => new() { Title = t, Url = $"https://{t}.com", Folder = "Work", Added = DateTime.UtcNow.AddDays(-days) };
            lib.AddMany([Old("Apple", 60), Old("Banana", 3), Old("Cherry", 0), Old("Damson", 20), Old("Elder", 1)]);
        }
        var w = Start();
        Until(() => FirstRow(w) == "Apple");
        Get(w, "Added", ControlType.HeaderItem).Patterns.Invoke.Pattern.Invoke();
        Until(() => FirstRow(w) == "Cherry");
        Get(w, "Today");
        Get(w, "Yesterday");
        Shot("23-newest-first");
        Get(w, "Added", ControlType.HeaderItem).Patterns.Invoke.Pattern.Invoke();
        Until(() => FirstRow(w) == "Apple");
        Press(w, "Filter by date added");
        Shot("24-date-filter");
        Pick("Last 7 days");
        Until(() => Id(w, "Status").StartsWith("Showing 3 of 5"));
        Until(() => FirstRow(w) == "Cherry");
        Press(w, "Folder Shopping");
        Get(w, "Nothing here was added in the last 7 days.");
        Shot("25-no-recent");
        Press(w, "Show any date");
        Get(w, "This view has no bookmarks.");
        Press(w, "Show all bookmarks");
        Until(() => Id(w, "Status") == "5 bookmarks" || Id(w, "Status").StartsWith("5 bookmarks"));

        if (Quiet)
        {
            var was = Get(w, "Name column width").BoundingRectangle.X;
            Kill();
            (Settings.Load(Path.Combine(_data, "settings.json")) with { NameWidth = 150 }).Save(Path.Combine(_data, "settings.json"));
            w = Start();
            Until(() => Get(w, "Name column width").BoundingRectangle.X < was - 20);
            return;
        }
        var split = Get(w, "Name column width");
        var before = split.BoundingRectangle.X;
        void Drag(int dx) { var r = Get(w, "Name column width").BoundingRectangle; Mouse.Drag(new(r.X + r.Width / 2, r.Y + r.Height / 2), new(r.X + r.Width / 2 + dx, r.Y + r.Height / 2)); Wait.UntilInputIsProcessed(); }
        Drag(-80);
        Until(() => Math.Abs(Get(w, "Name column width").BoundingRectangle.X - (before - 80)) <= 4);
        Shot("26-name-narrower");
        Until(() => Settings.Load(Path.Combine(_data, "settings.json")).NameWidth is > 0);
        Kill();
        w = Start();
        Until(() => Math.Abs(Get(w, "Name column width").BoundingRectangle.X - (before - 80)) <= 4);
        Drag(700);
        Shot("27-name-widest");
        Get(w, "Filter by date added");
        Get(w, "Name column width").DoubleClick();
        Until(() => Math.Abs(Get(w, "Name column width").BoundingRectangle.X - before) <= 4);
        Assert.Null(Settings.Load(Path.Combine(_data, "settings.json")).NameWidth);
    }

    [Fact]
    public void Private_folder_hides_and_opens_with_its_password()
    {
        Seed();
        var w = Start();
        Press(w, "Options for Folder Reading");
        Shot("28-folder-menu");
        Pick("Make private");
        var d = Dialog("Make folder private");
        Shot("29-make-private");
        Type(d, "Password", "abc");
        Press(d, "Hide folder");
        Until(() => Id(d, "Problem").Contains("at least 4"));
        Type(d, "Password", "secret1");
        Type(d, "Type it again", "secret2");
        Press(d, "Hide folder");
        Until(() => Id(d, "Problem").Contains("don't match"));
        Shot("30-passwords-differ");
        Type(d, "Type it again", "secret1");
        Press(d, "Hide folder");
        Until(() => Id(w, "Status").StartsWith("21 bookmarks"));
        Assert.Null(Find(w, "Folder Reading"));
        Assert.Null(Find(w, "Tag essays"));
        Shot("31-hidden");
        Type(w, "Search", "Aeon");
        Get(w, "Nothing found");
        Type(w, "Search", "");
        Assert.Equal(21, Saved().Bookmarks.Count);

        void Ask()
        {
            if (!Quiet) { w.Focus(); Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT, VirtualKeyShort.KEY_L); }
            else if (Find(w, "Hide private folders", ControlType.Button) is { } hide) hide.Patterns.Invoke.Pattern.Invoke();
            else { Press(w, "Settings"); Press(w, "Show"); }
        }
        Ask();
        d = Dialog("Private folders");
        Type(d, "Password", "wrong");
        Press(d, "Show");
        Until(() => Id(d, "Problem").Contains("doesn't open anything"));
        Shot("32-wrong-password");
        Type(d, "Password", "secret1");
        Press(d, "Show");
        Until(() => Id(w, "Status").StartsWith("Showing 3 of 24"));
        Shot("33-private-open");
        Assert.Equal(21, Saved().Bookmarks.Count);
        Ask();
        Until(() => Id(w, "Status").StartsWith("21 bookmarks"));

        // closing the window hides it too
        Ask();
        d = Dialog("Private folders");
        Type(d, "Password", "secret1");
        Press(d, "Show");
        Get(w, "Hide private folders");
        w.Close();
        Until(() => _app!.GetAllTopLevelWindows(_ui).All(x => !x.Title.StartsWith("Linked v")));
        var info = new System.Diagnostics.ProcessStartInfo(Exe) { UseShellExecute = false };
        info.Environment["LINKED_DATA"] = _data;
        using (var second = System.Diagnostics.Process.Start(info)!) second.WaitForExit(15000);
        Until(() => (w = _app!.GetAllTopLevelWindows(_ui).First(x => x.Title.StartsWith("Linked v"))) is not null);
        Until(() => Id(w, "Status").StartsWith("21 bookmarks"));

        // after a restart, through Settings, then back to a normal folder
        Kill();
        w = Start();
        Until(() => Id(w, "Status").StartsWith("21 bookmarks"));
        Press(w, "Settings");
        Shot("34-settings-private");
        Press(w, "Show");
        d = Dialog("Private folders");
        Type(d, "Password", "secret1");
        Press(d, "Show");
        Press(w, "Options for Folder Reading");
        Shot("35-private-menu");
        Pick("Stop hiding");
        Until(() => Saved().Bookmarks.Count == 24);
    }

    [Fact]
    public void Paste_import_export_backup_and_settings()
    {
        var url = Web("Pasted page");
        Seed();
        var w = Start();
        Press(w, "Import");
        Shot("13-import");
        Type(w, "Links, one per line", $"{url}a\r\n{url}b\r\nreact.dev\r\nmy shopping list\r\n{url}a\r\nhttp://localhost:1/closed");
        Until(() => Find(w, "Check 6 links") is not null);
        PressId(w, "CheckLinks");
        Until(() => Id(w, "LinkSummary") == "3 bookmarks will be added, 3 skipped.", 40);
        Choose(w, "Folder for all", "News");
        Type(w, "Tags for all", "pasted");
        Shot("14-check-links");
        PressId(w, "AddLinks");
        Until(() => Id(w, "Message") == "Added 3 bookmarks");
        Assert.Equal(3, Saved().Bookmarks.Values.Count(b => b.Folder == "News" && b.Tags.Contains("pasted")));

        Press(w, "Export and backup");
        Press(w, "Export");
        Until(() => Id(w, "Message") == "Exported 27 bookmarks");
        Shot("15-export");
        var file = Assert.Single(Directory.GetFiles(Path.Combine(_data, "Backups"), "bookmarks-*.html"));
        Assert.Equal(27, HtmlBookmarks.Read(File.ReadAllText(file))!.Bookmarks.Count);
        Press(w, "Back up now");
        Until(() => Id(w, "Message") == "Backup saved");
        Press(w, "All bookmarks");
        Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_F);
        Press(w, "Add");
        var d = Dialog("Add bookmark");
        Type(d, "URL", "https://after-backup.example");
        Type(d, "Title", "After backup");
        Press(d, "Save");
        Until(() => Saved().Bookmarks.Count == 28);
        Press(w, "Export and backup");
        Press(w, "Restore");
        d = Dialog("Restore this backup?");
        Shot("16-restore");
        Press(d, "Restore");
        Until(() => Saved().Bookmarks.Count == 27);

        Press(w, "Import");
        Press(w, "Choose file...");
        d = Dialog("Choose your bookmarks file");
        Thread.Sleep(800);
        Keyboard.Type(file);
        Keys(VirtualKeyShort.ENTER);
        Until(() => Find(w, "Skip bookmarks I already have") is not null);
        Shot("17-import-file");
        Get(w, "Skip bookmarks I already have", ControlType.CheckBox).AsCheckBox().Toggle();
        PressId(w, "ImportGo");
        Until(() => Id(w, "Message") == "Imported 27 bookmarks");
        Press(w, "Undo");
        Until(() => Saved().Bookmarks.Count == 27);

        Press(w, "Settings");
        Shot("18-settings");
        Get(w, "Suggest tags", ControlType.CheckBox).AsCheckBox().Toggle();
        Until(() => !Settings.Load(Path.Combine(_data, "settings.json")).SuggestTags);
        var check = Get(w, "Check for updates", ControlType.Button);
        check.Patterns.ScrollItem.PatternOrDefault?.ScrollIntoView();
        check.Patterns.Invoke.Pattern.Invoke();
        Until(() => Id(w, "UpdateState") is { Length: > 0 } s && !s.StartsWith("Checking") && !s.StartsWith("Not checked"), 30);
        Mouse.MoveTo(w.BoundingRectangle.Center());
        Mouse.Scroll(-60);
        Shot("19-settings-updates");
    }

    [Fact]
    public void Quick_add_works_from_the_tray_and_a_second_start_shows_the_window()
    {
        var url = Web("Quick page");
        Seed();
        var w = Start();
        w.Close();
        Until(() => _app!.GetAllTopLevelWindows(_ui).All(x => !x.Title.StartsWith("Linked v")));
        Assert.False(_app!.HasExited);
        var sta = new Thread(() => System.Windows.Forms.Clipboard.SetText(url + "quick"));
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        sta.Join();
        Keys(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.KEY_B);
        var d = Dialog("Quick add");
        Until(() => Value(d, "Title") == "Quick page");
        Shot("20-quick-add");
        Press(d, "Save");
        Until(() => Saved().Bookmarks.Count == 25);

        var info = new System.Diagnostics.ProcessStartInfo(Exe) { UseShellExecute = false };
        info.Environment["LINKED_DATA"] = _data;
        using var second = System.Diagnostics.Process.Start(info)!;
        Assert.True(second.WaitForExit(15000));
        Until(() => _app.GetAllTopLevelWindows(_ui).Any(x => x.Title.StartsWith("Linked v")));
    }

    [Fact]
    public void Works_offline_and_finds_the_title_later()
    {
        var w = Start();
        Press(w, "Add");
        var d = Dialog("Add bookmark");
        Type(d, "URL", "http://localhost:8931/later");
        Press(d, "Get title");
        Until(() => Id(d, "TitleState").StartsWith("Couldn't reach"), 30);
        Shot("21-offline");
        Press(d, "Save");
        Row(w, "localhost");
        Assert.True(Assert.Single(Saved().Bookmarks.Values).NeedsTitle);
        Kill();
        Web("Found later");
        w = Start();
        Row(w, "Found later");
        Assert.False(Assert.Single(Saved().Bookmarks.Values).NeedsTitle);
    }

    [Fact]
    public void Ten_thousand_bookmarks_open_and_search_quickly()
    {
        Seed(417);
        var t = System.Diagnostics.Stopwatch.StartNew();
        var w = Start();
        Until(() => Id(w, "Status") == "10,008 bookmarks");
        Assert.True(t.Elapsed.TotalSeconds < 15, $"Start took {t.Elapsed.TotalSeconds:N1} s");
        t.Restart();
        Type(w, "Search", "react 41");
        Until(() => Id(w, "Status").StartsWith("Showing "));
        Assert.True(t.Elapsed.TotalSeconds < 3, $"Search took {t.Elapsed.TotalSeconds:N1} s");
        Shot("22-ten-thousand");
    }
}
