using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Linked.Core;
using Microsoft.Win32;

namespace Linked.App;

/// <summary>Shared look for Import, Export and Settings.</summary>
public abstract class PageBase : UserControl
{
    protected Session S { get; }
    protected MainWindow Main { get; }
    private readonly StackPanel _body = new() { MaxWidth = 720, Margin = new(28, 16, 28, 28), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ScrollViewer _scroll;

    protected PageBase(Session s, MainWindow main)
    {
        (S, Main) = (s, main);
        Focusable = false;
        _scroll = new() { Content = new DockPanel { LastChildFill = false, Children = { _body } }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        ((DockPanel)_scroll.Content).SizeChanged += (_, e) => _body.Width = Math.Min(720, Math.Max(200, e.NewSize.Width - 56));
        Content = _scroll;
    }

    protected Style Of(string key) => (Style)FindResource(key);

    protected void Start(string title, bool top = false)
    {
        _body.Children.Clear();
        var back = new Button { Style = Of("Flat"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new(-12, 0, 0, 0), Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { new Icon { Kind = "back", Margin = new(0, 0, 6, 0) }, new TextBlock { Text = "Bookmarks" } } } };
        AutomationProperties.SetName(back, "Back to bookmarks");
        back.Click += (_, _) => Main.ShowAll();
        Put(back);
        Put(Text(title, "H1"));
        if (top) _scroll.ScrollToTop();
    }

    protected T Put<T>(T e) where T : UIElement { _body.Children.Add(e); return e; }
    protected TextBlock Text(string t, string style) => new() { Text = t, Style = Of(style) };
    protected Border Card(string style, params UIElement[] items)
    {
        var p = new StackPanel();
        foreach (var i in items) p.Children.Add(i);
        return new() { Style = Of(style), Child = p };
    }

    protected Button Button(string text, Action click, string? style = null)
    {
        var b = new Button { Content = text, Margin = new(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        if (style is not null) b.Style = Of(style);
        b.Click += (_, _) => click();
        return b;
    }

    protected static StackPanel Side(params UIElement[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(0, 6, 0, 0) };
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    /// <summary>A line with a name and explanation on the left and controls on the right.</summary>
    protected Border Line(string name, string note, params FrameworkElement[] right) => Line(name, Text(note, "Small"), right);
    protected Border Line(string name, FrameworkElement note, params FrameworkElement[] right)
    {
        var d = new DockPanel();
        foreach (var r in right.Reverse()) { DockPanel.SetDock(r, Dock.Right); r.VerticalAlignment = VerticalAlignment.Center; r.Margin = new(10, 0, 0, 0); if (AutomationProperties.GetName(r).Length == 0 && r is not System.Windows.Controls.Button) AutomationProperties.SetName(r, name); d.Children.Add(r); }
        d.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = name, Margin = new(0, 0, 0, 2) }, note } });
        return new() { Style = Of("CardBox"), Margin = new(0, 0, 0, 4), Child = d };
    }

    protected Border Message(string style, string title, string text, string color, params UIElement[] buttons)
    {
        var d = new DockPanel();
        if (buttons.Length > 0) { var b = Side(buttons); b.Margin = new(12, 0, -8, 0); DockPanel.SetDock(b, Dock.Right); d.Children.Add(b); }
        var t = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Foreground = Ui.Solid(color), TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(t, "Message");
        d.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { t, new TextBlock { Text = text, Foreground = Ui.Solid(color), TextWrapping = TextWrapping.Wrap, FontSize = 13 } } });
        return new() { Style = Of(style), Child = d };
    }

    protected RadioButton Radio(string group, string title, string note, bool on, Action chosen)
    {
        var r = new RadioButton { GroupName = group, IsChecked = on, Content = new StackPanel { Children = { new TextBlock { Text = title }, Text(note, "Small") } } };
        AutomationProperties.SetName(r, title);
        r.Checked += (_, _) => chosen();
        return r;
    }

    protected static bool IsFileProblem(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException;

    protected void PickBackupFolder(Action after)
    {
        var d = new OpenFolderDialog { Title = "Choose where backups are saved", InitialDirectory = Directory.Exists(S.BackupFolder) ? S.BackupFolder : S.DataFolder };
        if (d.ShowDialog(Main) != true) return;
        S.Change(S.Settings with { BackupFolder = d.FolderName });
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
        if (problem is not null) Put(Message("BadBox", "That file isn't a bookmarks export", problem, "#FFC2C2"));
        var choose = Button("Choose file...", Choose, "Primary");
        choose.Margin = new(0);
        choose.HorizontalAlignment = HorizontalAlignment.Center;
        var drop = Put(new Grid
        {
            AllowDrop = true, Background = Ui.Solid("#252525"), Margin = new(0, 0, 0, 10),
            Children =
            {
                new System.Windows.Shapes.Rectangle { Stroke = Ui.Solid("#5A5A5A"), StrokeThickness = 2, StrokeDashArray = [4, 3], RadiusX = 8, RadiusY = 8 },
                new StackPanel { Margin = new(20, 26, 20, 26), Children = { new Icon { Kind = "import", Size = 44, Foreground = (Brush)FindResource("Accent") }, new TextBlock { Text = "Drop your bookmarks HTML file here", HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 8, 0, 10) }, choose } },
            },
        });
        drop.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        drop.Drop += async (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } f) await Load(f[0]); };

        var box = new TextBox { Text = _paste, AcceptsReturn = true, Height = 108, VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new(0, 8, 0, 4) };
        Ui.SetHint(box, "https://example.com\nhttps://another-site.com\nhttps://one-more.org");
        AutomationProperties.SetName(box, "Links, one per line");
        var check = Button("Check links", async () => await Check(), "Primary");
        AutomationProperties.SetAutomationId(check, "CheckLinks");
        void Count() { _paste = box.Text; var n = PastedLinks.Split(_paste).Count; check.IsEnabled = n > 0; check.Content = n switch { 0 => "Check links", 1 => "Check 1 link", _ => $"Check {n:N0} links" }; }
        box.TextChanged += (_, _) => Count();
        Count();
        Put(Card("CardBox", new TextBlock { Text = "Or paste links", FontWeight = FontWeights.SemiBold }, Text("One link per line. You can check them before they are saved.", "Small"), box, Side(check)));

        Put(Text("Bring in bookmarks from Chrome, Edge, Firefox, Brave, Opera or any browser that exports HTML.", "Dim")).Margin = new(0, 14, 0, 10);
        Put(Card("CardBox", new TextBlock { Text = "How to get the file", FontWeight = FontWeights.SemiBold, Margin = new(0, 0, 0, 4) },
            Text("Chrome, Edge, Brave: open the bookmarks or favorites manager, then the three-dot menu, then Export.\nFirefox: Bookmarks, Manage bookmarks, Import and Backup, Export Bookmarks to HTML.", "Small")));
    }

    // ---- browser file ----

    private async void Choose()
    {
        var d = new OpenFileDialog { Title = "Choose your bookmarks file", Filter = "Bookmarks export (*.html;*.htm)|*.html;*.htm|All files|*.*" };
        if (d.ShowDialog(Main) == true) await Load(d.FileName);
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
        var (add, already) = ToAdd();
        Put(Line(_fileName, $"Exported from a browser, {Math.Max(1, _fileSize / 1024):N0} KB", Button("Change file", () => First())));
        var stats = Put(new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new(-4, 6, -4, 2) });
        foreach (var (n, t) in new[] { (f.Bookmarks.Count, "bookmarks found"), (f.Folders, "folders found"), (already, "already saved or repeated") })
        {
            var c = Card("CardBox", new TextBlock { Text = n.ToString("N0"), FontSize = 26, FontWeight = FontWeights.SemiBold }, Text(t, "Small"));
            c.Margin = new(4, 0, 4, 8);
            stats.Children.Add(c);
        }
        var go = Button("", () =>
        {
            var (items, _) = ToAdd();
            S.Library.AddMany(items, $"Imported {Library.Many(items.Count)}");
            Done($"Imported {Library.Many(items.Count)}", _skip && already > 0 ? $"{already:N0} you already had were skipped." : "", "Import another file");
        }, "Primary");
        AutomationProperties.SetAutomationId(go, "ImportGo");
        void Count() { var n = ToAdd().Add.Count; go.Content = $"Import {Library.Many(n)}"; go.IsEnabled = n > 0; }
        var skip = new CheckBox { IsChecked = _skip, Margin = new(0, 8, 0, 4), Content = "Skip bookmarks I already have" };
        Ui.OnToggle(skip, v => { _skip = v; Count(); });
        Put(Card("CardBox", new TextBlock { Text = "Options", FontWeight = FontWeights.SemiBold }, skip,
            Radio("into", "Keep the browser folders", "Each bookmark goes in its closest folder", !_one, () => _one = false),
            Radio("into", "Put everything in one folder called \"Imported\"", "You can sort them later", _one, () => _one = true)));
        if (f.NotWebLinks > 0) Put(Text($"{f.NotWebLinks:N0} entries are not web addresses, such as bookmarklets, and will be left out.", "Small")).Margin = new(0, 0, 0, 6);
        Count();
        Put(Side(go, Button("Cancel", () => First())));
    }

    private void Done(string title, string text, string again)
    {
        Start("Import", true);
        Put(Message("GoodBox", title, text, "#B8F0C3"));
        Put(Side(Button("View bookmarks", Main.ShowAll, "Primary"), Button(again, () => First())));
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
            var bar = new ProgressBar { Maximum = todo.Count, Height = 6, Margin = new(0, 10, 0, 6), Foreground = (Brush)FindResource("Accent") };
            var count = Text($"0 of {todo.Count:N0} links", "Small");
            Put(Card("CardBox", new TextBlock { Text = "Getting page titles...", FontWeight = FontWeights.SemiBold }, bar, count));
            Put(Side(Button("Cancel", cancel.Cancel)));
            void Left(object s, RoutedEventArgs e) => cancel.Cancel();
            Unloaded += Left;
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
                    count.Text = $"{++bar.Value:N0} of {todo.Count:N0} links";
                }));
            }
            catch (OperationCanceledException) { First(); return; }
            finally { Unloaded -= Left; }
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
        Put(Text("Check your links", "H2")).Margin = new(0);
        var summary = Put(Text("", "Dim"));
        summary.Margin = new(0, 4, 0, 10);
        AutomationProperties.SetAutomationId(summary, "LinkSummary");
        var folder = new ComboBox { ItemsSource = S.Library.Folders, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(folder, "Folder for all");
        var tags = new TextBox();
        Ui.SetHint(tags, "Optional");
        AutomationProperties.SetName(tags, "Tags for all");
        var go = Button("", () =>
        {
            var all = Library.ParseTags(tags.Text);
            var items = rows.Where(r => r.On).Select(r => new Bookmark { Url = r.Link.Url!, Title = Shown(r), Folder = (string)folder.SelectedItem, Tags = [.. all, .. r.Tags], NeedsTitle = r.NeedsTitle }).ToList();
            S.Library.AddMany(items);
            _paste = "";
            Done($"Added {Library.Many(items.Count)}", "", "Paste more links");
            _ = S.FindMissingTitles();
        }, "Primary");
        AutomationProperties.SetAutomationId(go, "AddLinks");
        void Count()
        {
            var n = rows.Count(r => r.On);
            var left = rows.Count - n;
            summary.Text = n == 0 ? "There is nothing new to add. Go back to change your links." : $"{Library.Many(n)} will be added{(left > 0 ? $", {left:N0} skipped" : "")}.";
            go.Content = $"Add {Library.Many(n)}";
            go.IsEnabled = n > 0;
        }

        var list = new ListBox { Background = Brushes.Transparent, BorderThickness = new(0), Padding = new(0), MaxHeight = 420, Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        var plain = new Style(typeof(ListBoxItem));
        var t = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        plain.Setters.Add(new Setter(TemplateProperty, t));
        plain.Setters.Add(new Setter(FocusableProperty, false));
        list.ItemContainerStyle = plain;
        list.ItemsSource = rows.Select(r => PastedRow(r, Count)).ToList();
        Put(new Border { Style = Of("CardBox"), Padding = new(0), Child = list });

        var both = Put(new Grid { ColumnDefinitions = { new(), new() { Width = new(12) }, new() }, Margin = new(0, 2, 0, 8) });
        var left = new StackPanel { Children = { Text("Folder for all", "Label"), folder } };
        var right = new StackPanel { Children = { Text("Tags for all (separate with commas)", "Label"), tags } };
        Grid.SetColumn(right, 2);
        both.Children.Add(left);
        both.Children.Add(right);
        Count();
        Put(Side(go, Button("Back", () => First())));
    }

    private static string Shown(Pasted r) => r.Link.Url is null ? "Not a link" : r.Title.Length > 0 ? r.Title : Links.Host(r.Link.Url);

    private FrameworkElement PastedRow(Pasted r, Action changed)
    {
        var (word, back, fore) = r.Link.Status switch
        {
            LinkStatus.New => ("New", "#1F3A24", "#B8F0C3"), LinkStatus.AlreadySaved => ("Already saved", "#463912", "#FFE2A0"),
            LinkStatus.Repeated => ("Repeated", "#463912", "#FFE2A0"), _ => ("Not a link", "#4A2020", "#FFC2C2"),
        };
        var g = new Grid { ColumnDefinitions = { new() { Width = new(34) }, new() { Width = new(1.4, GridUnitType.Star) }, new() { Width = new(1.1, GridUnitType.Star) }, new() { Width = new(112) } }, MinHeight = 48, Margin = new(14, 0, 6, 0) };
        var on = new CheckBox { IsChecked = r.On, IsEnabled = r.Link.Status is LinkStatus.New or LinkStatus.AlreadySaved, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(on, "Add " + Shown(r));
        var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 5, 8, 5), Children = { new TextBlock { Text = Shown(r) + (r.NeedsTitle ? "  (no title yet)" : ""), TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13 }, new TextBlock { Text = r.Link.Url is null ? r.Link.Text : Links.Display(r.Link.Url), TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12, Foreground = (Brush)FindResource("Mute") } } };
        var chips = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 4, 0, 0) };
        foreach (var t in r.Smart)
        {
            var c = new Button { Content = "+ " + t, Style = Of("SmartChip") };
            c.Click += (_, _) =>
            {
                if (!r.Tags.Remove(t)) r.Tags.Add(t);
                var has = r.Tags.Contains(t);
                c.Content = (has ? "✓ " : "+ ") + t;
                if (has) { c.Background = (Brush)FindResource("Accent"); c.Foreground = Brushes.Black; } else { c.ClearValue(BackgroundProperty); c.ClearValue(ForegroundProperty); }
            };
            chips.Children.Add(c);
        }
        void Look() { name.Opacity = r.On ? 1 : .55; chips.Show(r.On); }
        Ui.OnToggle(on, v => { r.On = v; Look(); changed(); });
        Look();
        var pill = new Border { Background = Ui.Solid(back), CornerRadius = new(10), Padding = new(8, 1, 8, 2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = word, FontSize = 12, Foreground = Ui.Solid(fore) } };
        Grid.SetColumn(name, 1); Grid.SetColumn(chips, 2); Grid.SetColumn(pill, 3);
        g.Children.Add(on); g.Children.Add(name); g.Children.Add(chips); g.Children.Add(pill);
        return new Border { BorderBrush = (Brush)FindResource("CardLine"), BorderThickness = new(0, 0, 0, 1), Child = g };
    }
}

