using System.Collections.Immutable;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Linked.Core;

namespace Linked.Mac;

/// <summary>Shared look for all small windows: content on top, buttons in a darker strip below.</summary>
public abstract class DialogWindow : Window
{
    private readonly StackPanel _body = new() { Margin = new(20, 4, 20, 18) };
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };

    protected DialogWindow(string title, double width)
    {
        Title = title;
        Width = width;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 900;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Ui.Solid("#2B2B2B");
        var strip = new Border { Background = Ui.Solid("#252525"), Padding = new(20, 12, 20, 12), Child = _buttons };
        DockPanel.SetDock(strip, Dock.Bottom);
        Content = new DockPanel { Children = { strip, new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false } } };
    }

    protected T Put<T>(T e) where T : Control { _body.Children.Add(e); return e; }
    protected static TextBlock Text(string t, string style = "dim") { var b = Ui.Text(t, style); b.TextWrapping = TextWrapping.Wrap; return b; }
    protected TextBlock Label(string t) => Put(Text(t, "label"));

    protected static TextBox Box(string name, string text = "", string hint = "")
    {
        var b = new TextBox { Text = text, Watermark = hint };
        AutomationProperties.SetName(b, name);
        return b;
    }

    protected static ComboBox Folders(IEnumerable<string> all, string? now, string name = "Folder")
    {
        var list = all.ToList();
        var c = new ComboBox { ItemsSource = list, HorizontalAlignment = HorizontalAlignment.Stretch };
        c.SelectedItem = now is not null && list.Contains(now) ? now : list.FirstOrDefault();
        AutomationProperties.SetName(c, name);
        return c;
    }

    protected Button Buttons(string ok, string style, Action click, bool cancel = true)
    {
        var b = new Button { Content = ok, MinWidth = 110, IsDefault = true };
        b.Classes.Add(style);
        b.Click += (_, _) => click();
        _buttons.Children.Add(b);
        if (cancel)
        {
            var c = new Button { Content = "Cancel", MinWidth = 100, IsCancel = true };
            c.Click += (_, _) => Close(false);
            _buttons.Children.Add(c);
        }
        return b;
    }

    protected static Button Chip(string text, string style, Action click)
    {
        var b = new Button { Content = text };
        b.Classes.Add("chip");
        if (style != "chip") b.Classes.Add(style);
        b.Click += (_, _) => click();
        return b;
    }

    protected static string WithTag(string text, string tag) => string.Join(", ", text.Split(',').Select(t => t.Trim()).Where(t => t.Length > 0).Append(tag));
    protected void Done() => Close(true);
}

public sealed class ConfirmDialog : DialogWindow
{
    public ConfirmDialog(string title, string text, string ok, string style = "danger", bool cancel = true) : base(title, 420)
    {
        var t = Put(Text(text));
        t.Margin = new(0, 12, 0, 0);
        Buttons(ok, style, Done, cancel);
    }
}

public sealed class NameDialog : DialogWindow
{
    public string Value { get; private set; } = "";

    public NameDialog(string title, string label, string text, string hint, string ok, Func<string, string?> problem, string? note = null) : base(title, 400)
    {
        Label(label);
        var box = Put(Box(label, text, hint));
        var wrong = Put(Text("", "small"));
        wrong.Foreground = Ui.Solid("#FFD079");
        wrong.Margin = new(0, 6, 0, 0);
        AutomationProperties.SetAutomationId(wrong, "Problem");
        wrong.IsVisible = false;
        if (note is not null) Put(Text(note, "small")).Margin = new(0, 6, 0, 0);
        Buttons(ok, "primary", () =>
        {
            if (problem(box.Text ?? "") is { } p) { wrong.Text = p; wrong.IsVisible = true; box.Focus(); return; }
            Value = (box.Text ?? "").Trim();
            Done();
        });
        Opened += (_, _) => { box.Focus(); box.SelectAll(); };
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
        var move = Put(new RadioButton { Content = "Move to another folder", IsChecked = true, GroupName = "del" });
        var to = Put(Folders(others, null, "Move to"));
        to.Margin = new(28, 4, 0, 8);
        Put(new RadioButton { Content = $"Delete {(count == 1 ? "the bookmark" : "the bookmarks")} too. You can undo this right after.", GroupName = "del" });
        move.IsCheckedChanged += (_, _) => to.IsEnabled = move.IsChecked == true;
        Buttons("Delete folder", "danger", () => { MoveTo = move.IsChecked == true ? (string?)to.SelectedItem : null; Done(); });
    }
}

public sealed class MoveDialog : DialogWindow
{
    public string Folder { get; private set; } = "";

