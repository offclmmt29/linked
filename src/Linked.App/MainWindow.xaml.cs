using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Linked.Core;

namespace Linked.App;

/// <summary>One line in the list.</summary>
public sealed class Row(Bookmark b, string find)
{
    public Bookmark Bookmark => b;
    public long Id => b.Id;
    public string Title => b.Title;
    public string Url { get; } = Links.Display(b.Url);
    public string Folder => b.Folder;
    public string Find => find;
    public string Added { get; } = Day(b.Added.ToLocalTime().Date);
    public IEnumerable<string> FirstTags => b.Tags.Take(2);
    public string MoreTags => b.Tags.Length > 2 ? $"+{b.Tags.Length - 2}" : "";
    public string AllTags => string.Join(", ", b.Tags);
    public string SelectLabel => "Select " + b.Title;
    public string OpenLabel => "Open " + b.Title;
    public string EditLabel => "Edit " + b.Title;

    private static string Day(DateTime d) => d == DateTime.Today ? "Today" : d == DateTime.Today.AddDays(-1) ? "Yesterday" : d.ToString("MMM d, yyyy");
}

public sealed record SideItem(string Kind, string Name, int Count, string State, bool Private = false)
{
    public string IconKind => Private ? "lock" : Kind;
    public string Label => (Kind == "folder" ? "Folder " : "Tag ") + Name;
    public string MenuLabel => "Options for " + Label;
}

/// <summary>Changes only the rows that differ, so keyboard focus stays put and screen readers see the new rows.</summary>
public sealed class SideList : ItemsControl
{
    private readonly System.Collections.ObjectModel.ObservableCollection<SideItem> _rows = [];
    public SideList() => ItemsSource = _rows;

    public void Update(List<SideItem> rows)
    {
        while (_rows.Count > rows.Count) _rows.RemoveAt(_rows.Count - 1);
        for (var i = 0; i < rows.Count; i++)
        {
            if (i == _rows.Count) _rows.Add(rows[i]);
            else if (_rows[i] != rows[i]) _rows[i] = rows[i];
        }
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(this)?.ResetChildrenCache());
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);
}