public sealed class ExportPage : PageBase
{
    private string _kind = "html";
    private string? _folder;

    public ExportPage(Session s, MainWindow main) : base(s, main) => Draw();

    private void Draw(UIElement? message = null)
    {
        Start("Export & backup", message is not null);
        Put(Text("Save a copy of your bookmarks. Everything stays on this PC.", "Dim")).Margin = new(0, -8, 0, 14);
        if (message is not null) Put(message);
        var n = S.Library.Count;
        var per = S.Library.State.Bookmarks.Values.CountBy(b => b.Folder).ToDictionary();
        var what = new ComboBox { MinWidth = 220 };
        what.Items.Add($"All bookmarks ({n:N0})");
        foreach (var f in S.Library.Folders) what.Items.Add($"Folder: {f} ({per.GetValueOrDefault(f):N0})");
        what.SelectedIndex = _folder is null ? 0 : S.Library.Folders.IndexOf(_folder) + 1;
        what.SelectionChanged += (_, _) => _folder = what.SelectedIndex < 1 ? null : S.Library.Folders[what.SelectedIndex - 1];
        AutomationProperties.SetName(what, "What to export");
        var label = new TextBlock { Text = "What to export", VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 10, 0) };
        var pick = Side(label, what);
        void Kind(string k) { _kind = k; pick.Show(k != "db"); }
        var card = Card("CardBox", new TextBlock { Text = "Export as", FontWeight = FontWeights.SemiBold, Margin = new(0, 0, 0, 4) },
            Radio("as", "Browser HTML", "Can be imported into any browser", _kind == "html", () => Kind("html")),
            Radio("as", "JSON", "Includes tags and notes", _kind == "json", () => Kind("json")),
            Radio("as", "Full backup", "The whole library and your settings, for restoring later", _kind == "db", () => Kind("db")), pick, Side(Button("Export", Export, "Primary")));
        Kind(_kind);
        Put(card);

