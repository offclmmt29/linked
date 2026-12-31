using System.Collections.Immutable;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Linked.Core;

namespace Linked.App;

/// <summary>Shared look for all small windows: content on top, buttons in a darker strip below.</summary>
public abstract class DialogWindow : Window
{
    private readonly StackPanel _body = new() { Margin = new(20, 4, 20, 18) };
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };

    protected DialogWindow(string title, double width)
    {
        Title = title;
        Width = width;
        SizeToContent = SizeToContent.Height;
        MaxHeight = SystemParameters.WorkArea.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Style = (Style)FindResource("Root");
        Background = Ui.Solid("#2B2B2B");
        var strip = new Border { Background = Ui.Solid("#252525"), BorderBrush = (Brush)FindResource("Line"), BorderThickness = new(0, 1, 0, 0), Padding = new(20, 12, 20, 12), Child = _buttons };
        DockPanel.SetDock(strip, Dock.Bottom);
        Content = new DockPanel { Children = { strip, new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false } } };
        SourceInitialized += (_, _) => Native.DarkTitle(this);
    }

    protected T Put<T>(T e) where T : UIElement { _body.Children.Add(e); return e; }
    protected TextBlock Text(string t, string style = "Dim") => new() { Text = t, Style = (Style)FindResource(style), TextWrapping = TextWrapping.Wrap };
    protected TextBlock Label(string t) => Put(Text(t, "Label"));

    protected TextBox Box(string name, string text = "", string hint = "")
    {
        var b = new TextBox { Text = text };
        Ui.SetHint(b, hint);
        AutomationProperties.SetName(b, name);
        return b;
    }

    protected static PasswordBox Secret(string name)
    {
        var b = new PasswordBox { MaxLength = 200 };
        AutomationProperties.SetName(b, name);
        return b;
    }

    protected TextBlock Problem()
    {
        var t = Text("", "Small");
        t.Foreground = Ui.Solid("#FFD079");
        t.Margin = new(0, 6, 0, 0);
        AutomationProperties.SetAutomationId(t, "Problem");
        t.Show(false);
        return t;
    }

    protected ComboBox Folders(IEnumerable<string> all, string? now, string name = "Folder")
    {
        var c = new ComboBox { ItemsSource = all.ToList(), HorizontalAlignment = HorizontalAlignment.Stretch };
        c.SelectedItem = now;
        if (c.SelectedIndex < 0) c.SelectedIndex = 0;
        AutomationProperties.SetName(c, name);
        return c;
    }

    protected Button Buttons(string ok, string style, Action click)
    {
        var b = new Button { Content = ok, Style = (Style)FindResource(style), MinWidth = 110, IsDefault = true, Margin = new(0, 0, 8, 0) };
        b.Click += (_, _) => click();
        _buttons.Children.Add(b);
        _buttons.Children.Add(new Button { Content = "Cancel", MinWidth = 100, IsCancel = true });
        return b;
    }

    protected Button Chip(string text, string style, Action click)
    {
        var b = new Button { Content = text, Style = (Style)FindResource(style) };
        b.Click += (_, _) => click();
        return b;
    }

    protected static string WithTag(string text, string tag) => string.Join(", ", text.Split(',').Select(t => t.Trim()).Where(t => t.Length > 0).Append(tag));
}

public sealed class ConfirmDialog : DialogWindow
{
    public ConfirmDialog(string title, string text, string ok, string style = "Danger") : base(title, 420)
    {
        var t = Put(Text(text));
        t.Margin = new(0, 12, 0, 0);
        Buttons(ok, style, () => DialogResult = true);
    }
}

public sealed class NameDialog : DialogWindow
{
    public string Value { get; private set; } = "";

    public NameDialog(string title, string label, string text, string hint, string ok, Func<string, string?> problem, string? note = null) : base(title, 400)
    {
        Label(label);
        var box = Put(Box(label, text, hint));
        var wrong = Put(Text("", "Small"));
        wrong.Foreground = Ui.Solid("#FFD079");
        wrong.Margin = new(0, 6, 0, 0);
        AutomationProperties.SetAutomationId(wrong, "Problem");
        wrong.Show(false);
        if (note is not null) Put(Text(note, "Small")).Margin = new(0, 6, 0, 0);
        Buttons(ok, "Primary", () =>
        {
            if (problem(box.Text) is { } p) { wrong.Text = p; wrong.Show(true); box.Focus(); return; }
            Value = box.Text.Trim();
            DialogResult = true;
        });
        Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
    }
}

