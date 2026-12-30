using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Linked.Core;

namespace Linked.Mac;

/// <summary>Shared look for Import, Export and Settings.</summary>
public abstract class PageBase : UserControl
{
    protected override Type StyleKeyOverride => typeof(UserControl);
    protected Session S { get; }
    protected MainWindow Main { get; }
    private readonly StackPanel _body = new() { Margin = new(28, 16, 28, 28), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ScrollViewer _scroll;

    protected PageBase(Session s, MainWindow main)
    {
        (S, Main) = (s, main);
        Focusable = false;
        _scroll = new() { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        _scroll.SizeChanged += (_, e) => _body.Width = Math.Min(720, Math.Max(200, e.NewSize.Width - 56));
        Content = _scroll;
    }

    protected void Start(string title, bool top = false)
    {
        _body.Children.Clear();
        var back = new Button { HorizontalAlignment = HorizontalAlignment.Left, Margin = new(-12, 0, 0, 0), Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new Icon("back"), new TextBlock { Text = "Bookmarks" } } } }.With("flat");
        AutomationProperties.SetName(back, "Back to bookmarks");
        back.Click += (_, _) => Main.ShowAll();
        Put(back);
        Put(Text(title, "h1"));
        if (top) _scroll.ScrollToHome();
    }

    protected T Put<T>(T e) where T : Control { _body.Children.Add(e); return e; }
    protected static TextBlock Text(string t, string style) { var b = Ui.Text(t, style); b.TextWrapping = TextWrapping.Wrap; return b; }
    protected static Border Card(string style, params Control[] items)
    {
        var p = new StackPanel();
        foreach (var i in items) p.Children.Add(i);
        var b = new Border { Child = p }.With("card");
        if (style != "card") b.Classes.Add(style);
        return b;
    }

    protected static Button Btn(string text, Action click, string? style = null)
    {
        var b = new Button { Content = text, Margin = new(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        if (style is not null) b.Classes.Add(style);
        b.Click += (_, _) => click();
        return b;
    }

    protected static StackPanel Side(params Control[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 6, 0, 0) };
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    /// <summary>A line with a name and explanation on the left and controls on the right.</summary>
    protected static Border Line(string name, string note, params Control[] right) => Line(name, Text(note, "small"), right);
    protected static Border Line(string name, Control note, params Control[] right)
    {
        var d = new DockPanel();
        foreach (var r in right.Reverse())
        {
            DockPanel.SetDock(r, Dock.Right);
            r.VerticalAlignment = VerticalAlignment.Center;
            r.Margin = new(10, 0, 0, 0);
            if ((AutomationProperties.GetName(r) ?? "").Length == 0 && r is not Button) AutomationProperties.SetName(r, name);
            d.Children.Add(r);
        }
        d.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = name, Margin = new(0, 0, 0, 2) }, note } });
        return new Border { Margin = new(0, 0, 0, 4), Child = d }.With("card");
    }

    protected static Border Message(string style, string title, string text, string color, params Control[] buttons)
    {
        var d = new DockPanel();
        if (buttons.Length > 0) { var b = Side(buttons); b.Margin = new(12, 0, -8, 0); DockPanel.SetDock(b, Dock.Right); d.Children.Add(b); }
        var t = new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, Foreground = Ui.Solid(color), TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(t, "Message");
        d.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { t, new TextBlock { Text = text, Foreground = Ui.Solid(color), TextWrapping = TextWrapping.Wrap, FontSize = 13 } } });
        return new Border { Child = d }.With("card").With(style);
    }

    protected static RadioButton Radio(string group, string title, string note, bool on, Action chosen)
    {
        var r = new RadioButton { GroupName = group, IsChecked = on, Margin = new(0, 5), Content = new StackPanel { Children = { new TextBlock { Text = title }, Text(note, "small") } } };
        AutomationProperties.SetName(r, title);
        r.IsCheckedChanged += (_, _) => { if (r.IsChecked == true) chosen(); };
        return r;
    }

    protected static bool IsFileProblem(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException;

    protected async void PickBackupFolder(Action after)
    {
        var start = await Main.StorageProvider.TryGetFolderFromPathAsync(Directory.Exists(S.BackupFolder) ? S.BackupFolder : S.DataFolder);
        var picked = await Main.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose where backups are saved", SuggestedStartLocation = start, AllowMultiple = false });
        if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } path) return;
        S.Change(S.Settings with { BackupFolder = path });
        S.ReadLastBackup();
        after();
    }
}

