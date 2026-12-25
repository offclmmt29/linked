using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Linked.Core;

public enum TitleResult { Found, NoTitle, NotReached }

/// <summary>Gets a page's title from the web.</summary>
public sealed partial class TitleFetcher : IDisposable
{
    private const int MaxBytes = 1_500_000;
    private readonly HttpClient _http;

    static TitleFetcher() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public TitleFetcher(HttpMessageHandler? handler = null)
    {
        _http = new(handler ?? new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, ConnectTimeout = TimeSpan.FromSeconds(6), MaxAutomaticRedirections = 8 }) { Timeout = TimeSpan.FromSeconds(12) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Linked/1.0");
        _http.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml");
        _http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en,*;q=0.5");
    }

    public async Task<(TitleResult Result, string Title)> GetAsync(string url, CancellationToken ct = default)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(_http.Timeout);
            using var r = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            if (!r.IsSuccessStatusCode) return (TitleResult.NotReached, "");
            if (r.Content.Headers.ContentType?.MediaType is { } type && !type.Contains("html", StringComparison.OrdinalIgnoreCase)) return (TitleResult.NoTitle, "");
            await using var s = await r.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            using var all = new MemoryStream();
            var buffer = new byte[16384];
            int n, looked = 0;
            while (all.Length < MaxBytes && (n = await s.ReadAsync(buffer, limit.Token).ConfigureAwait(false)) > 0)
            {
                all.Write(buffer, 0, n);
                var from = Math.Max(0, looked - 16);
                looked = (int)all.Length;
                if (Encoding.Latin1.GetString(all.GetBuffer(), from, looked - from).Contains("</title", StringComparison.OrdinalIgnoreCase)) break;
            }
            var title = Parse(all.ToArray(), r.Content.Headers.ContentType?.CharSet);
            return title.Length > 0 ? (TitleResult.Found, title) : (TitleResult.NoTitle, "");
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or UriFormatException or InvalidOperationException)
        {
            ct.ThrowIfCancellationRequested();
            return (TitleResult.NotReached, "");
        }
    }

    internal static string Parse(byte[] page, string? charset)
    {
        var raw = Encoding.Latin1.GetString(page, 0, Math.Min(page.Length, 4096));
        charset ??= Charset().Match(raw) is { Success: true } m ? m.Groups[1].Value : null;
        Encoding enc;
        try { enc = Encoding.GetEncoding(charset?.Trim('"', '\'', ' ') ?? "utf-8"); }
        catch (ArgumentException) { enc = Encoding.UTF8; }
        var t = Title().Match(enc.GetString(page));
        if (!t.Success) return "";
        var title = Space().Replace(WebUtility.HtmlDecode(t.Groups[1].Value), " ").Trim();
        return title.Length > 300 ? title[..300] : title;
    }

    public void Dispose() => _http.Dispose();

    [GeneratedRegex(@"<title[^>]*>(.*?)</title", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Title();
    [GeneratedRegex(@"<meta[^>]+charset\s*=\s*[""']?([\w-]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Charset();
    [GeneratedRegex(@"\s+")]
    private static partial Regex Space();
}