    public MoveDialog(int count, IEnumerable<string> folders) : base("Move bookmarks", 400)
    {
        Label($"Move {Library.Many(count)} to");
        var c = Put(Folders(folders, null));
        Buttons("Move", "primary", () => { Folder = (string)c.SelectedItem!; Done(); });
        Opened += (_, _) => c.Focus();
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
        foreach (var t in known.Take(8)) { Button b = null!; b = Chip("+ " + t, "chip", () => { box.Text = WithTag(box.Text ?? "", t); b.IsVisible = false; }); often.Children.Add(b); }
        var now = has.ToList();
        if (now.Count > 0)
        {
            Label("Click a tag to remove it");
            var panel = Put(new WrapPanel());
            foreach (var t in now)
            {
                Button b = null!;
                b = Chip(t, "chip", () =>
                {
                    if (!Remove.Remove(t)) Remove.Add(t);
                    var gone = Remove.Contains(t);
                    b.Content = gone ? new TextBlock { Text = t, TextDecorations = TextDecorations.Strikethrough } : t;
                    b.Classes.Set("gone", gone);
                });
                AutomationProperties.SetName(b, "Remove " + t);
                panel.Children.Add(b);
            }
        }
        Buttons("Save", "primary", () => { Add = Library.ParseTags(box.Text ?? ""); Done(); });
        Opened += (_, _) => box.Focus();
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
            var box = new CheckBox { IsChecked = true, Margin = new(0, 0, 0, 6), Content = new StackPanel { Children = { new TextBlock { Text = r.Bookmark.Title, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 500 }, new TextBlock { Text = "+ " + string.Join(", ", r.Add), Foreground = Ui.Accent, FontSize = 12 } } } };
            AutomationProperties.SetName(box, "Add tags to " + r.Bookmark.Title);
            box.IsCheckedChanged += (_, _) => { if (box.IsChecked == true) picked.Add(r); else picked.Remove(r); Update(); };
            list.Children.Add(box);
        }
        if (rows.Count > 0) Put(new ScrollViewer { Content = list, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        if (changes.Count > Shown) Put(Text($"Showing the first {Shown:N0} of {changes.Count:N0}. Add these, then open this again for the rest.", "small")).Margin = new(0, 8, 0, 0);
        Put(Text("A backup of your library is made first. You can also undo this right after.", "small")).Margin = new(0, 8, 0, 0);
        var error = Put(Text("", "small"));
        error.Foreground = Ui.Solid("#FFB0B0");
        error.IsVisible = false;
        go = Buttons("Add", "primary", () =>
        {
            try { s.BackUpNow(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                error.Text = "Couldn't make a backup first, so nothing was changed. " + e.Message;
                error.IsVisible = true;
                return;
            }
            s.Library.AddTags(picked.ToDictionary(r => r.Bookmark.Id, r => r.Add));
            Done();
        });
        void Update() { go.Content = $"Add to {Library.Many(picked.Count)}"; go.IsEnabled = picked.Count > 0; }
        Update();
        if (rows.Count == 0) go.IsVisible = false;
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
        _state = Put(Text("", "small"));
        _state.Margin = new(0, 5, 0, 0);
        AutomationProperties.SetAutomationId(_state, "TitleState");

        _dupText = Text("");
        _dupText.Foreground = Ui.Solid("#FFE2A0");
        _dupText.VerticalAlignment = VerticalAlignment.Center;
        var instead = new Button { Content = "Edit that one", Margin = new(10, 0, 0, 0) };
        instead.Click += (_, _) => { EditInstead = Duplicate(); if (EditInstead is not null) Done(); };
        DockPanel.SetDock(instead, Dock.Right);
        var inside = new DockPanel();
        if (!quick) inside.Children.Add(instead);
        inside.Children.Add(_dupText);
        _dup = Put(new Border { Margin = new(0, 8, 0, 0), Padding = new(12, 8, 12, 8), Child = inside }.With("card").With("warn"));
        _dup.Margin = new(0, 8, 0, 0);
        _dup.Padding = new(12, 8, 12, 8);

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
        }
        _save = Buttons("Save", "primary", Save);

        _url.TextChanged += (_, _) => { _fetch?.Cancel(); State(""); UrlChanged(); };
        _title.TextChanged += (_, _) => Suggest();
        _tags.TextChanged += (_, _) => Suggest();
        _url.PastingFromClipboard += (_, _) => Dispatcher.UIThread.Post(async () => await GetTitle(false));
        _url.LostFocus += async (_, _) => { if (IsActive) await GetTitle(false); };
        Closed += (_, _) => _fetch?.Cancel();
        UrlChanged();

        if (quick)
        {
            Topmost = true;
            ShowInTaskbar = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            void Corner()
            {
                var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
                if (screen is null) return;
                var a = screen.WorkingArea;
                var k = RenderScaling;
                Position = new PixelPoint(a.Right - (int)(Bounds.Width * k) - (int)(16 * k), Math.Max(a.Y, a.Bottom - (int)(Bounds.Height * k) - (int)(16 * k)));
            }
            Opened += (_, _) => Corner();
            SizeChanged += (_, _) => Corner();
            if (quickLink is null) State("No link copied. Paste or type one here.", "#FFD079");
        }
        Opened += async (_, _) =>
        {
            if (quick) Activate();
            if ((_url.Text ?? "").Length == 0) _url.Focus(); else { _title.Focus(); _title.SelectAll(); }
            if (quickLink is not null) await GetTitle(false);
        };
    }

    private void State(string text, string color = "#9B9B9B") { _state.Text = text; _state.Foreground = Ui.Solid(color); _state.IsVisible = text.Length > 0; }
    private Bookmark? Duplicate() => Links.Normalize(_url.Text ?? "") is { } u ? _s.Library.FindByUrl(u, _editing?.Id ?? 0) : null;

    private void UrlChanged()
    {
        var ok = Links.Normalize(_url.Text ?? "") is not null;
        _save.IsEnabled = _get.IsEnabled = ok;
        var d = Duplicate();
        _dup.IsVisible = d is not null;
        if (d is not null) _dupText.Text = $"You already saved this link as \"{d.Title}\" in {d.Folder}.";
        Suggest();
    }

    private void Suggest()
    {
        var have = Library.ParseTags(_tags.Text ?? "");
        var host = Links.Host(Links.Normalize(_url.Text ?? "") ?? "");
        var limits = _s.Settings.TagLimits;
        // tags already typed use up some of the room, so the total never goes over the limit
        var room = limits.MaxTags - have.Length;
        var smart = _s.Settings.SuggestTags && room > 0
            ? TagSuggester.Suggest(_url.Text ?? "", _title.Text ?? "", _s.Library, _editing?.Id ?? 0, limits.MaxTags + have.Length, limits.MaxNew, _s.Settings.RejectedFor(host), _notes?.Text ?? _editing?.Notes ?? "")
                .Where(t => !have.Contains(t)).Take(room).ToList()
            : [];
        Fill(_smart, "Suggested for this link:", smart, "smart", host);
        Fill(_often, "Often used:", _s.Library.TagCounts().Select(t => t.Tag).Where(t => !have.Contains(t) && !smart.Contains(t)).Take(smart.Count > 0 ? 4 : 6), "chip");
    }

    private void Fill(WrapPanel p, string label, IEnumerable<string> tags, string style, string? rejectOn = null)
    {
        p.Children.Clear();
        foreach (var t in tags)
        {
            if (p.Children.Count == 0) p.Children.Add(new TextBlock { Text = label, Foreground = Ui.Mute, FontSize = 12, Margin = new(0, 4, 7, 0) });
            p.Children.Add(Chip("+ " + t, style, () => { _tags.Text = WithTag(_tags.Text ?? "", t); _tags.CaretIndex = (_tags.Text ?? "").Length; }));
            if (rejectOn is { Length: > 0 })
            {
                // turning a tag down is remembered for this site, so it does not come back
                var no = Chip("✕", "chip", () => { _s.Change(_s.Settings.WithRejected(rejectOn, t)); Suggest(); });
                AutomationProperties.SetName(no, $"Don't suggest {t} for {rejectOn}");
                ToolTip.SetTip(no, $"Don't suggest \"{t}\" for {rejectOn} again");
                p.Children.Add(no);
            }
        }
        p.IsVisible = p.Children.Count > 0;
    }

    /// <summary>Gets the page title. Unless asked for by button, it never replaces a title that was typed.</summary>
    private async Task GetTitle(bool asked)
    {
        if (Links.Normalize(_url.Text ?? "") is not { } url || _fetch is not null) return;
        var typed = _title.Text ?? "";
        if (!asked && (!_s.Settings.AutoFetchTitles || (typed.Length > 0 && typed != _autoTitle) || (_state.Text ?? "").Length > 0)) return;
        using var cancel = new CancellationTokenSource();
        _fetch = cancel;
        State($"Getting the title from {Links.Host(url)}...");
        try
        {
            var (result, title) = await _s.Titles.GetAsync(url, cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            if (result == TitleResult.Found)
            {
                if ((_title.Text ?? "") == typed) _title.Text = _autoTitle = title;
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
        if (Links.Normalize(_url.Text ?? "") is not { } url) return;
        var typed = (_title.Text ?? "").Trim();
        var b = (_editing ?? new Bookmark { Title = "", Url = url, Folder = "" }) with
        {
            Url = url, Title = typed.Length > 0 ? typed : Links.Host(url), Folder = (string)_folder.SelectedItem!, Tags = Library.ParseTags(_tags.Text ?? ""),
            Notes = (_notes?.Text ?? "").Trim(), NeedsTitle = _s.Settings.AutoFetchTitles && (typed.Length == 0 || (_editing is { NeedsTitle: true } e && e.Title == typed && e.Url == url)),
        };
        if (_editing is null) Saved = _s.Library.Add(b); else { _s.Library.Update(b); Saved = b; }
        Done();
        if (b.NeedsTitle) _ = _s.FindMissingTitles();
    }
}