public sealed class ImportPage : PageBase
{
    private sealed class Pasted(PastedLink link) { public PastedLink Link => link; public string Title = ""; public bool NeedsTitle, On = link.Status == LinkStatus.New; public HashSet<string> Tags = []; public IReadOnlyList<string> Smart = []; }

    private ImportFile? _file;
    private string _fileName = "", _paste = "";
    private long _fileSize;
    private bool _skip = true, _one;

    public ImportPage(Session s, MainWindow main) : base(s, main) => First();

    private void First(string? problem = null)
    {
        Start("Import", problem is not null);
        if (problem is not null) Put(Message("bad", "That file isn't a bookmarks export", problem, "#FFC2C2"));
        var choose = Btn("Choose file...", Choose, "primary");
        choose.Margin = new(0);
        choose.HorizontalAlignment = HorizontalAlignment.Center;
        var drop = Put(new Grid
        {
            Background = Ui.Solid("#252525"), Margin = new(0, 0, 0, 10),
            Children =
            {
                new Avalonia.Controls.Shapes.Rectangle { Stroke = Ui.Solid("#5A5A5A"), StrokeThickness = 2, StrokeDashArray = [4, 3], RadiusX = 8, RadiusY = 8 },
                new StackPanel { Margin = new(20, 26, 20, 26), Spacing = 8, Children = { new Icon("import", 44) { Foreground = Ui.Accent }, new TextBlock { Text = "Drop your bookmarks HTML file here", HorizontalAlignment = HorizontalAlignment.Center }, choose } },
            },
        });
        DragDrop.SetAllowDrop(drop, true);
        drop.AddHandler(DragDrop.DragOverEvent, (object? _, DragEventArgs e) => { e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; });
        drop.AddHandler(DragDrop.DropEvent, async (object? _, DragEventArgs e) => { if (e.Data.GetFiles()?.FirstOrDefault()?.TryGetLocalPath() is { } f) await Load(f); });

        var box = new TextBox { Text = _paste, AcceptsReturn = true, Height = 108, VerticalContentAlignment = VerticalAlignment.Top, Margin = new(0, 8, 0, 4), Watermark = "https://example.com\nhttps://another-site.com\nhttps://one-more.org", TextWrapping = TextWrapping.NoWrap };
        AutomationProperties.SetName(box, "Links, one per line");
        var check = Btn("Check links", async () => await Check(), "primary");
        AutomationProperties.SetAutomationId(check, "CheckLinks");
        void Count() { _paste = box.Text ?? ""; var n = PastedLinks.Split(_paste).Count; check.IsEnabled = n > 0; check.Content = n switch { 0 => "Check links", 1 => "Check 1 link", _ => $"Check {n:N0} links" }; }
        box.TextChanged += (_, _) => Count();
        Count();
        Put(Card("card", new TextBlock { Text = "Or paste links", FontWeight = FontWeight.SemiBold }, Text("One link per line. You can check them before they are saved.", "small"), box, Side(check)));

        Put(Text("Bring in bookmarks from Safari, Chrome, Edge, Firefox, Brave, Opera or any browser that exports HTML.", "dim")).Margin = new(0, 14, 0, 10);
        Put(Card("card", new TextBlock { Text = "How to get the file", FontWeight = FontWeight.SemiBold, Margin = new(0, 0, 0, 4) },
            Text("Safari: File, Export, Bookmarks.\nChrome, Edge, Brave: open the bookmarks manager, then the three-dot menu, then Export.\nFirefox: Bookmarks, Manage bookmarks, Import and Backup, Export Bookmarks to HTML.", "small")));
    }

    // ---- browser file ----

