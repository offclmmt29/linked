using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Linked.Core;

public sealed record ImportFile(IReadOnlyList<Bookmark> Bookmarks, int Folders, int NotWebLinks);

/// <summary>Reads and writes the bookmarks HTML format shared by Chrome, Edge, Firefox and others.</summary>
public static partial class HtmlBookmarks
{
    /// <summary>Returns null when the text is not a bookmarks export.</summary>
    public static ImportFile? Read(string html)
    {
        List<Bookmark> found = [];
        HashSet<string> folders = new(StringComparer.OrdinalIgnoreCase);
        Stack<string?> inside = [];
        string? next = null;
        var skipped = 0;
        var isExport = html.Contains("NETSCAPE-Bookmark-file", StringComparison.OrdinalIgnoreCase);

        foreach (Match m in Token().Matches(html))
        {
            if (m.Groups["h"].Success) next = Text(m.Groups["h"].Value);
            else if (m.Groups["open"].Success) { inside.Push(next); next = null; }
            else if (m.Groups["close"].Success) { inside.TryPop(out _); next = null; }
            else if (m.Groups["note"].Success) { if (found.Count > 0 && Text(m.Groups["note"].Value) is { Length: > 0 } n) found[^1] = found[^1] with { Notes = n }; }
            else
            {
                isExport |= m.Groups["dt"].Success;
                var attrs = m.Groups["attrs"].Value;
                if (Links.Normalize(WebUtility.HtmlDecode(Attr(attrs, "HREF"))) is not { } url) { skipped++; continue; }
                var folder = inside.FirstOrDefault(f => !string.IsNullOrWhiteSpace(f)) ?? Library.ImportFolder;
                folders.Add(folder);
                var title = Text(m.Groups["a"].Value);
                found.Add(new Bookmark
                {
                    Title = title.Length > 0 ? title : Links.Host(url), Url = url, Folder = folder,
                    Tags = Library.ParseTags(WebUtility.HtmlDecode(Attr(attrs, "TAGS"))), Added = Date(Attr(attrs, "ADD_DATE")),
                });
            }
        }
        return isExport && (found.Count > 0 || skipped > 0) ? new(found, folders.Count, skipped) : null;
    }

    public static string Write(IEnumerable<Bookmark> items)
    {
        var s = new StringBuilder("""
            <!DOCTYPE NETSCAPE-Bookmark-file-1>
            <META HTTP-EQUIV="Content-Type" CONTENT="text/html; charset=UTF-8">
            <TITLE>Bookmarks</TITLE>
            <H1>Bookmarks</H1>
            <DL><p>

            """);
        foreach (var g in items.GroupBy(b => b.Folder).OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            s.Append("    <DT><H3>").Append(E(g.Key)).Append("</H3>\n    <DL><p>\n");
            foreach (var b in g.OrderBy(b => b.Title, StringComparer.CurrentCultureIgnoreCase))
            {
                s.Append("        <DT><A HREF=\"").Append(E(b.Url)).Append("\" ADD_DATE=\"").Append(new DateTimeOffset(b.Added.ToUniversalTime()).ToUnixTimeSeconds()).Append('"');
                if (!b.Tags.IsEmpty) s.Append(" TAGS=\"").Append(E(string.Join(",", b.Tags))).Append('"');
                s.Append('>').Append(E(b.Title)).Append("</A>\n");
                if (b.Notes.Length > 0) s.Append("        <DD>").Append(E(b.Notes)).Append('\n');
            }
            s.Append("    </DL><p>\n");
        }
        return s.Append("</DL><p>\n").ToString();
    }

    private static string E(string t) => WebUtility.HtmlEncode(t);
    private static string Text(string html) => WebUtility.HtmlDecode(Tags().Replace(html, "")).Trim();
    private static string Attr(string attrs, string name)
    {
        var m = Regex.Match(attrs, $@"(?:^|\s){name}\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value : "";
    }
    private static DateTime Date(string seconds) =>
        long.TryParse(seconds, out var s) && s is > 0 and < 32503680000 ? DateTimeOffset.FromUnixTimeSeconds(s).UtcDateTime : DateTime.UtcNow;

    [GeneratedRegex(@"<H3[^>]*>(?<h>.*?)</H3>|(?<open><DL\b[^>]*>)|(?<close></DL\s*>)|(?<dt><DT>\s*)?<A\s+(?<attrs>[^>]*?)>(?<a>.*?)</A>|<DD>(?<note>[^<]*)", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Token();
    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();
}