public sealed class PrivateDialog : DialogWindow
{
    public string Password { get; private set; } = "";

    public PrivateDialog(string name, int count) : base("Make folder private", 440)
    {
        Put(Text($"\"{name}\"{(count > 0 ? $" and its {Library.Many(count)}" : "")} will be hidden everywhere: the folder list, All bookmarks, search and tags.")).Margin = new(0, 12, 0, 0);
        Label("Password");
        var one = Put(Secret("Password"));
        Label("Type it again");
        var two = Put(Secret("Type it again"));
        var wrong = Put(Problem());
        var warn = Text("");
        warn.Foreground = Ui.Solid("#FFE2A0");
        warn.FontSize = 13;
        warn.Inlines.Add(new System.Windows.Documents.Run("Keep this password somewhere safe.") { FontWeight = FontWeights.SemiBold });
        warn.Inlines.Add(" If you forget it, nobody can get these bookmarks back. Backups made before now still show them without a password.");
        Put(new Border { Style = (Style)FindResource("WarnBox"), Margin = new(0, 14, 0, 0), Padding = new(12, 8, 12, 8), Child = warn });
        Put(Text($"To see the folder again, press {MainWindow.PrivateKeys} and type the password.", "Small")).Margin = new(0, 10, 0, 0);
        Buttons("Hide folder", "Primary", () =>
        {
            var shortOne = one.Password.Length < Library.ShortestPassword;
            wrong.Text = shortOne ? $"Use at least {Library.ShortestPassword} characters." : one.Password != two.Password ? "The two passwords don't match." : "";
            wrong.Show(wrong.Text.Length > 0);
            if (wrong.Text.Length > 0) { (shortOne ? one : two).Focus(); return; }
            Password = one.Password;
            DialogResult = true;
        });
        Loaded += (_, _) => one.Focus();
    }
}

public sealed class UnlockDialog : DialogWindow
{
    public UnlockDialog(Func<string, bool> open) : base("Private folders", 380)
    {
        Label("Password");
        var box = Put(Secret("Password"));
        var wrong = Put(Problem());
        Buttons("Show", "Primary", () =>
        {
            Mouse.OverrideCursor = Cursors.Wait;
            try { if (box.Password.Length > 0 && open(box.Password)) { DialogResult = true; return; } }
            finally { Mouse.OverrideCursor = null; }
            wrong.Text = "That password doesn't open anything."; // never says whether there is something to open
            wrong.Show(true);
            box.Clear();
            box.Focus();
        });
        Loaded += (_, _) => box.Focus();
    }
}

public sealed class DeleteFolderDialog : DialogWindow
{
    /// <summary>Where the bookmarks go, or null to delete them too.</summary>
    public string? MoveTo { get; private set; }

    public DeleteFolderDialog(string name, int count, IEnumerable<string> others) : base("Delete folder", 440)
    {
        var them = count == 1 ? "it" : "them";
        Put(Text($"\"{name}\" has {Library.Many(count)}. What should happen to {them}?")).Margin = new(0, 12, 0, 8);
        var move = Put(new RadioButton { Content = "Move to another folder", IsChecked = true });
        var to = Put(Folders(others, null, "Move to"));
        to.Margin = new(28, 4, 0, 8);
        Put(new RadioButton { Content = $"Delete {(count == 1 ? "the bookmark" : "the bookmarks")} too. You can undo this right after." });
        move.Checked += (_, _) => to.IsEnabled = true;
        move.Unchecked += (_, _) => to.IsEnabled = false;
        Buttons("Delete folder", "Danger", () => { MoveTo = move.IsChecked == true ? (string)to.SelectedItem : null; DialogResult = true; });
    }
}

public sealed class MoveDialog : DialogWindow
{
    public string Folder { get; private set; } = "";

    public MoveDialog(int count, IEnumerable<string> folders) : base("Move bookmarks", 400)
    {
        Label($"Move {Library.Many(count)} to");
        var c = Put(Folders(folders, null));
        Buttons("Move", "Primary", () => { Folder = (string)c.SelectedItem; DialogResult = true; });
        Loaded += (_, _) => c.Focus();
    }
}

public sealed class TagsDialog : DialogWindow
{
    public ImmutableArray<string> Add { get; private set; } = [];
    public HashSet<string> Remove { get; } = [];

