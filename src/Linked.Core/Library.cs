using System.Collections.Immutable;

namespace Linked.Core;

/// <summary>The bookmarks in memory. Every change is saved to the database first, then shown,
/// and the state before the last change is kept so it can be undone.</summary>
public sealed class Library
{
    public static readonly string[] StarterFolders = ["General", "Work", "Reading", "Shopping"];
    public const string ImportFolder = "Imported";

    private readonly Database _db;
    private LibraryState? _undo;
    private Dictionary<string, long>? _byUrl;
    private long _nextId;

    public LibraryState State { get; private set; }
    public string? UndoText { get; private set; }
    public bool CanUndo => _undo is not null;
    public event Action? Changed;

    public Library(Database db)
    {
        _db = db;
        State = db.Load();
        if (State.Folders.IsEmpty) { var s = State with { Folders = [.. StarterFolders] }; db.Save(State, s); State = s; }
        _nextId = State.Bookmarks.IsEmpty ? 1 : State.Bookmarks.Keys.Max() + 1;
    }

    public int Count => State.Bookmarks.Count;
    public ImmutableList<string> Folders => State.Folders;
    public Bookmark? Find(long id) => State.Bookmarks.GetValueOrDefault(id);

    public Bookmark? FindByUrl(string url, long except = 0)
    {
        if (_byUrl is null)
        {
            _byUrl = [];
            foreach (var b in State.Bookmarks.Values) _byUrl.TryAdd(Links.Key(b.Url), b.Id);
        }
        if (!_byUrl.TryGetValue(Links.Key(url), out var id)) return null;
        if (id != except) return Find(id);
        var key = Links.Key(url);
        return State.Bookmarks.Values.FirstOrDefault(b => b.Id != except && Links.Key(b.Url) == key);
    }

    /// <summary>Tags with how many bookmarks use them, most used first.</summary>
    public IReadOnlyList<(string Tag, int Count)> TagCounts() =>
        [.. State.Bookmarks.Values.SelectMany(b => b.Tags).GroupBy(t => t).Select(g => (g.Key, g.Count()))
            .OrderByDescending(x => x.Item2).ThenBy(x => x.Key, StringComparer.CurrentCultureIgnoreCase)];