public sealed class SearchWidth : IValueConverter
{
    public static readonly SearchWidth It = new();
    public object Convert(object v, Type t, object p, CultureInfo c) => Math.Clamp((double)v - 375, 160, 400);
    public object ConvertBack(object v, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public partial class MainWindow : Window
{
    private readonly Session _s;
    private readonly DispatcherTimer _toastTimer = new();
    private string? _folder, _tag;
    private SortBy _sort = SortBy.Title;
    private bool _descending, _refreshing;
    private string? _backupProblem;
    private int? _days; // how many days back the date filter reaches; 0 is today

    private static readonly (int? Days, string Name)[] Dates = [(null, "Any time"), (0, "Today"), (6, "Last 7 days"), (29, "Last 30 days")];
    public const string PrivateKeys = "Ctrl + Shift + L";

    private Library Lib => _s.Library;

    public MainWindow(Session s)
    {
        _s = s;
        InitializeComponent();
        Title = "Linked v" + Session.VersionText;
        Width = Math.Clamp(s.Settings.Width, MinWidth, Math.Max(MinWidth, SystemParameters.WorkArea.Width));
        Height = Math.Clamp(s.Settings.Height, MinHeight, Math.Max(MinHeight, SystemParameters.WorkArea.Height));
        SourceInitialized += (_, _) => Native.DarkTitle(this);
        _toastTimer.Tick += (_, _) => HideToast();
        Lib.Changed += Refresh;
        s.BackupsChanged += () => { _backupProblem = null; Status(); };
        Refresh();
    }

    // ---- drawing ----

    private void Refresh()
    {
        if (_folder is not null && !Lib.Folders.Contains(_folder)) _folder = null;
        var tags = Lib.TagCounts();
        if (_tag is not null && !tags.Any(t => t.Tag == _tag)) _tag = null;
        var onList = ListPage.Visibility == Visibility.Visible; // also right while the window is hidden near the clock
        var perFolder = Lib.State.Bookmarks.Values.CountBy(b => b.Folder).ToDictionary();
        FolderList.Update(Lib.Folders.Select(f => new SideItem("folder", f, perFolder.GetValueOrDefault(f), onList && f == _folder ? "on" : "", Lib.State.IsPrivate(f))).ToList());
        TagList.Update(tags.Select(t => new SideItem("tag", t.Tag, t.Count, onList && t.Tag == _tag ? "on" : "")).ToList());
        NoTags.Show(tags.Count == 0);
        AllCount.Text = Lib.Count.ToString("N0");
        NavAll.Tag = onList && _folder is null && _tag is null ? "on" : "";
        RefreshList();
    }

    private void RefreshList()
    {
        var keep = Selected().ToHashSet();
        var find = SearchBox.Text.Trim();
        var rows = Search.Run(Lib.State, new(find, _folder, _tag, _sort, _descending, _days is { } back ? DateTime.Today.AddDays(-back) : null)).Select(b => new Row(b, find)).ToList();
        _refreshing = true;
        List.ItemsSource = rows;
        foreach (var r in rows) if (keep.Contains(r.Id)) List.SelectedItems.Add(r);
        _refreshing = false;

        List.Show(rows.Count > 0);
        Empty.Show(rows.Count == 0);
        var none = Lib.Count == 0;
        EmptyIcon.Kind = none ? "bookmark" : "search";
        EmptyTitle.Text = none ? "No bookmarks yet" : "Nothing found";
        EmptyText.Text = none ? "Add your first link, or bring in everything from your browser with an HTML export."
            : find.Length > 0 ? $"No bookmarks match \"{find}\"{(_folder is null && _tag is null && _days is null ? "" : " in this view")}."
            : _days is { } since ? $"Nothing here was added {(since == 0 ? "today" : "in the last " + (since + 1) + " days")}." : "This view has no bookmarks.";
        EmptyDate.Show(_days is not null);
        EmptyFirst.Show(none);
        EmptyAll.Show(!none);
        ClearSearch.Show(find.Length > 0);
        foreach (var c in ((GridView)List.View).Columns)
            if (c.Header is GridViewColumnHeader { Tag: string t } h)
            {
                var text = (t == "Url" ? "URL" : t) + (t == _sort.ToString() ? _descending ? "  ▾" : "  ▴" : "");
                if (t == "Added") AddedText.Text = text; else h.Content = text;
            }
        DateFilter.Foreground = (Brush)FindResource(_days is null ? "Mute" : "Accent");
        SelectionChanged();
        Status();
    }

    private void Status()
    {
        var shown = List.Items.Count;
        StatusLeft.Text = ListPage.Visibility != Visibility.Visible ? "" : (shown == Lib.Count ? Library.Many(shown) : $"Showing {shown:N0} of {Lib.Count:N0}")
            + (_folder is not null ? $"     Folder: {_folder}" : "") + (_tag is not null ? $"     Tag: {_tag}" : "") + (_days is not null ? $"     Added: {Dates.First(d => d.Days == _days).Name}" : "");
        HideButton.Show(Lib.HasOpenPrivate);
        StatusRight.Text = _backupProblem is not null ? "Backup failed: " + _backupProblem : _s.LastBackup is { } t ? "Last backup: " + When(t) : "No backup yet";
        StatusRight.Foreground = _backupProblem is not null ? Ui.Solid("#FFB0B0") : (Brush)FindResource("Mute");
    }

    public void BackupFailed(string problem) { _backupProblem = problem; Status(); }

    public static string When(DateTime t) => (t.Date == DateTime.Today ? "today" : t.Date == DateTime.Today.AddDays(-1) ? "yesterday" : t.ToString("MMM d, yyyy")) + t.ToString(", h:mm tt");

    private void List_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        const double added = 112, url = 60;
        var w = Math.Max(300, List.ActualWidth - 36 - 72 - 26 - added);
        (ColTags.Width, ColFolder.Width, ColAdded.Width) = (w * .24, w * .15, added);
        var both = w - ColTags.Width - ColFolder.Width; // the name and URL columns share what is left
        ColTitle.Width = Math.Clamp(_s.Settings.NameWidth ?? both * .57, 90, both - url);
        ColUrl.Width = both - ColTitle.Width;
    }

    // ---- name column width ----

    private double? _dragging;

    private void SetName(double? width, bool save)
    {
        var both = ColTitle.Width + ColUrl.Width;
        ColTitle.Width = Math.Clamp(width ?? both * .57, 90, both - 60);
        ColUrl.Width = both - ColTitle.Width;
        if (save) _s.Change(_s.Settings with { NameWidth = width is null ? null : ColTitle.Width });
    }

    private void Name_Drag(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e) { e.Handled = true; _dragging = (_dragging ?? ColTitle.Width) + e.HorizontalChange; SetName(_dragging, false); _dragging = ColTitle.Width; }
    private void Name_Dragged(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e) { e.Handled = true; if (_dragging is { } w) SetName(w, true); _dragging = null; }
    private void Name_Reset(object sender, MouseButtonEventArgs e) { e.Handled = true; SetName(null, true); }
    private void Name_Key(object sender, KeyEventArgs e) { if (e.Key is Key.Left or Key.Right) { e.Handled = true; SetName(ColTitle.Width + (e.Key == Key.Left ? -16 : 16), true); } }

    // ---- date filter ----

    private void DateFilter_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        var menu = new ContextMenu { PlacementTarget = DateFilter, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var (days, name) in Dates)
        {
            var i = new MenuItem { Header = name, IsCheckable = true, IsChecked = days == _days };
            i.Click += (_, _) => { if (days is not null) (_sort, _descending) = (SortBy.Added, true); SetDays(days); };
            menu.Items.Add(i);
        }
        menu.IsOpen = true;
    }