    private async void Choose()
    {
        var types = new FilePickerFileType("Bookmarks export") { Patterns = ["*.html", "*.htm"], AppleUniformTypeIdentifiers = ["public.html"], MimeTypes = ["text/html"] };
        var picked = await Main.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose your bookmarks file", AllowMultiple = false, FileTypeFilter = [types, FilePickerFileTypes.All] });
        if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } path) await Load(path);
    }

    private async Task Load(string path)
    {
        _fileName = Path.GetFileName(path);
        try
        {
            _fileSize = new FileInfo(path).Length;
            if (_fileSize > 200_000_000) { First($"\"{_fileName}\" is too large. Nothing was changed."); return; }
            _file = await Task.Run(() => HtmlBookmarks.Read(File.ReadAllText(path)));
        }
        catch (Exception e) when (IsFileProblem(e)) { First(e.Message); return; }
        if (_file is null || _file.Bookmarks.Count == 0) First($"\"{_fileName}\" has no bookmarks in it. Nothing was changed."); else Preview();
    }

    private (List<Bookmark> Add, int Already) ToAdd()
    {
        HashSet<string> seen = [];
        List<Bookmark> add = [];
        var already = 0;
        foreach (var b in _file!.Bookmarks)
        {
            var known = !seen.Add(Links.Key(b.Url)) || S.Library.FindByUrl(b.Url) is not null;
            if (known) already++;
            if (!known || !_skip) add.Add(_one ? b with { Folder = Library.ImportFolder } : b);
        }
        return (add, already);
    }

    private void Preview()
    {
        Start("Import", true);
        var f = _file!;
        var (_, already) = ToAdd();
        Put(Line(_fileName, $"Exported from a browser, {Math.Max(1, _fileSize / 1024):N0} KB", Btn("Change file", () => First())));
        var stats = Put(new UniformGrid { Rows = 1, Margin = new(-4, 6, -4, 2) });
        foreach (var (n, t) in new[] { (f.Bookmarks.Count, "bookmarks found"), (f.Folders, "folders found"), (already, "already saved or repeated") })
        {
            var c = Card("card", new TextBlock { Text = n.ToString("N0"), FontSize = 26, FontWeight = FontWeight.SemiBold }, Text(t, "small"));
            c.Margin = new(4, 0, 4, 8);
            stats.Children.Add(c);
        }
        var go = Btn("", () =>
        {
            var (items, _) = ToAdd();
            S.Library.AddMany(items, $"Imported {Library.Many(items.Count)}");
            Done($"Imported {Library.Many(items.Count)}", _skip && already > 0 ? $"{already:N0} you already had were skipped." : "", "Import another file");
        }, "primary");
        AutomationProperties.SetAutomationId(go, "ImportGo");
        void Count() { var n = ToAdd().Add.Count; go.Content = $"Import {Library.Many(n)}"; go.IsEnabled = n > 0; }
        var skip = new CheckBox { IsChecked = _skip, Margin = new(0, 8, 0, 4), Content = "Skip bookmarks I already have" };
        skip.IsCheckedChanged += (_, _) => { _skip = skip.IsChecked == true; Count(); };
        Put(Card("card", new TextBlock { Text = "Options", FontWeight = FontWeight.SemiBold }, skip,
            Radio("into", "Keep the browser folders", "Each bookmark goes in its closest folder", !_one, () => { _one = false; Count(); }),
            Radio("into", "Put everything in one folder called \"Imported\"", "You can sort them later", _one, () => { _one = true; Count(); })));
        if (f.NotWebLinks > 0) Put(Text($"{f.NotWebLinks:N0} entries are not web addresses, such as bookmarklets, and will be left out.", "small")).Margin = new(0, 0, 0, 6);
        Count();
        Put(Side(go, Btn("Cancel", () => First())));
    }

    private void Done(string title, string text, string again)
    {
        Start("Import", true);
        Put(Message("good", title, text, "#B8F0C3"));
        Put(Side(Btn("View bookmarks", Main.ShowAll, "primary"), Btn(again, () => First())));
        Main.Did();
    }

    // ---- pasted links ----

    private async Task Check()
    {
        var rows = PastedLinks.Read(_paste, S.Library).Select(l => new Pasted(l)).ToList();
        var todo = rows.Where(r => r.Link.Url is not null).ToList();
        if (S.Settings.AutoFetchTitles && todo.Count > 0)
        {
            Start("Import", true);
            using var cancel = new CancellationTokenSource();
            var bar = new ProgressBar { Maximum = todo.Count, Height = 6, Margin = new(0, 10, 0, 6) };
            var count = Text($"0 of {todo.Count:N0} links", "small");
            Put(Card("card", new TextBlock { Text = "Getting page titles...", FontWeight = FontWeight.SemiBold }, bar, count));
            Put(Side(Btn("Cancel", cancel.Cancel)));
            void Left(object? s, VisualTreeAttachmentEventArgs e) => cancel.Cancel();
            DetachedFromVisualTree += Left;
            using var gate = new SemaphoreSlim(6);
            try
            {
                await Task.WhenAll(todo.Select(async r =>
                {
                    await gate.WaitAsync(cancel.Token);
                    try
                    {
                        var (result, title) = await S.Titles.GetAsync(r.Link.Url!, cancel.Token);
                        r.Title = title;
                        r.NeedsTitle = result == TitleResult.NotReached;
                    }
                    finally { gate.Release(); }
                    bar.Value++;
                    count.Text = $"{bar.Value:N0} of {todo.Count:N0} links";
                }));
            }
            catch (OperationCanceledException) { First(); return; }
            finally { DetachedFromVisualTree -= Left; }
        }
        if (S.Settings.SuggestTags)
        {
            var limits = S.Settings.TagLimits;
            var suggester = new TagSuggester(S.Library);
            foreach (var r in todo) r.Smart = [.. suggester.For(r.Link.Url!, r.Title, 0, limits, S.Settings.RejectedFor(Links.Host(r.Link.Url!))).Take(3)];
        }
        Review(rows);
    }

    private void Review(List<Pasted> rows)
    {
        Start("Import", true);
        Put(Text("Check your links", "h2")).Margin = new(0);
        var summary = Put(Text("", "dim"));
        summary.Margin = new(0, 4, 0, 10);
        AutomationProperties.SetAutomationId(summary, "LinkSummary");
        var folder = new ComboBox { ItemsSource = S.Library.Folders.ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(folder, "Folder for all");
        var tags = new TextBox { Watermark = "Optional" };
        AutomationProperties.SetName(tags, "Tags for all");
        var go = Btn("", () =>
        {
            var all = Library.ParseTags(tags.Text ?? "");
            var items = rows.Where(r => r.On).Select(r => new Bookmark { Url = r.Link.Url!, Title = Shown(r), Folder = (string)folder.SelectedItem!, Tags = [.. all, .. r.Tags], NeedsTitle = r.NeedsTitle }).ToList();
            S.Library.AddMany(items);
            _paste = "";
            Done($"Added {Library.Many(items.Count)}", "", "Paste more links");
            _ = S.FindMissingTitles();
        }, "primary");
        AutomationProperties.SetAutomationId(go, "AddLinks");
        void Count()
        {
            var n = rows.Count(r => r.On);
            var left = rows.Count - n;
            summary.Text = n == 0 ? "There is nothing new to add. Go back to change your links." : $"{Library.Many(n)} will be added{(left > 0 ? $", {left:N0} skipped" : "")}.";
            go.Content = $"Add {Library.Many(n)}";
            go.IsEnabled = n > 0;
        }

        var list = new StackPanel();
        foreach (var r in rows) list.Children.Add(PastedRow(r, Count));
        Put(new Border { Padding = new(0), Child = new ScrollViewer { MaxHeight = 420, Content = list } }.With("card"));

        var both = Put(new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*"), Margin = new(0, 2, 0, 8) });
        var left = new StackPanel { Children = { Text("Folder for all", "label"), folder } };
        var right = new StackPanel { Children = { Text("Tags for all (separate with commas)", "label"), tags } };
        Grid.SetColumn(right, 2);
        both.Children.Add(left);
        both.Children.Add(right);
        Count();
        Put(Side(go, Btn("Back", () => First())));
    }

    private static string Shown(Pasted r) => r.Link.Url is null ? "Not a link" : r.Title.Length > 0 ? r.Title : Links.Host(r.Link.Url);

    private static Control PastedRow(Pasted r, Action changed)
    {
        var (word, back, fore) = r.Link.Status switch
        {
            LinkStatus.New => ("New", "#1F3A24", "#B8F0C3"), LinkStatus.AlreadySaved => ("Already saved", "#463912", "#FFE2A0"),
            LinkStatus.Repeated => ("Repeated", "#463912", "#FFE2A0"), _ => ("Not a link", "#4A2020", "#FFC2C2"),
        };
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("34,1.4*,1.1*,112"), MinHeight = 48, Margin = new(14, 0, 6, 0) };
        var on = new CheckBox { IsChecked = r.On, IsEnabled = r.Link.Status is LinkStatus.New or LinkStatus.AlreadySaved, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0 };
        AutomationProperties.SetName(on, "Add " + Shown(r));
        var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 5, 8, 5), Children = { new TextBlock { Text = Shown(r) + (r.NeedsTitle ? "  (no title yet)" : ""), TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13 }, new TextBlock { Text = r.Link.Url is null ? r.Link.Text : Links.Display(r.Link.Url), TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12, Foreground = Ui.Mute } } };
        var chips = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 4, 0, 0) };
        foreach (var t in r.Smart)
        {
            var c = new Button { Content = "+ " + t }.With("chip").With("smart");
            c.Click += (_, _) =>
            {
                if (!r.Tags.Remove(t)) r.Tags.Add(t);
                var has = r.Tags.Contains(t);
                c.Content = (has ? "✓ " : "+ ") + t;
                c.Classes.Set("picked", has);
            };
            chips.Children.Add(c);
        }
        void Look() { name.Opacity = r.On ? 1 : .55; chips.IsVisible = r.On; }
        on.IsCheckedChanged += (_, _) => { r.On = on.IsChecked == true; Look(); changed(); };
        Look();
        var pill = new Border { Background = Ui.Solid(back), CornerRadius = new(10), Padding = new(8, 1, 8, 2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = word, FontSize = 12, Foreground = Ui.Solid(fore) } };
        Grid.SetColumn(name, 1); Grid.SetColumn(chips, 2); Grid.SetColumn(pill, 3);
        g.Children.Add(on); g.Children.Add(name); g.Children.Add(chips); g.Children.Add(pill);
        return new Border { BorderBrush = Ui.CardLine, BorderThickness = new(0, 0, 0, 1), Child = g };
    }
}

