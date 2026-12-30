using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Linked.Core;

namespace Linked.Mac;

/// <summary>One line in the list.</summary>
public sealed class Row(Bookmark b, string find)
{
    private static readonly IBrush[] Colors = [.. Enumerable.Range(0, 24).Select(i => Hue(i * 15))];
    public Bookmark Bookmark => b;
    public long Id => b.Id;
    public string Title => b.Title;
    public string Url { get; } = Links.Display(b.Url);
    public string Folder => b.Folder;
    public string Find => find;
    public string Letter { get; } = b.Title.FirstOrDefault(char.IsLetterOrDigit) is var c && c != 0 ? char.ToUpper(c).ToString() : "?";
    public IBrush Color { get; } = Colors[b.Title.Aggregate(7, (h, c) => (h * 31 + c) & 0xFFFFFF) % 24];
    public IEnumerable<string> FirstTags => b.Tags.Take(2);
    public string MoreTags => b.Tags.Length > 2 ? $"+{b.Tags.Length - 2}" : "";
    public string AllTags => string.Join(", ", b.Tags);

    private static IBrush Hue(double h)
    {
        double F(double n) { var k = (n + h / 30) % 12; return .68 - .21 * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1)); }
        return new SolidColorBrush(Avalonia.Media.Color.FromRgb((byte)(F(0) * 255), (byte)(F(8) * 255), (byte)(F(4) * 255)));
    }
}

public sealed record SideItem(string Kind, string Name, int Count, string State)
{
    public string Label => (Kind == "folder" ? "Folder " : "Tag ") + Name;
    public string MenuLabel => "Options for " + Label;
}

/// <summary>Changes only the rows that differ, so keyboard focus stays put.</summary>
public sealed class SideList : ItemsControl
{
    private readonly ObservableCollection<SideItem> _rows = [];
    protected override Type StyleKeyOverride => typeof(ItemsControl);
    public SideList(Func<SideItem, Control> row) { ItemsSource = _rows; ItemTemplate = new FuncDataTemplate<SideItem>((i, _) => row(i), true); Focusable = false; }

    public void Update(List<SideItem> rows)
    {
        while (_rows.Count > rows.Count) _rows.RemoveAt(_rows.Count - 1);
        for (var i = 0; i < rows.Count; i++)
        {
            if (i == _rows.Count) _rows.Add(rows[i]);
            else if (_rows[i] != rows[i]) _rows[i] = rows[i];
        }
    }
}

public sealed class MainWindow : Window
{
    private readonly Session _s;
    private readonly DispatcherTimer _toastTimer = new();
    private string? _folder, _tag;
    private SortBy _sort = SortBy.Title;
    private bool _descending, _refreshing;
    private string? _backupProblem;
    private List<Row> _rows = [];

    private readonly SideList _folderList, _tagList;
    private readonly TextBlock _noTags, _allCount, _statusLeft, _statusRight, _manyCount, _emptyTitle, _emptyText, _toastText;
    private readonly Button _navAll, _navImport, _navExport, _navSettings, _open, _edit, _delete, _clearSearch, _undo;
    private readonly Control _oneBar, _manyBar, _emptyFirst, _emptyAll, _empty, _listPage, _toast;
    private readonly TextBox _search;
    private readonly ListBox _list;
    private readonly ContentControl _page;
    private readonly Icon _emptyIcon;
    private readonly CheckBox _selectAll;
    private readonly Dictionary<string, Button> _heads = [];

    private Library Lib => _s.Library;

