using System.Text.RegularExpressions;

namespace Linked.Core;

/// <summary>Rules for reading and comparing web addresses.</summary>
public static partial class Links
{
    /// <summary>Turns typed text into a full web address, or null when it is not one.
    /// Only http and https are accepted, so a saved link can never start a program.</summary>
    public static string? Normalize(string? text)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text) || text.Any(char.IsWhiteSpace)) return null;
        if (!text.Contains("://", StringComparison.Ordinal))
        {
            // "mailto:x" and "javascript:x" are not web addresses, but "localhost:3000" is
            if (SchemeOnly().IsMatch(text)) return null;
            text = "https://" + text;
        }
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
        if (uri.HostNameType == UriHostNameType.Unknown || uri.Host.Length == 0) return null;
        if (uri.HostNameType == UriHostNameType.Dns && !uri.Host.Contains('.') && !uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            && !text.Contains("://" + uri.Host + ":", StringComparison.OrdinalIgnoreCase)) return null;
        return text;
    }

    /// <summary>Two addresses with the same key count as the same link.</summary>
    public static string Key(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return url.Trim();
        var port = u.IsDefaultPort ? "" : ":" + u.Port;
        return u.Host.ToLowerInvariant() + port + u.PathAndQuery.TrimEnd('/') + u.Fragment;
    }

    public static string Host(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return "";
        var h = u.Host.ToLowerInvariant();
        return h.StartsWith("www.", StringComparison.Ordinal) ? h[4..] : h;
    }

    /// <summary>The address as shown in lists, without "https://www.".</summary>
    public static string Display(string url) => Prefix().Replace(url, "").TrimEnd('/');

    [GeneratedRegex(@"^(mailto|javascript|data|file|about|chrome|edge|tel|ftp|place|view-source):", RegexOptions.IgnoreCase)]
    private static partial Regex SchemeOnly();
    [GeneratedRegex(@"^https?://(www\.)?", RegexOptions.IgnoreCase)]
    private static partial Regex Prefix();
}

public enum LinkStatus { New, AlreadySaved, Repeated, NotALink }

public sealed record PastedLink(string Text, string? Url, LinkStatus Status);

/// <summary>Reads a pasted list with one link per line.</summary>
public static partial class PastedLinks
{
    public static IReadOnlyList<string> Split(string text) =>
        [.. text.Split('\n')
            .SelectMany(l => Web().Count(l) > 1 ? l.Split([' ', '\t', ',', ';', '\r'], StringSplitOptions.RemoveEmptyEntries) : [l])
            .Select(l => l.Trim()).Where(l => l.Length > 0)];

    public static IReadOnlyList<PastedLink> Read(string text, Library library)
    {
        var seen = new HashSet<string>();
        return [.. Split(text).Select(line =>
        {
            var url = Links.Normalize(line);
            if (url is null) return new PastedLink(line, null, LinkStatus.NotALink);
            if (!seen.Add(Links.Key(url))) return new PastedLink(line, url, LinkStatus.Repeated);
            return new PastedLink(line, url, library.FindByUrl(url) is null ? LinkStatus.New : LinkStatus.AlreadySaved);
        })];
    }

    [GeneratedRegex("https?://", RegexOptions.IgnoreCase)]
    private static partial Regex Web();
}