    public TagsDialog(int count, IEnumerable<string> has, IEnumerable<string> known) : base("Edit tags", 440)
    {
        Label($"Add to {Library.Many(count)} (separate with commas)");
        var box = Put(Box("Add tags", "", "docs, later"));
        var often = Put(new WrapPanel { Margin = new(0, 6, 0, 0) });
        foreach (var t in known.Take(8)) { Button b = null!; b = Chip("+ " + t, "Chip", () => { box.Text = WithTag(box.Text, t); b.Show(false); }); often.Children.Add(b); }
        var now = has.ToList();
        if (now.Count > 0)
        {
            Label("Click a tag to remove it");
            var panel = Put(new WrapPanel());
            foreach (var t in now)
            {
                Button b = null!;
                b = Chip(t, "Chip", () =>
                {
                    if (!Remove.Remove(t)) Remove.Add(t);
                    var gone = Remove.Contains(t);
                    b.Content = gone ? new TextBlock { Text = t, TextDecorations = TextDecorations.Strikethrough } : t;
                    b.Background = gone ? Ui.Solid("#6A2323") : Ui.Solid("#3E3E3E");
                });
                AutomationProperties.SetName(b, "Remove " + t);
                panel.Children.Add(b);
            }
        }
        Buttons("Save", "Primary", () => { Add = Library.ParseTags(box.Text); DialogResult = true; });
        Loaded += (_, _) => box.Focus();
    }
}

/// <summary>Shows the tags that would be added to the library. Nothing is saved until Add is pressed, and a backup is made first.</summary>
public sealed class RetagDialog : DialogWindow
{
    private const int Shown = 200;