    private void AnyDate_Click(object sender, RoutedEventArgs e) => SetDays(null);
    private void SetDays(int? days) { _days = days; List.UnselectAll(); RefreshList(); }

    // ---- private folders ----

    private void MakePrivate(SideItem i)
    {
        var d = new PrivateDialog(i.Name, i.Count) { Owner = this };
        if (d.ShowDialog() != true) return;
        Lib.MakePrivate(i.Name, d.Password);
        AfterHiding($"\"{i.Name}\" is hidden. Press {PrivateKeys} to see it again.", 7);
    }

    /// <summary>Hides private folders that are showing, or asks for the password when none are.</summary>
    public void TogglePrivate()
    {
        if (Lib.HasOpenPrivate) { HidePrivate(); return; }
        IReadOnlyList<string> shown = [];
        var d = new UnlockDialog(p => (shown = Lib.ShowPrivate(p)).Count > 0) { Owner = this };
        if (d.ShowDialog() != true) return;
        SearchBox.Clear();
        _days = null;
        HideToast();
        Go(shown[0]);
    }

    public void HidePrivate(bool quiet = false)
    {
        if (!Lib.HasOpenPrivate) return;
        Lib.HidePrivate();
        AfterHiding(quiet ? null : "Private folders hidden", 3);
    }

    // screens that were open may still list the folder, so go back to the bookmarks
    private void AfterHiding(string? text, int seconds) { HideToast(); ShowPage(null); if (text is not null) Say(text, seconds: seconds); }
    private void HidePrivate_Click(object sender, RoutedEventArgs e) => HidePrivate();

    // ---- selection ----

    private List<long> Selected() => [.. List.SelectedItems.Cast<Row>().Select(r => r.Id)];

    private void List_Selection(object sender, SelectionChangedEventArgs e) { if (!_refreshing) SelectionChanged(); }