    public static ImmutableArray<string> ParseTags(string text) =>
        CleanTags(text.Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries));

    public static ImmutableArray<string> CleanTags(IEnumerable<string> tags) =>
        [.. tags.Select(t => t.Trim().TrimStart('#').Replace(",", "").ToLowerInvariant()).Where(t => t.Length > 0).Distinct()];

    // ---- bookmarks ----

    public Bookmark Add(Bookmark b, string what = "Bookmark added") => AddMany([b], what)[0];

    public IReadOnlyList<Bookmark> AddMany(IEnumerable<Bookmark> items, string? what = null)
    {
        var added = items.Select(b => b with { Id = _nextId++, Tags = CleanTags(b.Tags), Folder = FolderName(b.Folder) }).ToList();
        if (added.Count == 0) return added;
        var folders = State.Folders;
        foreach (var f in added.Select(b => b.Folder).Distinct(StringComparer.OrdinalIgnoreCase))
            if (!Has(folders, f)) folders = folders.Add(f);
        // spelling of an existing folder wins, so "news" joins "News"
        added = [.. added.Select(b => b with { Folder = folders.First(f => Same(f, b.Folder)) })];
        Commit(new(State.Bookmarks.AddRange(added.Select(b => KeyValuePair.Create(b.Id, b))), folders), what ?? $"Added {Many(added.Count)}");
        return added;
    }

    public void Update(Bookmark b) =>
        Commit(State with { Bookmarks = State.Bookmarks.SetItem(b.Id, b with { Tags = CleanTags(b.Tags) }) }, "Changes saved");

    public void Delete(IReadOnlyCollection<long> ids)
    {
        var gone = ids.Select(Find).OfType<Bookmark>().ToList();
        if (gone.Count == 0) return;
        Commit(State with { Bookmarks = State.Bookmarks.RemoveRange(gone.Select(b => b.Id)) },
            gone.Count == 1 ? $"Deleted \"{gone[0].Title}\"" : $"Deleted {Many(gone.Count)}");
    }

    public void Move(IReadOnlyCollection<long> ids, string folder) =>
        Commit(State with { Bookmarks = Change(ids, b => b with { Folder = folder }) }, $"Moved {Many(ids.Count)} to {folder}");

    public void EditTags(IReadOnlyCollection<long> ids, IEnumerable<string> add, IEnumerable<string> remove)
    {
        var plus = CleanTags(add);
        var minus = remove.ToHashSet();
        if (plus.IsEmpty && minus.Count == 0) return;
        Commit(State with { Bookmarks = Change(ids, b => b with { Tags = CleanTags(b.Tags.Where(t => !minus.Contains(t)).Concat(plus)) }) },
            $"Changed tags on {Many(ids.Count)}");
    }

    /// <summary>Adds different tags to different bookmarks as one change, so one Undo takes all of it back.</summary>
    public void AddTags(IReadOnlyDictionary<long, ImmutableArray<string>> add)
    {
        var next = State.Bookmarks.SetItems(add.Where(a => Find(a.Key) is not null && !a.Value.IsEmpty)
            .Select(a => KeyValuePair.Create(a.Key, Find(a.Key)! with { Tags = CleanTags(Find(a.Key)!.Tags.Concat(a.Value)) })));
        if (add.Count == 0) return;
        Commit(State with { Bookmarks = next }, $"Added tags to {Many(add.Count)}");
    }

    /// <summary>Fills in a title found later. It is not a change the person made, so it does not replace what can be undone.</summary>
    public void SetFoundTitle(long id, string title)
    {
        if (Find(id) is not { NeedsTitle: true } old) return;
        var b = old with { Title = title, NeedsTitle = false };
        var next = State with { Bookmarks = State.Bookmarks.SetItem(id, b) };
        _db.Save(State, next);
        State = next;
        if (_undo is not null && _undo.Bookmarks.TryGetValue(id, out var before) && before.NeedsTitle && before.Url == old.Url)
            _undo = _undo with { Bookmarks = _undo.Bookmarks.SetItem(id, before with { Title = title, NeedsTitle = false }) };
        Changed?.Invoke();
    }

    // ---- folders ----

    /// <summary>Why this folder name can't be used, or null when it is fine.</summary>
    public string? FolderNameProblem(string name, string? current = null)
    {
        name = name.Trim();
        if (name.Length == 0) return "Type a name first.";
        return State.Folders.Any(f => Same(f, name) && f != current) ? $"You already have a folder called \"{name}\"." : null;
    }

    public void AddFolder(string name) => Commit(State with { Folders = State.Folders.Add(Usable(name, null)) }, $"Created folder \"{name.Trim()}\"");

    public void RenameFolder(string old, string name)
    {
        name = Usable(name, old);
        if (name == old) return;
        Commit(new(ChangeWhere(b => b.Folder == old, b => b with { Folder = name }), State.Folders.Replace(old, name)), $"Renamed to \"{name}\"");
    }

    /// <summary>Deletes a folder. Its bookmarks move to <paramref name="moveTo"/>, or are deleted too when that is null.</summary>
    public void DeleteFolder(string name, string? moveTo)
    {
        if (State.Folders.Count < 2) throw new InvalidOperationException("The last folder can't be deleted.");
        if (moveTo is not null && (moveTo == name || !State.Folders.Contains(moveTo))) throw new ArgumentException("Pick another folder.", nameof(moveTo));
        var items = moveTo is null
            ? State.Bookmarks.RemoveRange(State.Bookmarks.Values.Where(b => b.Folder == name).Select(b => b.Id))
            : ChangeWhere(b => b.Folder == name, b => b with { Folder = moveTo });
        Commit(new(items, State.Folders.Remove(name)), $"Deleted folder \"{name}\"");
    }

    // ---- tags ----

    public void RenameTag(string old, string name)
    {
        var clean = CleanTags([name]);
        if (clean.IsEmpty || clean[0] == old) return;
        Commit(State with { Bookmarks = ChangeWhere(b => b.Tags.Contains(old), b => b with { Tags = CleanTags(b.Tags.Select(t => t == old ? clean[0] : t)) }) },
            $"Renamed to \"{clean[0]}\"");
    }

    public void RemoveTag(string tag)
    {
        var n = State.Bookmarks.Values.Count(b => b.Tags.Contains(tag));
        Commit(State with { Bookmarks = ChangeWhere(b => b.Tags.Contains(tag), b => b with { Tags = b.Tags.Remove(tag) }) },
            $"Removed tag \"{tag}\" from {Many(n)}");
    }

    // ---- whole library ----

    /// <summary>Replaces everything, for restoring a backup. This can be undone like any other change.</summary>
    public void Replace(LibraryState state, string what)
    {
        Commit(state, what);
        _nextId = Math.Max(_nextId, state.Bookmarks.IsEmpty ? 1 : state.Bookmarks.Keys.Max() + 1);
    }

    public bool Undo()
    {
        if (_undo is not { } before) return false;
        _db.Save(State, before);
        State = before;
        _undo = null;
        UndoText = null;
        _byUrl = null;
        Changed?.Invoke();
        return true;
    }

    public static string Many(int n) => n == 1 ? "1 bookmark" : $"{n:N0} bookmarks";

    private void Commit(LibraryState next, string what)
    {
        _db.Save(State, next); // throws before anything changes in memory if the disk write fails
        _undo = State;
        UndoText = what;
        State = next;
        _byUrl = null;
        Changed?.Invoke();
    }

    private ImmutableDictionary<long, Bookmark> Change(IEnumerable<long> ids, Func<Bookmark, Bookmark> f) =>
        State.Bookmarks.SetItems(ids.Select(Find).OfType<Bookmark>().Select(b => KeyValuePair.Create(b.Id, f(b))));

    private ImmutableDictionary<long, Bookmark> ChangeWhere(Func<Bookmark, bool> which, Func<Bookmark, Bookmark> f) =>
        State.Bookmarks.SetItems(State.Bookmarks.Values.Where(which).Select(b => KeyValuePair.Create(b.Id, f(b))));

    private string Usable(string name, string? current) =>
        FolderNameProblem(name, current) is { } p ? throw new ArgumentException(p, nameof(name)) : name.Trim();
    private static string FolderName(string f) => string.IsNullOrWhiteSpace(f) ? ImportFolder : f.Trim();
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static bool Has(ImmutableList<string> l, string f) => l.Any(x => Same(x, f));
}