public sealed class ExportPage : PageBase
{
    private string _kind = "html";
    private string? _folder;

    public ExportPage(Session s, MainWindow main) : base(s, main) => Draw();

    private void Draw(Control? message = null)
    {
        Start("Export & backup", message is not null);
        Put(Text("Save a copy of your bookmarks. Everything stays on this Mac.", "dim")).Margin = new(0, -8, 0, 14);
        if (message is not null) Put(message);
        var n = S.Library.Count;
        var per = S.Library.State.Bookmarks.Values.CountBy(b => b.Folder).ToDictionary();
        var what = new ComboBox { MinWidth = 220 };
        var items = new List<string> { $"All bookmarks ({n:N0})" };
        items.AddRange(S.Library.Folders.Select(f => $"Folder: {f} ({per.GetValueOrDefault(f):N0})"));
        what.ItemsSource = items;
        what.SelectedIndex = _folder is null ? 0 : S.Library.Folders.IndexOf(_folder) + 1;
        what.SelectionChanged += (_, _) => _folder = what.SelectedIndex < 1 ? null : S.Library.Folders[what.SelectedIndex - 1];
        AutomationProperties.SetName(what, "What to export");
        var label = new TextBlock { Text = "What to export", VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 10, 0) };
        var pick = Side(label, what);
        void Kind(string k) { _kind = k; pick.IsVisible = k != "db"; }
        var card = Card("card", new TextBlock { Text = "Export as", FontWeight = FontWeight.SemiBold, Margin = new(0, 0, 0, 4) },
            Radio("as", "Browser HTML", "Can be imported into any browser", _kind == "html", () => Kind("html")),
            Radio("as", "JSON", "Includes tags and notes", _kind == "json", () => Kind("json")),
            Radio("as", "Full backup", "The whole library and your settings, for restoring later", _kind == "db", () => Kind("db")), pick, Side(Btn("Export", Export, "primary")));
        Kind(_kind);
        Put(card);