    private void SelectionChanged()
    {
        var n = List.SelectedItems.Count;
        OneBar.Show(n < 2);
        ManyBar.Show(n > 1);
        ManyCount.Text = $"{n:N0} selected";
        OpenButton.IsEnabled = EditButton.IsEnabled = DeleteButton.IsEnabled = n == 1;
        SelectAll.IsChecked = n > 0 && n == List.Items.Count;
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e) { e.Handled = true; if (SelectAll.IsChecked == true) List.SelectAll(); else List.UnselectAll(); }
    private void Unselect_Click(object sender, RoutedEventArgs e) => List.UnselectAll();

    // ---- moving around ----

    private void Go(string? folder = null, string? tag = null)
    {
        (_folder, _tag) = (folder, tag);
        ShowPage(null);
    }

    private void ShowPage(object? page)
    {
        Page.Content = page;
        Page.Show(page is not null);
        ListPage.Show(page is null);
        NavImport.Tag = page is ImportPage ? "on" : "";
        NavExport.Tag = page is ExportPage ? "on" : "";
        NavSettings.Tag = page is SettingsPage ? "on" : "";
        UpdateLayout();
        List.UnselectAll();
        Refresh();
    }

    public void ShowAll() { SearchBox.Clear(); _days = null; Go(); }
    private void All_Click(object sender, RoutedEventArgs e) => ShowAll();
    private void Nav_Click(object sender, RoutedEventArgs e) =>
        ShowPage(sender == NavImport ? new ImportPage(_s, this) : sender == NavExport ? new ExportPage(_s, this) : new SettingsPage(_s, this));
    private void EmptyImport_Click(object sender, RoutedEventArgs e) => ShowPage(new ImportPage(_s, this));
    private void Side_Click(object sender, RoutedEventArgs e) { var i = (SideItem)((FrameworkElement)sender).DataContext; if (i.Kind == "folder") Go(i.Name); else Go(tag: i.Name); }
    private void TagChip_Click(object sender, RoutedEventArgs e) { e.Handled = true; Go(tag: (string)((FrameworkElement)sender).DataContext); }

    private void Search_Changed(object sender, TextChangedEventArgs e) { if (IsInitialized) { List.UnselectAll(); RefreshList(); } }
    private void ClearSearch_Click(object sender, RoutedEventArgs e) { SearchBox.Clear(); SearchBox.Focus(); }