    public MainWindow(Session s)
    {
        _s = s;
        Title = "Linked v" + Session.VersionText;
        MinWidth = 820; MinHeight = 480;
        Width = Math.Max(MinWidth, s.Settings.Width);
        Height = Math.Max(MinHeight, s.Settings.Height);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://Linked/linked.png")));

        // ---- sidebar ----
        _navAll = NavButton(new DockPanel { Children = { new Icon("bookmark") { Margin = new(0, 0, 10, 0) }, Dock(_allCount = new TextBlock { FontSize = 12, Foreground = Ui.Mute, VerticalAlignment = VerticalAlignment.Center, Margin = new(6, 0, 4, 0) }, Avalonia.Controls.Dock.Right), new TextBlock { Text = "All bookmarks" } } }, "All bookmarks");
        _navAll.Click += (_, _) => ShowAll();
        _navImport = NavButton(Line("import", "Import"), "Import"); _navImport.Click += (_, _) => ShowPage(new ImportPage(_s, this));
        _navExport = NavButton(Line("export", "Export & backup"), "Export and backup"); _navExport.Click += (_, _) => ShowPage(new ExportPage(_s, this));
        _navSettings = NavButton(Line("gear", "Settings"), "Settings"); _navSettings.Click += (_, _) => ShowPage(new SettingsPage(_s, this));
        _folderList = new SideList(SideRow); AutomationProperties.SetName(_folderList, "Folders");
        _tagList = new SideList(SideRow); AutomationProperties.SetName(_tagList, "Tags");
        _noTags = new TextBlock { Text = "No tags yet", Foreground = Ui.Mute, Margin = new(10, 2) };
        var newFolder = new Button { Content = new Icon("plus"), Width = 26, Height = 24 }.With("iconbtn").With("flat");
        newFolder.Click += async (_, _) => await NewFolder();
        AutomationProperties.SetName(newFolder, "New folder");
        ToolTip.SetTip(newFolder, "New folder");
        var folderHead = new DockPanel { Margin = new(10, 8, 4, 2), Children = { Dock(newFolder, Avalonia.Controls.Dock.Right), new TextBlock { Text = "FOLDERS", FontSize = 11, Foreground = Ui.Mute, VerticalAlignment = VerticalAlignment.Center } } };
        var bottom = new StackPanel { Children = { new Border { Height = 1, Background = Ui.Line, Margin = new(4, 8) }, _navImport, _navExport, _navSettings } };
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Focusable = false,
            Content = new StackPanel { Margin = new(0, 0, 4, 0), Children = { folderHead, _folderList, new TextBlock { Text = "TAGS", FontSize = 11, Foreground = Ui.Mute, Margin = new(10, 12, 0, 5) }, _tagList, _noTags } },
        };
        var side = new Border
        {
            Background = Ui.Solid("#272727"), BorderBrush = Ui.Line, BorderThickness = new(0, 1, 1, 0),
            Child = new DockPanel { Margin = new(8), Children = { Dock(bottom, Avalonia.Controls.Dock.Bottom), Dock(_navAll, Avalonia.Controls.Dock.Top), scroll } },
        };