        Put(Text("Backups", "h2"));
        Put(Line("Backup location", Text(S.BackupFolder, "path"), Btn("Change", () => PickBackupFolder(() => Draw())), Btn("Back up now", BackUp)));
        IReadOnlyList<BackupInfo> list = [];
        try { list = S.Backups.List(); } catch (Exception e) when (IsFileProblem(e)) { }
        if (list.Count == 0) Put(Text("No backups yet.", "dim")).Margin = new(0, 8, 0, 0);
        foreach (var b in list.Take(30)) Put(Line(char.ToUpper(MainWindow.When(b.When)[0]) + MainWindow.When(b.When)[1..], $"{Library.Many(b.Count)}, {Math.Max(1, b.Size / 1024):N0} KB", Btn("Restore", () => _ = Restore(b))));
    }

    private Border Good(string title, string path) => Message("good", title, path, "#B8F0C3", Btn("Open folder", () => Session.ShowFolder(Path.GetDirectoryName(path)!)));
    private Border Bad(string title, Exception e) => Message("bad", title, e.Message, "#FFC2C2", Btn("Change folder", () => PickBackupFolder(() => Draw())));

    private void Export()
    {
        if (_kind == "db") { BackUp(); return; }
        var items = S.Library.State.Bookmarks.Values.Where(b => _folder is null || b.Folder == _folder).ToList();
        try
        {
            Directory.CreateDirectory(S.BackupFolder);
            var path = Path.Combine(S.BackupFolder, $"bookmarks-{DateTime.Now:yyyy-MM-dd}.{_kind}");
            if (File.Exists(path)) path = Path.Combine(S.BackupFolder, $"bookmarks-{DateTime.Now:yyyy-MM-dd-HHmmss}.{_kind}");
            File.WriteAllText(path, _kind == "html" ? HtmlBookmarks.Write(items) : JsonExport.Write(items));
            Draw(Good($"Exported {Library.Many(items.Count)}", path));
        }
        catch (Exception e) when (IsFileProblem(e)) { Draw(Bad("Export failed", e)); }
    }

    private void BackUp()
    {
        try { Draw(Good("Backup saved", S.BackUpNow())); }
        catch (Exception e) when (IsFileProblem(e)) { Draw(Bad("Backup failed", e)); }
    }

    private async Task Restore(BackupInfo b)
    {
        var d = new ConfirmDialog("Restore this backup?", $"Your library ({Library.Many(S.Library.Count)}) will be replaced with the backup from {MainWindow.When(b.When)} ({Library.Many(b.Count)}). You can undo this right after.", "Restore", "primary");
        if (await d.ShowDialog<bool?>(Main) != true) return;
        try
        {
            S.Library.Replace(Backups.Read(b.Path), $"Restored {Library.Many(b.Count)}");
            Draw();
            Main.Did();
        }
        catch (Exception e) when (IsFileProblem(e)) { Draw(Bad("This backup can't be read", e)); }
    }
}