    public RetagDialog(Session s, IReadOnlyList<TagChange> changes) : base("Tag my library", 620)
    {
        var rows = changes.Take(Shown).ToList();
        var picked = rows.ToHashSet();
        Put(Text(changes.Count == 0 ? "Nothing to add. Your bookmarks already have the tags Linked can suggest." : "Untick anything you do not want. Your bookmarks keep the tags they have now.")).Margin = new(0, 12, 0, 8);
        Button go = null!;
        var list = new StackPanel();
        foreach (var r in rows)
        {
            var box = new CheckBox { IsChecked = true, Margin = new(0, 0, 0, 6), Content = new StackPanel { Children = { new TextBlock { Text = r.Bookmark.Title, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 500 }, new TextBlock { Text = "+ " + string.Join(", ", r.Add), Foreground = Ui.Solid("#60CDFF"), FontSize = 12 } } } };
            AutomationProperties.SetName(box, "Add tags to " + r.Bookmark.Title);
            Ui.OnToggle(box, v => { if (v) picked.Add(r); else picked.Remove(r); Update(); });
            list.Children.Add(box);
        }
        if (rows.Count > 0) Put(new ScrollViewer { Content = list, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        if (changes.Count > Shown) Put(Text($"Showing the first {Shown:N0} of {changes.Count:N0}. Add these, then open this again for the rest.", "Small")).Margin = new(0, 8, 0, 0);
        Put(Text("A backup of your library is made first. You can also undo this right after.", "Small")).Margin = new(0, 8, 0, 0);
        var error = Put(Text("", "Small"));
        error.Foreground = Ui.Solid("#FFB0B0");
        error.Show(false);
        go = Buttons("Add", "Primary", () =>
        {
            try { s.BackUpNow(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                error.Text = "Couldn't make a backup first, so nothing was changed. " + e.Message;
                error.Show(true);
                return;
            }
            s.Library.AddTags(picked.ToDictionary(r => r.Bookmark.Id, r => r.Add));
            DialogResult = true;
        });
        void Update() { go.Content = $"Add to {Library.Many(picked.Count)}"; go.IsEnabled = picked.Count > 0; }
        Update();
        if (rows.Count == 0) go.Show(false);
    }
}

/// <summary>Adds or edits one bookmark. Also used as the small Quick add window.</summary>
public sealed class BookmarkDialog : DialogWindow
{
    private readonly Session _s;
    private readonly Bookmark? _editing;
    private readonly TextBox _url, _title, _tags;
    private readonly TextBox? _notes;
    private readonly ComboBox _folder;
    private readonly TextBlock _state, _dupText;
    private readonly Border _dup;
    private readonly WrapPanel _smart = new(), _often = new();
    private readonly Button _get, _save;
    private CancellationTokenSource? _fetch;
    private string? _autoTitle;

    public Bookmark? Saved { get; private set; }
    public Bookmark? EditInstead { get; private set; }

    public BookmarkDialog(Session s, Bookmark? editing, string? folder = null, string? tag = null, string? quickLink = null, bool quick = false)
        : base(quick ? "Quick add" : editing is null ? "Add bookmark" : "Edit bookmark", quick ? 420 : 500)
    {
        _s = s;
        _editing = editing;
        Label("URL");
        var row = Put(new DockPanel());
        _get = new Button { Content = "Get title", Margin = new(8, 0, 0, 0) };
        _get.Click += async (_, _) => await GetTitle(true);
        DockPanel.SetDock(_get, Dock.Right);
        _url = Box("URL", editing?.Url ?? quickLink ?? "", "Paste a link");
        row.Children.Add(_get);
        row.Children.Add(_url);
        _state = Put(Text("", "Small"));
        _state.Margin = new(0, 5, 0, 0);
        AutomationProperties.SetAutomationId(_state, "TitleState");

        _dupText = Text("");
        _dupText.Foreground = Ui.Solid("#FFE2A0");
        _dupText.VerticalAlignment = VerticalAlignment.Center;
        var instead = new Button { Content = "Edit that one", Margin = new(10, 0, 0, 0) };
        instead.Click += (_, _) => { EditInstead = Duplicate(); if (EditInstead is not null) DialogResult = true; };
        DockPanel.SetDock(instead, Dock.Right);
        var inside = new DockPanel();
        if (!quick) inside.Children.Add(instead);
        inside.Children.Add(_dupText);
        _dup = Put(new Border { Style = (Style)FindResource("WarnBox"), Margin = new(0, 8, 0, 0), Padding = new(12, 8, 12, 8), Child = inside });

        Label("Title");
        _title = Put(Box("Title", editing?.Title ?? "", "Page title"));
        Label("Folder");
        _folder = Put(Folders(s.Library.Folders, editing?.Folder ?? folder));
        Label("Tags (separate with commas)");
        _tags = Put(Box("Tags", editing is null ? tag ?? "" : string.Join(", ", editing.Tags), "docs, later"));
        _smart.Margin = new(0, 6, 0, 0);
        Put(_smart);
        Put(_often);
        if (!quick)
        {
            Label("Notes");
            _notes = Put(Box("Notes", editing?.Notes ?? "", "Optional"));
            _notes.AcceptsReturn = true;
            _notes.TextWrapping = TextWrapping.Wrap;
            _notes.Height = 74;
            _notes.VerticalContentAlignment = VerticalAlignment.Top;
            _notes.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        }
        _save = Buttons("Save", "Primary", Save);

        _url.TextChanged += (_, _) => { _fetch?.Cancel(); State(""); UrlChanged(); };
        _title.TextChanged += (_, _) => Suggest();
        _tags.TextChanged += (_, _) => Suggest();
        DataObject.AddPastingHandler(_url, (_, _) => Dispatcher.BeginInvoke(async () => await GetTitle(false)));
        _url.LostKeyboardFocus += async (_, _) => { if (IsActive) await GetTitle(false); };
        Closed += (_, _) => _fetch?.Cancel();
        UrlChanged();

        if (quick)
        {
            Topmost = true;
            ShowInTaskbar = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            void Corner() { var a = SystemParameters.WorkArea; Left = a.Right - ActualWidth - 16; Top = Math.Max(a.Top, a.Bottom - ActualHeight - 16); }
            Loaded += (_, _) => Corner();
            SizeChanged += (_, _) => Corner();
            if (quickLink is null) State("No link copied. Paste or type one here.", "#FFD079");
        }
        Loaded += async (_, _) =>
        {
            if (quick) Activate();
            if (_url.Text.Length == 0) _url.Focus(); else { _title.Focus(); _title.SelectAll(); }
            if (quickLink is not null) await GetTitle(false);
        };
    }

    private void State(string text, string color = "#9B9B9B") { _state.Text = text; _state.Foreground = Ui.Solid(color); _state.Show(text.Length > 0); }
    private Bookmark? Duplicate() => Links.Normalize(_url.Text) is { } u ? _s.Library.FindByUrl(u, _editing?.Id ?? 0) : null;

    private void UrlChanged()
    {
        var ok = Links.Normalize(_url.Text) is not null;
        _save.IsEnabled = _get.IsEnabled = ok;
        var d = Duplicate();
        _dup.Show(d is not null);
        if (d is not null) _dupText.Text = $"You already saved this link as \"{d.Title}\" in {d.Folder}.";
        Suggest();
    }

    private void Suggest()
    {
        var have = Library.ParseTags(_tags.Text);
        var host = Links.Host(Links.Normalize(_url.Text) ?? "");
        var limits = _s.Settings.TagLimits;
        // tags already typed use up some of the room, so the total never goes over the limit
        var room = limits.MaxTags - have.Length;
        var smart = _s.Settings.SuggestTags && room > 0
            ? TagSuggester.Suggest(_url.Text, _title.Text, _s.Library, _editing?.Id ?? 0, limits.MaxTags + have.Length, limits.MaxNew, _s.Settings.RejectedFor(host), _notes?.Text ?? _editing?.Notes ?? "")
                .Where(t => !have.Contains(t)).Take(room).ToList()
            : [];
        Fill(_smart, "Suggested for this link:", smart, "SmartChip", host);
        Fill(_often, "Often used:", _s.Library.TagCounts().Select(t => t.Tag).Where(t => !have.Contains(t) && !smart.Contains(t)).Take(smart.Count > 0 ? 4 : 6), "Chip");
    }

    private void Fill(WrapPanel p, string label, IEnumerable<string> tags, string style, string? rejectOn = null)
    {
        p.Children.Clear();
        foreach (var t in tags)
        {
            if (p.Children.Count == 0) p.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("Small"), Margin = new(0, 2, 7, 0) });
            p.Children.Add(Chip("+ " + t, style, () => { _tags.Text = WithTag(_tags.Text, t); _tags.CaretIndex = _tags.Text.Length; }));
            if (rejectOn is { Length: > 0 })
            {
                // turning a tag down is remembered for this site, so it does not come back
                var no = Chip("✕", "Chip", () => { _s.Change(_s.Settings.WithRejected(rejectOn, t)); Suggest(); });
                AutomationProperties.SetName(no, $"Don't suggest {t} for {rejectOn}");
                no.ToolTip = $"Don't suggest \"{t}\" for {rejectOn} again";
                p.Children.Add(no);
            }
        }
        p.Show(p.Children.Count > 0);
    }

    /// <summary>Gets the page title. Unless asked for by button, it never replaces a title that was typed.</summary>
    private async Task GetTitle(bool asked)
    {
        if (Links.Normalize(_url.Text) is not { } url || _fetch is not null) return;
        if (!asked && (!_s.Settings.AutoFetchTitles || (_title.Text.Length > 0 && _title.Text != _autoTitle) || _state.Text.Length > 0)) return;
        var before = _title.Text;
        using var cancel = new CancellationTokenSource();
        _fetch = cancel;
        State($"Getting the title from {Links.Host(url)}...");
        try
        {
            var (result, title) = await _s.Titles.GetAsync(url, cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            if (result == TitleResult.Found)
            {
                if (_title.Text == before) _title.Text = _autoTitle = title;
                State("✓ Title filled in automatically", "#8AE29B");
            }
            else State(result == TitleResult.NoTitle ? "This page has no title. Type one yourself."
                : _s.Settings.AutoFetchTitles ? "Couldn't reach this page. Type a title, or leave it empty and Linked will try again later." : "Couldn't reach this page. Type a title yourself.", "#FFD079");
        }
        catch (OperationCanceledException) { }
        finally { _fetch = null; }
    }

    private void Save()
    {
        if (Links.Normalize(_url.Text) is not { } url) return;
        var typed = _title.Text.Trim();
        var b = (_editing ?? new Bookmark { Title = "", Url = url, Folder = "" }) with
        {
            Url = url, Title = typed.Length > 0 ? typed : Links.Host(url), Folder = (string)_folder.SelectedItem, Tags = Library.ParseTags(_tags.Text),
            Notes = _notes?.Text.Trim() ?? "", NeedsTitle = _s.Settings.AutoFetchTitles && (typed.Length == 0 || (_editing is { NeedsTitle: true } e && e.Title == typed && e.Url == url)),
        };
        if (_editing is null) Saved = _s.Library.Add(b); else { _s.Library.Update(b); Saved = b; }
        DialogResult = true;
        if (b.NeedsTitle) _ = _s.FindMissingTitles();
    }
}
