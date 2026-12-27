using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace Linked.Core;

/// <summary>What the person allows: the most tags to suggest, and how many of them may be brand new.</summary>
public readonly record struct TagLimits(int MaxTags = 5, int MaxNew = 2)
{
    public const int MostTags = 10, MostNew = 5;
    public TagLimits Clamped() => new(Math.Clamp(MaxTags, 1, MostTags), Math.Clamp(MaxNew, 0, MostNew));
}

/// <summary>One bookmark and the tags the re-tag preview would add to it.</summary>
public sealed record TagChange(Bookmark Bookmark, ImmutableArray<string> Add);

/// <summary>Suggests tags with simple rules on this PC. Nothing is sent anywhere and nothing is saved by it.</summary>
public sealed partial class TagSuggester
{
    private static readonly (Regex Words, string Tag)[] Rules =
    [
        (R("docs?|documentation|handbook|reference|manual"), "docs"), (R("recipes?|cook|cooking|food|kitchen|eats"), "cooking"),
        (R("news|times"), "news"), (R("academy|courses?|learn|learning|school|tutorials?"), "learning"),
        (R("videos?|youtube"), "video"), (R("maps?|openstreetmap"), "maps"), (R("books?|library"), "books"),
        (R("shop|store|deals"), "shopping"), (R("music|spotify"), "music"), (R("games?|steam"), "games"),
    ];

    /// <summary>Words that say nothing about a link, so they are never suggested as a new tag.</summary>
    private static readonly HashSet<string> Filler =
    [
        "home", "page", "with", "from", "your", "official", "website", "https", "http", "this", "that", "welcome", "about",
        "article", "articles", "blog", "blogs", "news", "best", "top", "how", "guide", "what", "why", "when", "where", "who",
        "the", "and", "for", "you", "are", "all", "new", "more", "free", "online", "site", "com", "www", "org", "net",
        "post", "posts", "review", "reviews", "list", "tips", "ways", "year", "years", "words", "part", "index", "untitled",
    ];

    private readonly Library _library;
    private readonly Dictionary<string, List<Bookmark>> _byHost = [], _byWord = [];
    private readonly HashSet<string> _allTags = [];

    /// <summary>Looks at the whole library once, so asking many times (the re-tag preview) stays fast.</summary>
    public TagSuggester(Library library)
    {
        _library = library;
        foreach (var b in library.State.Bookmarks.Values)
        {
            _allTags.UnionWith(b.Tags);
            if (b.Tags.IsEmpty) continue;
            Add(_byHost, Links.Host(b.Url), b);
            foreach (var w in Words(b.Title)) Add(_byWord, w, b);
        }
    }

    public static IReadOnlyList<string> Suggest(string url, string title, Library library, long editing = 0, int max = 5, int maxNew = 2,
        IReadOnlySet<string>? rejected = null, string description = "") =>
        new TagSuggester(library).For(url, title, editing, new TagLimits(max, maxNew).Clamped(), rejected, description);