public sealed class SettingsPage : PageBase
{
    private enum Step { Idle, Checking, Latest, Available, Loading, Ready, NotSetUp, Failed }
    private static Step _step = Step.Idle;
    private static UpdateCheck? _update;
    private static string _installer = "";
    private double _done;
    private CancellationTokenSource? _download;
    private readonly ContentControl _updates = new() { Focusable = false };

    public SettingsPage(Session s, MainWindow main) : base(s, main)
    {
        if (_step is Step.Checking or Step.Loading) _step = Step.Idle;
        DetachedFromVisualTree += (_, _) => _download?.Cancel();
        Draw();
    }

    private static readonly string[] Keys = ["Cmd + Alt + B", "Cmd + Alt + S", "Cmd + Shift + F9"];
    private static string Symbols(string keys) => keys.Replace("Cmd", "⌘").Replace("Alt", "⌥").Replace("Shift", "⇧").Replace(" + ", " ");

    private void Draw()
    {
        var c = S.Settings;
        Start("Settings");
        Put(Text("Changes are saved right away.", "dim")).Margin = new(0, -8, 0, 0);
        Put(Text("Bookmarks", "h2"));
        Put(Line("Get titles automatically", "Fills in the page title when you paste a link", Switch(c.AutoFetchTitles, v => S.Change(S.Settings with { AutoFetchTitles = v }))));
        Put(Line("Suggest tags", "Based on the site, the page title and your own tags. You choose which to add.", Switch(c.SuggestTags, v => S.Change(S.Settings with { SuggestTags = v }))));
        if (c.SuggestTags)
        {
            int[] most = [3, 5, 7, 10], fresh = [0, 1, 2, 3, 5];
            Put(Line("Most tags to suggest", "How many tags Linked suggests for one bookmark", Pick([.. most.Select(x => x.ToString())], Near(c.MaxSuggestedTags, most), i => S.Change(S.Settings with { MaxSuggestedTags = most[i] }))));
            Put(Line("Most new tags", "Of those, how many may be tags you have not used before. The rest come from tags you already have.", Pick([.. fresh.Select(x => x.ToString())], Near(c.MaxNewTags, fresh), i => S.Change(S.Settings with { MaxNewTags = fresh[i] }))));
            Put(Line("Tag my library", "Looks through your bookmarks and shows tags you could add. You check the list first. Nothing changes until you press Add.", Btn("Review suggestions", () => _ = RetagPreview())));
        }
        Put(Line("Ask before deleting", "Shows a confirmation first", Switch(c.ConfirmDelete, v => S.Change(S.Settings with { ConfirmDelete = v }))));
        Put(Line("Quick add shortcut", "Copy a link in any program, then press the keys to save it. The app stays running in the menu bar.", Switch(c.QuickAdd, v => { S.Change(S.Settings with { QuickAdd = v }); Draw(); })));
        if (c.QuickAdd)
        {
            var note = Text(App.Current.HotkeyFailed ? "Another program already uses these keys. Pick different ones." : "Pick keys your other programs do not use", "small");
            if (App.Current.HotkeyFailed) note.Foreground = Ui.Solid("#FFD079");
            Put(Line("Shortcut keys", note, Btn("Try it", () => _ = App.Current.QuickAdd()), Pick([.. Keys.Select(Symbols)], Math.Max(0, Array.IndexOf(Keys, c.QuickAddKeys)), i => { S.Change(S.Settings with { QuickAddKeys = Keys[i] }); Draw(); })));
        }
        var browsers = Enum.GetValues<OpenWith>().Where(b => Session.IsInstalled(b) || b == c.OpenWith).ToList();
        static string Label(OpenWith b) => b switch { OpenWith.Edge => "Microsoft Edge", OpenWith.Chrome => "Google Chrome", OpenWith.Firefox => "Firefox", OpenWith.Brave => "Brave", OpenWith.Safari => "Safari", _ => "System default" };
        Put(Line("Open links in", "Which browser opens your bookmarks", Pick([.. browsers.Select(Label)], Math.Max(0, browsers.IndexOf(c.OpenWith)), i => S.Change(S.Settings with { OpenWith = browsers[i] }))));

        Put(Text("Storage and backup", "h2"));
        Put(Line("Database location", Text(S.DatabasePath, "path"), Btn("Open folder", () => Session.ShowFolder(S.DataFolder))));
        Put(Line("Backup folder", Text(S.BackupFolder, "path"), Btn("Change", () => PickBackupFolder(Draw))));
        Put(Line("Automatic backup", "Saves a copy without asking", Switch(c.AutoBackup, v => { S.Change(S.Settings with { AutoBackup = v }); Draw(); })));
        if (c.AutoBackup)
        {
            string[] often = ["Daily", "Weekly", "Every time I close the app"];
            int[] keep = [5, 10, 30];
            Put(Line("How often", "When automatic backups run", Pick(often, (int)c.Frequency, i => S.Change(S.Settings with { Frequency = (BackupFrequency)i }))));
            Put(Line("Backups to keep", "Older ones are deleted", Pick([.. keep.Select(x => x.ToString())], Math.Max(0, Array.IndexOf(keep, c.KeepBackups)), i => S.Change(S.Settings with { KeepBackups = keep[i] }))));
        }

        Put(Text("About", "h2"));
        Put(Line("Linked", "Version " + Session.VersionText));
        Put(_updates);
        DrawUpdates();
    }