    private void Header_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader { Tag: string t }) return;
        var by = Enum.Parse<SortBy>(t);
        (_descending, _sort) = (by == _sort ? !_descending : by == SortBy.Added, by); // newest first
        RefreshList();
    }

    // ---- folders and tags ----

    private void SideMenu_Click(object sender, RoutedEventArgs e) => SideMenu((FrameworkElement)sender, (SideItem)((FrameworkElement)sender).DataContext);

    protected override void OnPreviewMouseRightButtonUp(MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement { DataContext: SideItem i } f) { SideMenu(f, i, true); e.Handled = true; }
        base.OnPreviewMouseRightButtonUp(e);
    }

    private void SideMenu(FrameworkElement at, SideItem i, bool mouse = false)
    {
        var folder = i.Kind == "folder";
        var rename = new MenuItem { Header = "Rename" };
        rename.Click += (_, _) => Rename(i);
        var delete = new MenuItem { Header = folder ? "Delete folder" : "Remove tag", IsEnabled = !folder || Lib.CanLose(i.Name) };
        delete.Click += (_, _) => { if (folder) DeleteFolder(i); else { Lib.RemoveTag(i.Name); Did(); } };
        var menu = new ContextMenu { PlacementTarget = at, Placement = mouse ? System.Windows.Controls.Primitives.PlacementMode.MousePoint : System.Windows.Controls.Primitives.PlacementMode.Bottom };
        menu.Items.Add(rename);
        if (folder && i.Private)
        {
            var hide = new MenuItem { Header = "Hide now" };
            hide.Click += (_, _) => HidePrivate();
            var stop = new MenuItem { Header = "Stop hiding" };
            stop.Click += (_, _) => { Lib.StopHiding(i.Name); Did(); };
            menu.Items.Add(hide);
            menu.Items.Add(stop);
        }
        else if (folder)
        {
            var make = new MenuItem { Header = "Make private", IsEnabled = Lib.CanLose(i.Name) };
            make.Click += (_, _) => MakePrivate(i);
            menu.Items.Add(make);
        }
        menu.Items.Add(delete);
        menu.IsOpen = true;
    }

    private void NewFolder_Click(object sender, RoutedEventArgs e)
    {
        var d = new NameDialog("New folder", "Folder name", "", "For example: Travel", "Create", n => Lib.FolderNameProblem(n)) { Owner = this };
        if (d.ShowDialog() == true) { Lib.AddFolder(d.Value); Did(); }
    }

    private void Rename(SideItem i)
    {
        var folder = i.Kind == "folder";
        var d = folder ? new NameDialog("Rename folder", "Folder name", i.Name, "", "Rename", n => Lib.FolderNameProblem(n, i.Name))
            : new NameDialog("Rename tag", "Tag name", i.Name, "", "Rename", n => Library.CleanTags([n]).IsEmpty ? "Type a name first." : null, "If the new name is already a tag, the two become one.");
        d.Owner = this;
        if (d.ShowDialog() != true || d.Value == i.Name) return;
        var here = i.Name == (folder ? _folder : _tag);
        if (here) (_folder, _tag) = (null, null);
        if (folder) Lib.RenameFolder(i.Name, d.Value); else Lib.RenameTag(i.Name, d.Value);
        if (here) { if (folder) _folder = d.Value; else _tag = Library.CleanTags([d.Value])[0]; Refresh(); }
        Did();
    }

    private void DeleteFolder(SideItem i)
    {
        if (i.Count == 0) Lib.DeleteFolder(i.Name, null);
        else
        {
            var d = new DeleteFolderDialog(i.Name, i.Count, Lib.Folders.Where(f => f != i.Name)) { Owner = this };
            if (d.ShowDialog() != true) return;
            Lib.DeleteFolder(i.Name, d.MoveTo);
        }
        Did();
    }

    // ---- bookmarks ----

    private void Add_Click(object sender, RoutedEventArgs e) => Edit(null);

    private void Edit(Bookmark? b)
    {
        while (true)
        {
            var d = new BookmarkDialog(_s, b, _folder, _tag) { Owner = this };
            if (d.ShowDialog() != true) return;
            if (d.EditInstead is { } other) { b = other; continue; }
            if (b is null && d.Saved is { } saved && !List.Items.Cast<Row>().Any(r => r.Id == saved.Id)) ShowAll();
            Say(b is null ? "Bookmark added" : "Changes saved", true, d.Saved!.Id);
            return;
        }
    }

    private Bookmark? One => List.SelectedItems.Count == 1 ? ((Row)List.SelectedItem).Bookmark : null;
    private void Open(Bookmark b) => _s.OpenInBrowser(b.Url);
    private void Open_Click(object sender, RoutedEventArgs e) { if (One is { } b) Open(b); }
    private void Edit_Click(object sender, RoutedEventArgs e) { if (One is { } b) Edit(b); }
    private void RowOpen_Click(object sender, RoutedEventArgs e) => Open(((Row)((FrameworkElement)sender).DataContext).Bookmark);
    private void RowEdit_Click(object sender, RoutedEventArgs e) => Edit(((Row)((FrameworkElement)sender).DataContext).Bookmark);

    private void List_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.OriginalSource is not DependencyObject o) return;
        for (var x = o; x is not null && x != List; x = x is Visual ? VisualTreeHelper.GetParent(x) : LogicalTreeHelper.GetParent(x))
        {
            if (x is System.Windows.Controls.Primitives.ButtonBase) return;
            if (x is ListViewItem { Content: Row r }) { Open(r.Bookmark); return; }
        }
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var ids = Selected();
        if (ids.Count == 0) return;
        if (_s.Settings.ConfirmDelete)
        {
            var d = new ConfirmDialog(ids.Count == 1 ? "Delete bookmark?" : $"Delete {Library.Many(ids.Count)}?",
                (ids.Count == 1 ? $"\"{Lib.Find(ids[0])!.Title}\"" : "They") + " will be removed from your library. You can undo this right after.", "Delete") { Owner = this };
            if (d.ShowDialog() != true) return;
        }
        Lib.Delete(ids);
        Did();
    }

    private void Move_Click(object sender, RoutedEventArgs e)
    {
        var ids = Selected();
        var d = new MoveDialog(ids.Count, Lib.Folders) { Owner = this };
        if (d.ShowDialog() != true) return;
        Lib.Move(ids, d.Folder);
        List.UnselectAll();
        Did();
    }

    private void Tags_Click(object sender, RoutedEventArgs e)
    {
        var ids = Selected();
        var d = new TagsDialog(ids.Count, ids.SelectMany(i => Lib.Find(i)!.Tags).Distinct().Order(), Lib.TagCounts().Select(t => t.Tag)) { Owner = this };
        if (d.ShowDialog() != true || (d.Add.IsEmpty && d.Remove.Count == 0)) return;
        Lib.EditTags(ids, d.Add, d.Remove);
        List.UnselectAll();
        Did();
    }

    // ---- message with undo ----

    /// <summary>Tells what the last change did, with a way back.</summary>
    public void Did() => Say(Lib.UndoText ?? "", true);

    public void Say(string text, bool undo = false, long select = 0, int seconds = 3)
    {
        ToastText.Text = text;
        UndoButton.Show(undo && Lib.CanUndo);
        Toast.Show(true);
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(undo ? 8 : seconds);
        _toastTimer.Start();
        if (select != 0 && List.Items.Cast<Row>().FirstOrDefault(r => r.Id == select) is { } row) { List.SelectedItems.Clear(); List.SelectedItem = row; List.ScrollIntoView(row); }
    }

    private void HideToast() { _toastTimer.Stop(); Toast.Show(false); }
    private void Undo_Click(object sender, RoutedEventArgs e) { if (Lib.Undo()) Say("Undone"); }

    // ---- keys and closing ----

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        var ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        var typing = Keyboard.FocusedElement is TextBox;
        var inList = ListPage.IsVisible && !typing;
        e.Handled = true;
        if (ctrl && e.Key == Key.F) { if (!ListPage.IsVisible) Go(); List.UnselectAll(); SearchBox.Focus(); SearchBox.SelectAll(); }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.L) TogglePrivate();
        else if (ctrl && e.Key == Key.N) Edit(null);
        else if (ctrl && e.Key == Key.Z && !typing) Undo_Click(this, e);
        else if (ctrl && e.Key == Key.A && inList) List.SelectAll();
        else if (e.Key == Key.Delete && inList) Delete_Click(this, e);
        else if (e.Key == Key.Enter && Keyboard.FocusedElement is ListViewItem && One is { } b) Open(b);
        else if (e.Key == Key.Escape && ListPage.IsVisible && List.SelectedItems.Count > 0) List.UnselectAll();
        else if (e.Key == Key.Escape && typing && SearchBox.IsFocused) SearchBox.Clear();
        else if (e.Key == Key.Down && SearchBox.IsFocused && List.Items.Count > 0) { List.SelectedIndex = 0; (List.ItemContainerGenerator.ContainerFromIndex(0) as ListViewItem)?.Focus(); }
        else e.Handled = false;
    }

    public void SaveSize()
    {
        var r = WindowState == WindowState.Normal ? new Rect(0, 0, ActualWidth, ActualHeight) : RestoreBounds;
        if (r.IsEmpty || r.Width < 100) return;
        try { _s.Change(_s.Settings with { Width = r.Width, Height = r.Height }); }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { } // only the window size is lost
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (App.Current.StayInTray()) e.Cancel = true;
    }
}