    /// <summary>Up to <paramref name="limits"/>.MaxTags tags, at most MaxNew of them not used anywhere in the library yet.</summary>
    public IReadOnlyList<string> For(string url, string title, long editing, TagLimits limits, IReadOnlySet<string>? rejected = null, string description = "")
    {
        var normal = Links.Normalize(url);
        var host = Links.Host(normal ?? "");
        if (host.Length == 0) return [];
        var text = (title + " " + description + " " + host + " " + new Uri(normal!).AbsolutePath).ToLowerInvariant();
        var parts = Split().Split(text).ToHashSet();
        var words = Words(title);

        // on big sites with mixed links, only tags used on a good share of them count
        Dictionary<string, int> siteTags = [], likeTags = [];
        var sameSite = 0;
        if (_byHost.TryGetValue(host, out var site))
            foreach (var b in site) if (b.Id != editing) { sameSite++; foreach (var t in b.Tags) siteTags[t] = siteTags.GetValueOrDefault(t) + 1; }
        HashSet<long> seen = [];
        foreach (var w in words)
        {
            // a word on hundreds of links tells us little, and skipping it keeps big libraries quick
            if (!_byWord.TryGetValue(w, out var list) || list.Count > 300) continue;
            foreach (var b in list)
                if (b.Id != editing && seen.Add(b.Id) && Links.Host(b.Url) != host)
                    foreach (var t in b.Tags) likeTags[t] = likeTags.GetValueOrDefault(t) + 1;
        }

        Dictionary<string, double> score = [];
        void Give(string t, double n) => score[t] = score.GetValueOrDefault(t) + n;
        foreach (var (t, n) in siteTags) { var share = (double)n / sameSite; if (share >= .25) Give(t, 3 + share); }
        foreach (var (t, n) in likeTags) Give(t, n > 1 ? 1.5 : 1);
        foreach (var t in _allTags) if (parts.Contains(t)) Give(t, 3);
        foreach (var (re, t) in Rules) if (re.IsMatch(text)) Give(t, 2.5);
        // plain words from the title and notes are the weakest idea, and are only ever new tags
        foreach (var w in Keywords(title)) if (!_allTags.Contains(w)) Give(w, .8);
        foreach (var w in Keywords(description)) if (!_allTags.Contains(w)) Give(w, .4);

        List<string> result = [];
        var fresh = 0;
        foreach (var (tag, _) in score.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal))
        {
            if (result.Count >= limits.MaxTags) break;
            if (rejected?.Contains(tag) == true) continue;
            if (!_allTags.Contains(tag)) { if (fresh >= limits.MaxNew) continue; fresh++; }
            result.Add(tag);
        }
        return result;
    }

    /// <summary>What re-tagging would add to each bookmark, for a preview. Nothing is changed. Bookmarks keep the tags they have.</summary>
    public IReadOnlyList<TagChange> Retag(TagLimits limits, Func<string, IReadOnlySet<string>?> rejectedFor, CancellationToken cancel = default)
    {
        limits = limits.Clamped();
        List<TagChange> changes = [];
        foreach (var b in _library.State.Bookmarks.Values.OrderBy(b => b.Id))
        {
            cancel.ThrowIfCancellationRequested();
            var room = limits.MaxTags - b.Tags.Length;
            if (room <= 0) continue;
            var host = Links.Host(b.Url);
            // ask for enough to still have room after the tags the bookmark already has are dropped
            var add = For(b.Url, b.Title, b.Id, limits with { MaxTags = limits.MaxTags + b.Tags.Length }, rejectedFor(host), b.Notes)
                .Where(t => !b.Tags.Contains(t)).Take(room).ToImmutableArray();
            if (!add.IsEmpty) changes.Add(new(b, add));
        }
        return changes;
    }

    private static void Add(Dictionary<string, List<Bookmark>> map, string key, Bookmark b)
    {
        if (!map.TryGetValue(key, out var list)) map[key] = list = [];
        list.Add(b);
    }

    private static HashSet<string> Words(string title) => [.. Split().Split(title.ToLowerInvariant()).Where(w => w.Length > 3 && !Filler.Contains(w))];

    /// <summary>Words worth a tag of their own: at least 3 letters, not filler, not a number or a year.</summary>
    private static IEnumerable<string> Keywords(string text) =>
        Split().Split(text.ToLowerInvariant()).Where(w => w.Length >= 3 && !Filler.Contains(w) && !Numbers().IsMatch(w) && w.Any(char.IsLetter)).Distinct().Take(12);

    private static Regex R(string words) => new($@"\b({words})\b", RegexOptions.Compiled);
    [GeneratedRegex(@"[^\p{L}\p{N}#+]+")]
    private static partial Regex Split();
    [GeneratedRegex(@"^\d+(st|nd|rd|th|s)?$")]
    private static partial Regex Numbers();
}