    private static int Near(int value, int[] options) => Array.IndexOf(options, options.OrderBy(o => Math.Abs(o - value)).First());

    private async Task RetagPreview()
    {
        var limits = S.Settings.TagLimits;
        var changes = new TagSuggester(S.Library).Retag(limits, host => S.Settings.RejectedFor(host));
        await new RetagDialog(S, changes).ShowDialog<bool?>(Main);
        Draw();
    }

    private void DrawUpdates()
    {
        var v = _update?.Version;
        var (text, color, buttons) = _step switch
        {
            Step.Checking => ("Checking for updates...", "", Array.Empty<Control>()),
            Step.Latest => ("You have the latest version.", "#8AE29B", [Btn("Check for updates", Look)]),
            Step.Available => ($"Version {v} is available ({_update!.Size / 1048576.0:N0} MB)", "#0A84FF", [Btn("Download update", Get, "primary")]),
            Step.Loading => ($"Downloading version {v}... {_done:P0}", "", [Btn("Cancel", () => _download?.Cancel())]),
            Step.Ready => ($"Version {v} is downloaded. Open it, then drag Linked onto Applications.", "#0A84FF", [Btn("Open update", Install, "primary")]),
            Step.NotSetUp => ("Updates are not available online yet.", "#FFD079", [Btn("Check again", Look)]),
            Step.Failed => ("Couldn't get updates. Check your internet connection and try again.", "#FFB0B0", [Btn("Try again", Look)]),
            _ => (S.Settings.LastUpdateCheck is { } t ? "Last checked: " + MainWindow.When(t) : "Not checked yet", "", new Control[] { Btn("Check for updates", Look) }),
        };
        var note = Text(text, "small");
        AutomationProperties.SetAutomationId(note, "UpdateState");
        if (color.Length > 0) note.Foreground = Ui.Solid(color);
        _updates.Content = Line("Updates", note, buttons);
    }

