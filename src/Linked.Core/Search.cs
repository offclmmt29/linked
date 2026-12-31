namespace Linked.Core;

public enum SortBy { Title, Url, Folder, Added }

public sealed record Query(string Text = "", string? Folder = null, string? Tag = null, SortBy Sort = SortBy.Title, bool Descending = false, DateTime? Since = null);

public static class Search
{
    /// <summary>Finds bookmarks where every typed word appears in the title, address, tags or notes.</summary>
    public static List<Bookmark> Run(LibraryState state, Query q)
    {
        var words = q.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var list = state.Bookmarks.Values.Where(b => (q.Folder is null || b.Folder == q.Folder) && (q.Tag is null || b.Tags.Contains(q.Tag)) && (q.Since is null || b.Added.ToUniversalTime() >= q.Since.Value.ToUniversalTime()) && words.All(w => Has(b, w))).ToList();
        var by = StringComparer.CurrentCultureIgnoreCase;
        list.Sort((a, b) =>
        {
            var c = q.Sort switch
            {
                SortBy.Url => string.CompareOrdinal(Links.Display(a.Url), Links.Display(b.Url)),
                SortBy.Folder => by.Compare(a.Folder, b.Folder),
                SortBy.Added => a.Added.CompareTo(b.Added),
                _ => by.Compare(a.Title, b.Title),
            };
            if (q.Descending) c = -c;
            if (c == 0) c = by.Compare(a.Title, b.Title);
            return c != 0 ? c : a.Id.CompareTo(b.Id);
        });
        return list;
    }

    private static bool Has(Bookmark b, string w) =>
        b.Title.Contains(w, StringComparison.CurrentCultureIgnoreCase) || b.Url.Contains(w, StringComparison.OrdinalIgnoreCase)
        || b.Tags.Any(t => t.Contains(w, StringComparison.CurrentCultureIgnoreCase)) || b.Notes.Contains(w, StringComparison.CurrentCultureIgnoreCase);
}
