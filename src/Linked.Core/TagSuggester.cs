using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Linked.Core;

/// <summary>Suggests tags with simple rules on this PC. Nothing is sent anywhere.</summary>
public static partial class TagSuggester
{
    private static readonly (Regex Words, string Tag)[] Rules =
    [
        (R("docs?|documentation|handbook|reference|manual"), "docs"), (R("recipes?|cook|cooking|food|kitchen|eats"), "cooking"),
        (R("news|times"), "news"), (R("academy|courses?|learn|learning|school|tutorials?"), "learning"),
        (R("videos?|youtube"), "video"), (R("maps?|openstreetmap"), "maps"), (R("books?|library"), "books"),
        (R("shop|store|deals"), "shopping"), (R("music|spotify"), "music"), (R("games?|steam"), "games"),
    ];
    private static readonly HashSet<string> Dull = ["home", "page", "with", "from", "your", "official", "website", "https", "this", "that", "welcome", "about"];
    private static readonly ConditionalWeakTable<Bookmark, HashSet<string>> TitleWords = [];

    public static IReadOnlyList<string> Suggest(string url, string title, Library library, long editing = 0, int max = 5)
    {
        var host = Links.Host(Links.Normalize(url) ?? "");
        if (host.Length == 0) return [];
        var text = (title + " " + host + " " + new Uri(Links.Normalize(url)!).AbsolutePath).ToLowerInvariant();
        var parts = Split().Split(text).ToHashSet();
        var words = Words(title);

        var sameSite = 0;
        Dictionary<string, int> siteTags = [], likeTags = [];
        HashSet<string> allTags = [];
        foreach (var b in library.State.Bookmarks.Values)
        {
            if (b.Id == editing) continue;
            allTags.UnionWith(b.Tags);
            if (b.Tags.IsEmpty) continue;
            if (Links.Host(b.Url) == host) { sameSite++; foreach (var t in b.Tags) siteTags[t] = siteTags.GetValueOrDefault(t) + 1; }
            else if (words.Count > 0 && TitleWords.GetValue(b, x => Words(x.Title)).Overlaps(words))
                foreach (var t in b.Tags) likeTags[t] = likeTags.GetValueOrDefault(t) + 1;
        }

        Dictionary<string, double> score = [];
        void Give(string t, double n) => score[t] = score.GetValueOrDefault(t) + n;
        // on big sites with mixed links, only tags used on a good share of them count
        foreach (var (t, n) in siteTags) { var share = (double)n / sameSite; if (share >= .25) Give(t, 3 + share); }
        foreach (var (t, n) in likeTags) Give(t, n > 1 ? 1.5 : 1);
        foreach (var t in allTags) if (parts.Contains(t)) Give(t, 3);
        foreach (var (re, t) in Rules) if (re.IsMatch(text)) Give(t, 2.5);
        return [.. score.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal).Take(max).Select(x => x.Key)];
    }

    private static HashSet<string> Words(string title) => [.. Split().Split(title.ToLowerInvariant()).Where(w => w.Length > 3 && !Dull.Contains(w))];
    private static Regex R(string words) => new($@"\b({words})\b", RegexOptions.Compiled);
    [GeneratedRegex(@"[^\p{L}\p{N}#+]+")]
    private static partial Regex Split();
}