    private void Go(Step s) { _step = s; DrawUpdates(); }

    private async void Look()
    {
        Go(Step.Checking);
        _update = await S.Updates.CheckAsync(Session.Version);
        if (_update.Status != UpdateStatus.NotReached) S.Change(S.Settings with { LastUpdateCheck = DateTime.Now });
        Go(_update.Status switch { UpdateStatus.Available => Step.Available, UpdateStatus.UpToDate => Step.Latest, UpdateStatus.NotSetUp => Step.NotSetUp, _ => Step.Failed });
    }

    private async void Get()
    {
        _download = new();
        _done = 0;
        Go(Step.Loading);
        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "LinkedUpdate");
            Directory.CreateDirectory(dir);
            _installer = Path.Combine(dir, $"Linked-{_update!.Version}-mac.dmg");
            await S.Updates.DownloadAsync(_update, _installer, new Progress<double>(p => { if (_step == Step.Loading && p - _done >= .01) { _done = p; DrawUpdates(); } }), _download.Token);
            Go(Step.Ready);
        }
        catch (OperationCanceledException) { Go(Step.Available); }
        catch (Exception e) when (IsFileProblem(e) || e is System.Net.Http.HttpRequestException) { Go(Step.Failed); }
        finally { _download.Dispose(); _download = null; }
    }

    /// <summary>The downloaded disk image opens in Finder. The person drags the new Linked over the old one.</summary>
    private void Install()
    {
        var start = new System.Diagnostics.ProcessStartInfo("/usr/bin/open") { UseShellExecute = false };
        start.ArgumentList.Add(_installer);
        try { System.Diagnostics.Process.Start(start)?.Dispose(); } catch (System.ComponentModel.Win32Exception) { return; }
        App.Current.Quit(true);
    }

    private static ToggleSwitch Switch(bool on, Action<bool> set)
    {
        var c = new ToggleSwitch { IsChecked = on, OnContent = null, OffContent = null };
        c.IsCheckedChanged += (_, _) => set(c.IsChecked == true);
        return c;
    }

    private static ComboBox Pick(string[] labels, int now, Action<int> set)
    {
        var c = new ComboBox { ItemsSource = labels, SelectedIndex = now, MinWidth = 160 };
        c.SelectionChanged += (_, _) => { if (c.SelectedIndex >= 0 && c.SelectedIndex != now) { now = c.SelectedIndex; set(now); } };
        return c;
    }
}