        // ---- toolbar ----
        var add = Ui.IconText("plus", "Add", "primary"); add.Click += async (_, _) => await Edit(null);
        _open = Ui.IconText("open", "Open", "flat"); _open.Click += (_, _) => { if (One is { } b) Open(b); };
        _edit = Ui.IconText("edit", "Edit", "flat"); _edit.Click += async (_, _) => { if (One is { } b) await Edit(b); };
        _delete = Ui.IconText("trash", "Delete", "flat"); _delete.Click += async (_, _) => await DeleteSelected();
        _search = new TextBox { Watermark = "Search title, URL, tags, notes", Padding = new(32, 6, 30, 6), VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(_search, "Search");
        ToolTip.SetTip(_search, "⌘F");
        _search.TextChanged += (_, _) => { if (IsInitialized && !_refreshing) { _list?.UnselectAll(); RefreshList(); } };
        _clearSearch = new Button { Content = new Icon("close", 12), HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 0, 3, 0) }.With("iconbtn").With("flat");
        _clearSearch.Click += (_, _) => { _search.Text = ""; _search.Focus(); };
        AutomationProperties.SetName(_clearSearch, "Clear search");
        var searchBox = new Grid { Children = { _search, new Icon("search") { HorizontalAlignment = HorizontalAlignment.Left, Margin = new(10, 0), Foreground = Ui.Mute }, _clearSearch } };
        var one = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,*"), Height = 34 };
        one.ColumnDefinitions[2].MaxWidth = 400; one.ColumnDefinitions[2].MinWidth = 160;
        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { add, _open, _edit, _delete } };
        Grid.SetColumn(searchBox, 2);
        one.Children.Add(left); one.Children.Add(searchBox);
        _oneBar = one;

        _manyCount = new TextBlock { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new(2, 0, 14, 0) };
        var move = Ui.IconText("folder", "Move to folder"); move.Click += async (_, _) => await MoveSelected();
        var tags = Ui.IconText("tag", "Edit tags"); tags.Click += async (_, _) => await TagSelected();
        var del = Ui.IconText("trash", "Delete"); AutomationProperties.SetName(del, "Delete selected"); del.Click += async (_, _) => await DeleteSelected();
        var clear = new Button { Content = "Clear selection" }.With("flat"); clear.Click += (_, _) => _list!.UnselectAll();
        _manyBar = new DockPanel { IsVisible = false, Children = { Dock(clear, Avalonia.Controls.Dock.Right), new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _manyCount, move, tags, del } } } };
        var toolbar = new Border { BorderBrush = Ui.Line, BorderThickness = new(0, 1), Padding = new(14, 10), Child = new Grid { Children = { _oneBar, _manyBar } } };

        // ---- list ----
        _selectAll = new CheckBox { Margin = new(8, 0, 0, 0), MinWidth = 0 };
        AutomationProperties.SetName(_selectAll, "Select all");
        _selectAll.Click += (_, _) => { if (_selectAll.IsChecked == true) _list!.SelectAll(); else _list!.UnselectAll(); };
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions(RowColumns), Height = 34 };
        head.Children.Add(_selectAll);
        void Head(int col, string key, string label)
        {
            var b = new Button { Content = label, Foreground = Ui.Mute, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new(6, 8) }.With("flat");
            b.Click += (_, _) => { var by = Enum.Parse<SortBy>(key); (_descending, _sort) = (by == _sort && !_descending, by); RefreshList(); };
            Grid.SetColumn(b, col);
            head.Children.Add(b);
            _heads[key] = b;
        }
        Head(1, "Title", "Title"); Head(2, "Url", "URL"); Head(3, "Folder", "Folder");
        var tagHead = new TextBlock { Text = "Tags", Foreground = Ui.Mute, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new(6, 0) };
        Grid.SetColumn(tagHead, 3);
        // the folder column sits after tags, as in the Windows app
        Grid.SetColumn(_heads["Folder"], 4);
        head.Children.Add(tagHead);
        _list = new ListBox { Background = Brushes.Transparent, BorderThickness = new(0), Padding = new(0), SelectionMode = SelectionMode.Multiple, ItemTemplate = new FuncDataTemplate<Row>((r, _) => BuildRow(r), true) };
        AutomationProperties.SetName(_list, "Bookmarks");
        _list.SelectionChanged += (_, _) => { if (!_refreshing) SelectionChanged(); };
        _list.DoubleTapped += List_DoubleTapped;
        _list.AddHandler(PointerPressedEvent, List_PointerPressed, RoutingStrategies.Tunnel);

        _emptyIcon = new Icon("bookmark", 52) { Foreground = Ui.Accent, HorizontalAlignment = HorizontalAlignment.Center };
        _emptyTitle = new TextBlock { FontSize = 20, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 10, 0, 6) };
        _emptyText = Ui.Text("").With("dim"); _emptyText.TextAlignment = TextAlignment.Center;
        var addFirst = new Button { Content = "Add bookmark" }.With("primary"); addFirst.Click += async (_, _) => await Edit(null);
        var imp = new Button { Content = "Import from browser" }; imp.Click += (_, _) => ShowPage(new ImportPage(_s, this));
        _emptyFirst = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 16, 0, 0), Children = { addFirst, imp } };
        var all = new Button { Content = "Show all bookmarks", HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 16, 0, 0) }; all.Click += (_, _) => ShowAll();
        _emptyAll = all;
        _empty = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 420, Children = { _emptyIcon, _emptyTitle, _emptyText, _emptyFirst, _emptyAll } };
        var listArea = new Grid { Children = { _list, _empty } };
        var headBar = new Border { BorderBrush = Ui.Solid("#2A2A2A"), BorderThickness = new(0, 0, 0, 1), Child = head };
        _listPage = new DockPanel { Children = { Dock(toolbar, Avalonia.Controls.Dock.Top), Dock(headBar, Avalonia.Controls.Dock.Top), listArea } };

        _page = new ContentControl { IsVisible = false, Focusable = false };
        _toastText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(0, 3) };
        AutomationProperties.SetAutomationId(_toastText, "Toast");
        _undo = new Button { Content = "Undo", Margin = new(8, 0, -6, 0) }.With("link").With("flat");
        _undo.Click += (_, _) => { if (Lib.Undo()) Say("Undone"); };
        _toast = new Border { IsVisible = false, Background = Ui.Solid("#3A3A3A"), CornerRadius = new(8), Padding = new(14, 6), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(20, 0, 20, 18), Child = new DockPanel { Children = { Dock(_undo, Avalonia.Controls.Dock.Right), _toastText } } };

        _statusLeft = new TextBlock { FontSize = 12, Foreground = Ui.Mute };
        AutomationProperties.SetAutomationId(_statusLeft, "Status");
        _statusRight = new TextBlock { FontSize = 12, Foreground = Ui.Mute };
        var status = new Border { Background = Ui.Solid("#1C1C1C"), BorderBrush = Ui.Line, BorderThickness = new(0, 1, 0, 0), Padding = new(14, 5), Child = new DockPanel { Children = { Dock(_statusRight, Avalonia.Controls.Dock.Right), _statusLeft } } };
        var right = new DockPanel { Children = { Dock(status, Avalonia.Controls.Dock.Bottom), new Grid { Children = { _listPage, _page, _toast } } } };

        var root = new Grid { ColumnDefinitions = new ColumnDefinitions("230,*") };
        Grid.SetColumn(right, 1);
        root.Children.Add(side); root.Children.Add(right);
        Content = root;

        _toastTimer.Tick += (_, _) => HideToast();
        Lib.Changed += Refresh;
        s.BackupsChanged += () => { _backupProblem = null; Status(); };
        AddHandler(KeyDownEvent, Window_KeyDown, RoutingStrategies.Tunnel);
        Closing += (_, e) => { if (App.Current.StayInTray()) e.Cancel = true; };
        if (!App.Quiet) NativeMenu.SetMenu(this, BuildMenu());
        Refresh();
    }

    private const string RowColumns = "36,3.35*,2.7*,2.4*,1.55*,72";

    // ---- small builders ----

    private static T Dock<T>(T e, Dock d) where T : Control { DockPanel.SetDock(e, d); return e; }
    private static StackPanel Line(string icon, string text) => new() { Orientation = Orientation.Horizontal, Spacing = 10, Children = { new Icon(icon), new TextBlock { Text = text } } };
    private static Button NavButton(Control content, string name)
    {
        var b = new Button { Content = content }.With("nav").With("flat");
        AutomationProperties.SetName(b, name);
        return b;
    }

    private Control SideRow(SideItem i)
    {
        var nav = NavButton(new DockPanel { Children = { new Icon(i.Kind) { Margin = new(0, 0, 10, 0) }, Dock(new TextBlock { Text = i.Count.ToString(), FontSize = 12, Foreground = Ui.Mute, VerticalAlignment = VerticalAlignment.Center, Margin = new(6, 0, 4, 0), Name = "N" }, Avalonia.Controls.Dock.Right), new TextBlock { Text = i.Name, TextTrimming = TextTrimming.CharacterEllipsis } } }, i.Label);
        nav.Classes.Set("on", i.State == "on");
        nav.Click += (_, _) => { if (i.Kind == "folder") Go(i.Name); else Go(tag: i.Name); };
        var more = new Button { Content = new Icon("dots"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 0, 4, 1), Opacity = 0 }.With("iconbtn").With("flat");
        AutomationProperties.SetName(more, i.MenuLabel);
        var row = new Grid { Background = Brushes.Transparent, Children = { nav, more } };
        var count = (TextBlock)((DockPanel)nav.Content!).Children[1];
        void Hover(bool on) { more.Opacity = on ? 1 : 0; count.Opacity = on ? 0 : 1; }
        row.PointerEntered += (_, _) => Hover(true);
        row.PointerExited += (_, _) => Hover(false);
        more.GotFocus += (_, _) => Hover(true);
        more.Click += (_, _) => SideMenu(more, i);
        row.PointerPressed += (_, e) =>
        {
            var p = e.GetCurrentPoint(row);
            if (p.Properties.IsRightButtonPressed || (p.Properties.IsLeftButtonPressed && e.KeyModifiers.HasFlag(KeyModifiers.Control))) { SideMenu(row, i); e.Handled = true; }
        };
        return row;
    }

    private Control BuildRow(Row r)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions(RowColumns), Height = 38, Background = Brushes.Transparent };
        var check = new CheckBox { Margin = new(8, 0, 0, 0), MinWidth = 0, Focusable = false, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(check, "Select " + r.Title);
        var badge = new Border { Width = 18, Height = 18, CornerRadius = new(5), Background = r.Color, Margin = new(0, 0, 9, 0), Child = new TextBlock { Text = r.Letter, FontSize = 10, FontWeight = FontWeight.Bold, Foreground = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        var title = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new(6, 0, 10, 0), Children = { badge, new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }.Mark(r.Title, r.Find) } };
        var url = new TextBlock { FontSize = 13, Foreground = Ui.Mute, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new(6, 0, 10, 0) }.Mark(r.Url, r.Find);
        var chips = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new(6, 0, 0, 0) };
        foreach (var t in r.FirstTags)
        {
            var c = new Button { Content = t, Focusable = false, Margin = new(0, 0, 4, 0) }.With("chip");
            c.Click += (_, _) => Go(tag: t);
            chips.Children.Add(c);
        }
        var more = new TextBlock { Text = r.MoreTags, FontSize = 12, Foreground = Ui.Mute, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(more, r.AllTags);
        chips.Children.Add(more);
        var folder = new TextBlock { Text = r.Folder, FontSize = 13, Foreground = Ui.Sub, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new(6, 0, 0, 0) };
        var openB = new Button { Content = new Icon("open"), Focusable = false }.With("iconbtn").With("flat");
        var editB = new Button { Content = new Icon("edit"), Focusable = false }.With("iconbtn").With("flat");
        AutomationProperties.SetName(openB, "Open " + r.Title); AutomationProperties.SetName(editB, "Edit " + r.Title);
        ToolTip.SetTip(openB, "Open in browser"); ToolTip.SetTip(editB, "Edit");
        openB.Click += (_, _) => Open(r.Bookmark);
        editB.Click += async (_, _) => await Edit(r.Bookmark);
        var acts = new StackPanel { Orientation = Orientation.Horizontal, Opacity = 0, Children = { openB, editB } };
        Grid.SetColumn(title, 1); Grid.SetColumn(url, 2); Grid.SetColumn(chips, 3); Grid.SetColumn(folder, 4); Grid.SetColumn(acts, 5);
        g.Children.Add(check); g.Children.Add(title); g.Children.Add(url); g.Children.Add(chips); g.Children.Add(folder); g.Children.Add(acts);

        ListBoxItem? item = null;
        void Sync() { if (item is null) return; check.IsChecked = item.IsSelected; acts.Opacity = item.IsSelected || item.IsPointerOver ? 1 : 0; }
        void Changed(object? s, AvaloniaPropertyChangedEventArgs e) { if (e.Property == ListBoxItem.IsSelectedProperty || e.Property == InputElement.IsPointerOverProperty) Sync(); }
        g.AttachedToVisualTree += (_, _) => { item = g.FindAncestorOfType<ListBoxItem>(); if (item is null) return; item.PropertyChanged += Changed; Sync(); };
        g.DetachedFromVisualTree += (_, _) => { if (item is not null) item.PropertyChanged -= Changed; item = null; };
        AutomationProperties.SetName(g, r.Title);
        return g;
    }

    /// <summary>The tick box in a row switches only its own row, like in the Windows app.</summary>
    private void List_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is not Visual v || v.FindAncestorOfType<CheckBox>(true) is null || v.FindAncestorOfType<ListBoxItem>(true) is not { } item) return;
        item.IsSelected = !item.IsSelected;
        e.Handled = true;
    }

    private void List_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is not Visual v || v.FindAncestorOfType<Button>(true) is not null) return;
        if (v.FindAncestorOfType<ListBoxItem>(true) is { DataContext: Row r }) Open(r.Bookmark);
    }

    private NativeMenu BuildMenu()
    {
        static NativeMenuItem Item(string text, Action click) { var i = new NativeMenuItem(text); i.Click += (_, _) => click(); return i; }
        static NativeMenuItem Top(string text, params NativeMenuItem[] items) { var m = new NativeMenu(); foreach (var i in items) m.Add(i); return new NativeMenuItem(text) { Menu = m }; }
        return
        [
            Top("File", Item("New bookmark…", () => _ = Edit(null)), Item("Import…", () => ShowPage(new ImportPage(_s, this))), Item("Export & backup…", () => ShowPage(new ExportPage(_s, this))), Item("Settings…", () => ShowPage(new SettingsPage(_s, this)))),
            Top("Edit", Item("Undo", () => { if (Lib.Undo()) Say("Undone"); }), Item("Find", FocusSearch), Item("Select all", () => { if (_listPage.IsVisible) _list.SelectAll(); })),
            Top("View", Item("All bookmarks", ShowAll)),
            Top("Window", Item("Minimize", () => WindowState = WindowState.Minimized), Item("Show Linked", () => App.Current.ShowMain())),
            Top("Help", Item("Check for updates…", () => ShowPage(new SettingsPage(_s, this)))),
        ];
    }

    // ---- drawing ----

    private void Refresh()
    {
        if (_folder is not null && !Lib.Folders.Contains(_folder)) _folder = null;
        var tags = Lib.TagCounts();
        if (_tag is not null && !tags.Any(t => t.Tag == _tag)) _tag = null;
        var onList = _listPage.IsVisible || !IsLoaded;
        var perFolder = Lib.State.Bookmarks.Values.CountBy(b => b.Folder).ToDictionary();
        _folderList.Update(Lib.Folders.Select(f => new SideItem("folder", f, perFolder.GetValueOrDefault(f), onList && f == _folder ? "on" : "")).ToList());
        _tagList.Update(tags.Select(t => new SideItem("tag", t.Tag, t.Count, onList && t.Tag == _tag ? "on" : "")).ToList());
        _noTags.IsVisible = tags.Count == 0;
        _allCount.Text = Lib.Count.ToString("N0");
        _navAll.Classes.Set("on", onList && _folder is null && _tag is null);
        RefreshList();
    }

    private void RefreshList()
    {
        var keep = Selected().ToHashSet();
        var find = (_search.Text ?? "").Trim();
        _rows = [.. Search.Run(Lib.State, new(find, _folder, _tag, _sort, _descending)).Select(b => new Row(b, find))];
        _refreshing = true;
        _list.ItemsSource = _rows;
        foreach (var r in _rows) if (keep.Contains(r.Id)) _list.SelectedItems!.Add(r);
        _refreshing = false;

        _list.IsVisible = _rows.Count > 0;
        _empty.IsVisible = _rows.Count == 0;
        var none = Lib.Count == 0;
        _emptyIcon.Kind = none ? "bookmark" : "search";
        _emptyTitle.Text = none ? "No bookmarks yet" : "Nothing found";
        _emptyText.Text = none ? "Add your first link, or bring in everything from your browser with an HTML export."
            : find.Length > 0 ? $"No bookmarks match \"{find}\"{((_folder ?? _tag) switch { null => "", _ => " in this view" })}." : "This view has no bookmarks.";
        _emptyFirst.IsVisible = none;
        _emptyAll.IsVisible = !none;
        _clearSearch.IsVisible = find.Length > 0;
        foreach (var (key, b) in _heads) b.Content = (key == "Url" ? "URL" : key) + (key == _sort.ToString() ? _descending ? "  ▾" : "  ▴" : "");
        SelectionChanged();
        Status();
    }

    private void Status()
    {
        var shown = _rows.Count;
        _statusLeft.Text = !_listPage.IsVisible && IsLoaded ? "" : (shown == Lib.Count ? Library.Many(shown) : $"Showing {shown:N0} of {Lib.Count:N0}")
            + (_folder is not null ? $"     Folder: {_folder}" : "") + (_tag is not null ? $"     Tag: {_tag}" : "");
        _statusRight.Text = _backupProblem is not null ? "Backup failed: " + _backupProblem : _s.LastBackup is { } t ? "Last backup: " + When(t) : "No backup yet";
        _statusRight.Foreground = _backupProblem is not null ? Ui.Solid("#FFB0B0") : Ui.Mute;
    }

    public void BackupFailed(string problem) { _backupProblem = problem; Status(); }

    public static string When(DateTime t) => (t.Date == DateTime.Today ? "today" : t.Date == DateTime.Today.AddDays(-1) ? "yesterday" : t.ToString("MMM d, yyyy")) + t.ToString(", h:mm tt");

    // ---- selection ----

    private List<long> Selected() => [.. _list.SelectedItems!.Cast<Row>().Select(r => r.Id)];

    private void SelectionChanged()
    {
        var n = _list.SelectedItems!.Count;
        _oneBar.IsVisible = n < 2;
        _manyBar.IsVisible = n > 1;
        _manyCount.Text = $"{n:N0} selected";
        _open.IsEnabled = _edit.IsEnabled = _delete.IsEnabled = n == 1;
        _selectAll.IsChecked = n > 0 && n == _rows.Count;
    }

    // ---- moving around ----

    private void Go(string? folder = null, string? tag = null)
    {
        (_folder, _tag) = (folder, tag);
        ShowPage(null);
    }

    private void ShowPage(Control? page)
    {
        _page.Content = page;
        _page.IsVisible = page is not null;
        _listPage.IsVisible = page is null;
        _navImport.Classes.Set("on", page is ImportPage);
        _navExport.Classes.Set("on", page is ExportPage);
        _navSettings.Classes.Set("on", page is SettingsPage);
        _list.UnselectAll();
        Refresh();
    }

    public void ShowAll() { _search.Text = ""; Go(); }

    private void FocusSearch() { if (!_listPage.IsVisible) Go(); _list.UnselectAll(); _search.Focus(); _search.SelectAll(); }

    // ---- folders and tags ----

    private void SideMenu(Control at, SideItem i)
    {
        var folder = i.Kind == "folder";
        var rename = new MenuItem { Header = "Rename" };
        rename.Click += async (_, _) => await Rename(i);
        var delete = new MenuItem { Header = folder ? "Delete folder" : "Remove tag", IsEnabled = !folder || Lib.Folders.Count > 1 };
        delete.Click += async (_, _) => { if (folder) await DeleteFolder(i); else { Lib.RemoveTag(i.Name); Did(); } };
        new ContextMenu { ItemsSource = new[] { rename, delete } }.Open(at);
    }

    private async Task NewFolder()
    {
        var d = new NameDialog("New folder", "Folder name", "", "For example: Travel", "Create", n => Lib.FolderNameProblem(n));
        if (await d.ShowDialog<bool?>(this) == true) { Lib.AddFolder(d.Value); Did(); }
    }

    private async Task Rename(SideItem i)
    {
        var folder = i.Kind == "folder";
        var d = folder ? new NameDialog("Rename folder", "Folder name", i.Name, "", "Rename", n => Lib.FolderNameProblem(n, i.Name))
            : new NameDialog("Rename tag", "Tag name", i.Name, "", "Rename", n => Library.CleanTags([n]).IsEmpty ? "Type a name first." : null, "If the new name is already a tag, the two become one.");
        if (await d.ShowDialog<bool?>(this) != true || d.Value == i.Name) return;
        var here = i.Name == (folder ? _folder : _tag);
        if (here) (_folder, _tag) = (null, null);
        if (folder) Lib.RenameFolder(i.Name, d.Value); else Lib.RenameTag(i.Name, d.Value);
        if (here) { if (folder) _folder = d.Value; else _tag = Library.CleanTags([d.Value])[0]; Refresh(); }
        Did();
    }

    private async Task DeleteFolder(SideItem i)
    {
        if (i.Count == 0) Lib.DeleteFolder(i.Name, Lib.Folders.First(f => f != i.Name));
        else
        {
            var d = new DeleteFolderDialog(i.Name, i.Count, Lib.Folders.Where(f => f != i.Name));
            if (await d.ShowDialog<bool?>(this) != true) return;
            Lib.DeleteFolder(i.Name, d.MoveTo);
        }
        Did();
    }

    // ---- bookmarks ----

    public async Task Edit(Bookmark? b)
    {
        while (true)
        {
            var d = new BookmarkDialog(_s, b, _folder, _tag);
            if (await d.ShowDialog<bool?>(this) != true) return;
            if (d.EditInstead is { } other) { b = other; continue; }
            if (b is null && d.Saved is { } saved && !_rows.Any(r => r.Id == saved.Id)) ShowAll();
            Say(b is null ? "Bookmark added" : "Changes saved", true, d.Saved!.Id);
            return;
        }
    }

    private Bookmark? One => _list.SelectedItems!.Count == 1 ? ((Row)_list.SelectedItem!).Bookmark : null;
    private void Open(Bookmark b) => _s.OpenInBrowser(b.Url);

    private async Task DeleteSelected()
    {
        var ids = Selected();
        if (ids.Count == 0) return;
        if (_s.Settings.ConfirmDelete)
        {
            var d = new ConfirmDialog(ids.Count == 1 ? "Delete bookmark?" : $"Delete {Library.Many(ids.Count)}?",
                (ids.Count == 1 ? $"\"{Lib.Find(ids[0])!.Title}\"" : "They") + " will be removed from your library. You can undo this right after.", "Delete");
            if (await d.ShowDialog<bool?>(this) != true) return;
        }
        Lib.Delete(ids);
        Did();
    }

    private async Task MoveSelected()
    {
        var ids = Selected();
        var d = new MoveDialog(ids.Count, Lib.Folders);
        if (await d.ShowDialog<bool?>(this) != true) return;
        Lib.Move(ids, d.Folder);
        _list.UnselectAll();
        Did();
    }

    private async Task TagSelected()
    {
        var ids = Selected();
        var d = new TagsDialog(ids.Count, ids.SelectMany(i => Lib.Find(i)!.Tags).Distinct().Order(), Lib.TagCounts().Select(t => t.Tag));
        if (await d.ShowDialog<bool?>(this) != true || (d.Add.IsEmpty && d.Remove.Count == 0)) return;
        Lib.EditTags(ids, d.Add, d.Remove);
        _list.UnselectAll();
        Did();
    }

    // ---- message with undo ----

    /// <summary>Tells what the last change did, with a way back.</summary>
    public void Did() => Say(Lib.UndoText ?? "", true);

    public void Say(string text, bool undo = false, long select = 0)
    {
        _toastText.Text = text;
        _undo.IsVisible = undo && Lib.CanUndo;
        _toast.IsVisible = true;
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(undo ? 8 : 3);
        _toastTimer.Start();
        if (select != 0 && _rows.FirstOrDefault(r => r.Id == select) is { } row) { _list.SelectedItems!.Clear(); _list.SelectedItem = row; _list.ScrollIntoView(row); }
    }

    private void HideToast() { _toastTimer.Stop(); _toast.IsVisible = false; }

    // ---- keys and closing ----

    private void Window_KeyDown(object? sender, KeyEventArgs e)
    {
        // the Command key is the Mac's Ctrl
        var cmd = e.KeyModifiers == KeyModifiers.Meta;
        var typing = FocusManager?.GetFocusedElement() is TextBox;
        var inList = _listPage.IsVisible && !typing;
        e.Handled = true;
        if (cmd && e.Key == Key.F) FocusSearch();
        else if (cmd && e.Key == Key.N) _ = Edit(null);
        else if (cmd && e.Key == Key.Z && !typing) { if (Lib.Undo()) Say("Undone"); }
        else if (cmd && e.Key == Key.A && inList) _list.SelectAll();
        else if (cmd && e.Key == Key.OemComma) ShowPage(new SettingsPage(_s, this));
        else if ((e.Key == Key.Delete || e.Key == Key.Back && cmd) && inList) _ = DeleteSelected();
        else if (e.Key == Key.Enter && FocusManager?.GetFocusedElement() is ListBoxItem && One is { } b) Open(b);
        else if (e.Key == Key.Escape && _listPage.IsVisible && _list.SelectedItems!.Count > 0) _list.UnselectAll();
        else if (e.Key == Key.Escape && typing && _search.IsFocused) _search.Text = "";
        else if (e.Key == Key.Down && _search.IsFocused && _rows.Count > 0) { _list.SelectedIndex = 0; (_list.ContainerFromIndex(0) as ListBoxItem)?.Focus(); }
        else e.Handled = false;
    }

    public void SaveSize()
    {
        if (WindowState != WindowState.Normal || Bounds.Width < 100) return;
        try { _s.Change(_s.Settings with { Width = Bounds.Width, Height = Bounds.Height }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // only the window size is lost
    }
}