        Put(Text("Backups", "H2"));
        Put(Line("Backup location", Text(S.BackupFolder, "PathText"), Button("Change", () => PickBackupFolder(() => Draw())), Button("Back up now", BackUp)));
        IReadOnlyList<BackupInfo> list = [];
        try { list = S.Backups.List(); } catch (Exception e) when (IsFileProblem(e)) { }
        if (list.Count == 0) Put(Text("No backups yet.", "Dim")).Margin = new(0, 8, 0, 0);
        foreach (var b in list.Take(30)) Put(Line(char.ToUpper(MainWindow.When(b.When)[0]) + MainWindow.When(b.When)[1..], $"{Library.Many(b.Count)}, {Math.Max(1, b.Size / 1024):N0} KB", Button("Restore", () => Restore(b))));
    }

    private Border Good(string title, string path) => Message("GoodBox", title, path, "#B8F0C3", Button("Open folder", () => Session.ShowFolder(Path.GetDirectoryName(path)!)));
    private Border Bad(string title, Exception e) => Message("BadBox", title, e.Message, "#FFC2C2", Button("Change folder", () => PickBackupFolder(() => Draw())));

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

    private void Restore(BackupInfo b)
    {
        var d = new ConfirmDialog("Restore this backup?", $"Your library ({Library.Many(S.Library.PublicCount)}) will be replaced with the backup from {MainWindow.When(b.When)} ({Library.Many(b.Count)}). You can undo this right after.", "Restore", "Primary") { Owner = Main };
        if (d.ShowDialog() != true) return;
        try
        {
            var (state, hidden) = Backups.ReadAll(b.Path);
            S.Library.Replace(state, $"Restored {Library.Many(b.Count)}", hidden);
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
        Unloaded += (_, _) => _download?.Cancel();
        Draw();
    }

    private void Draw()
    {
        var c = S.Settings;
        Start("Settings");
        Put(Text("Changes are saved right away.", "Dim")).Margin = new(0, -8, 0, 0);
        Put(Text("Bookmarks", "H2"));
        Put(Line("Get titles automatically", "Fills in the page title when you paste a link", Switch(c.AutoFetchTitles, v => S.Change(S.Settings with { AutoFetchTitles = v }))));
        Put(Line("Suggest tags", "Based on the site, the page title and your own tags. You choose which to add.", Switch(c.SuggestTags, v => S.Change(S.Settings with { SuggestTags = v }))));
        if (c.SuggestTags)
        {
            Put(Line("Most tags to suggest", "How many tags Linked suggests for one bookmark", Pick(["3", "5", "7", "10"], Near(c.MaxSuggestedTags, 3, 5, 7, 10), v => S.Change(S.Settings with { MaxSuggestedTags = int.Parse(v) }))));
            Put(Line("Most new tags", "Of those, how many may be tags you have not used before. The rest come from tags you already have.", Pick(["0", "1", "2", "3", "5"], Near(c.MaxNewTags, 0, 1, 2, 3, 5), v => S.Change(S.Settings with { MaxNewTags = int.Parse(v) }))));
            Put(Line("Tag my library", "Looks through your bookmarks and shows tags you could add. You check the list first. Nothing changes until you press Add.", Button("Review suggestions", RetagPreview)));
        }
        Put(Line("Ask before deleting", "Shows a confirmation first", Switch(c.ConfirmDelete, v => S.Change(S.Settings with { ConfirmDelete = v }))));
        Put(Line("Quick add shortcut", "Copy a link in any program, then press the keys to save it. The app stays running near the clock.", Switch(c.QuickAdd, v => { S.Change(S.Settings with { QuickAdd = v }); Draw(); })));
        if (c.QuickAdd)
        {
            var note = Text(App.Current.HotkeyFailed ? "Another program already uses these keys. Pick different ones." : "Pick keys your other programs do not use", "Small");
            if (App.Current.HotkeyFailed) note.Foreground = Ui.Solid("#FFD079");
            Put(Line("Shortcut keys", note, Button("Try it", App.Current.QuickAdd), Pick(["Ctrl + Alt + B", "Ctrl + Alt + S", "Ctrl + Shift + F9"], c.QuickAddKeys, k => { S.Change(S.Settings with { QuickAddKeys = k }); Draw(); })));
        }
        Put(Line("Private folders", $"Right-click a folder and choose Make private. Press {MainWindow.PrivateKeys} to show or hide private folders. They also hide when you close the window.", Button(S.Library.HasOpenPrivate ? "Hide" : "Show", Main.TogglePrivate)));
        var browsers = Enum.GetValues<OpenWith>().Where(b => Session.IsInstalled(b) || b == c.OpenWith).ToList();
        static string Label(OpenWith b) => b switch { OpenWith.Edge => "Microsoft Edge", OpenWith.Chrome => "Google Chrome", OpenWith.Firefox => "Firefox", OpenWith.Brave => "Brave", _ => "System default" };
        Put(Line("Open links in", "Which browser opens your bookmarks", Pick([.. browsers.Select(Label)], Label(c.OpenWith), v => S.Change(S.Settings with { OpenWith = browsers.First(b => Label(b) == v) }))));

        Put(Text("Storage and backup", "H2"));
        Put(Line("Database location", Text(S.DatabasePath, "PathText"), Button("Open folder", () => Session.ShowFolder(S.DataFolder))));
        Put(Line("Backup folder", Text(S.BackupFolder, "PathText"), Button("Change", () => PickBackupFolder(Draw))));
        Put(Line("Automatic backup", "Saves a copy without asking", Switch(c.AutoBackup, v => { S.Change(S.Settings with { AutoBackup = v }); Draw(); })));
        if (c.AutoBackup)
        {
            string[] often = ["Daily", "Weekly", "Every time I close the app"];
            Put(Line("How often", "When automatic backups run", Pick(often, often[(int)c.Frequency], v => S.Change(S.Settings with { Frequency = (BackupFrequency)Array.IndexOf(often, v) }))));
            Put(Line("Backups to keep", "Older ones are deleted", Pick(["5", "10", "30"], c.KeepBackups.ToString(), v => S.Change(S.Settings with { KeepBackups = int.Parse(v) }))));
        }

        Put(Text("About", "H2"));
        Put(Line("Linked", "Version " + Session.VersionText));
        Put(_updates);
        DrawUpdates();
    }

    private static string Near(int value, params int[] options) => options.OrderBy(o => Math.Abs(o - value)).First().ToString();

    private void RetagPreview()
    {
        var limits = S.Settings.TagLimits;
        var changes = new TagSuggester(S.Library).Retag(limits, host => S.Settings.RejectedFor(host));
        new RetagDialog(S, changes) { Owner = Window.GetWindow(this) }.ShowDialog();
        Draw();
    }

    private void DrawUpdates()
    {
        var v = _update?.Version;
        var (text, color, buttons) = _step switch
        {
            Step.Checking => ("Checking for updates...", "", Array.Empty<FrameworkElement>()),
            Step.Latest => ("You have the latest version.", "#8AE29B", [Button("Check for updates", Look)]),
            Step.Available => ($"Version {v} is available ({_update!.Size / 1048576.0:N0} MB)", "#60CDFF", [Button("Install update", Get, "Primary")]),
            Step.Loading => ($"Downloading version {v}... {_done:P0}", "", [Button("Cancel", () => _download?.Cancel())]),
            Step.Ready => ($"Version {v} is ready. Restart the app to finish.", "#60CDFF", [Button("Restart now", Install, "Primary")]),
            Step.NotSetUp => ("Updates are not available online yet.", "#FFD079", [Button("Check again", Look)]),
            Step.Failed => ("Couldn't get updates. Check your internet connection and try again.", "#FFB0B0", [Button("Try again", Look)]),
            _ => (S.Settings.LastUpdateCheck is { } t ? "Last checked: " + MainWindow.When(t) : "Not checked yet", "", new FrameworkElement[] { Button("Check for updates", Look) }),
        };
        var note = Text(text, "Small");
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
            _installer = Path.Combine(dir, $"Linked-{_update!.Version}-Setup.exe");
            await S.Updates.DownloadAsync(_update, _installer, new Progress<double>(p => { if (_step == Step.Loading && p - _done >= .01) { _done = p; DrawUpdates(); } }), _download.Token);
            Go(Step.Ready);
        }
        catch (OperationCanceledException) { Go(Step.Available); }
        catch (Exception e) when (IsFileProblem(e) || e is System.Net.Http.HttpRequestException) { Go(Step.Failed); }
        finally { _download.Dispose(); _download = null; }
    }

    private void Install()
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_installer, "/SILENT") { UseShellExecute = true })?.Dispose();
        App.Current.Quit(true);
    }

    private CheckBox Switch(bool on, Action<bool> set)
    {
        var c = new CheckBox { Style = Of("Switch"), IsChecked = on };
        Ui.OnToggle(c, set);
        return c;
    }

    private static ComboBox Pick(string[] all, string now, Action<string> set)
    {
        var c = new ComboBox { ItemsSource = all, SelectedItem = now, MinWidth = 160 };
        c.SelectionChanged += (_, _) => { if (c.SelectedItem is string s) set(s); };
        return c;
    }
}
