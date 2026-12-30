using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace Linked.Core;

public enum UpdateStatus { UpToDate, Available, NotSetUp, NotReached }

public sealed record UpdateCheck(UpdateStatus Status, Version? Version = null, string? Url = null, string? Sha256 = null, long Size = 0);

/// <summary>Looks for a newer installer in the GitHub releases of the app.</summary>
public sealed class Updates : IDisposable
{
    public const string Repository = "offclmmt29/linked";
    private readonly HttpClient _http;
    private readonly string _assetSuffix;

    /// <param name="assetSuffix">The end of the installer's file name. The Windows app looks for "-Setup.exe", the Mac app for its own disk image.</param>
    public Updates(HttpMessageHandler? handler = null, string assetSuffix = "-Setup.exe")
    {
        _assetSuffix = assetSuffix;
        _http = new(handler ?? new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(8) });
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Linked-App");
    }

    public async Task<UpdateCheck> CheckAsync(Version current, CancellationToken ct = default)
    {
        try
        {
            using var r = await _http.GetAsync($"https://api.github.com/repos/{Repository}/releases/latest", ct).ConfigureAwait(false);
            // a private repository answers "not found", the same as one without releases
            if (r.StatusCode == HttpStatusCode.NotFound) return new(UpdateStatus.NotSetUp);
            if (!r.IsSuccessStatusCode) return new(UpdateStatus.NotReached);
            using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            if (!Version.TryParse(doc.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v'), out var v)) return new(UpdateStatus.NotSetUp);
            if (v <= new Version(current.Major, current.Minor, Math.Max(0, current.Build))) return new(UpdateStatus.UpToDate, v);
            foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
            {
                var url = a.GetProperty("browser_download_url").GetString();
                var hash = a.TryGetProperty("digest", out var d) ? d.GetString() : null;
                // an installer is only offered when its checksum is known, so a damaged download is never run
                if (a.GetProperty("name").GetString() is { } n && n.EndsWith(_assetSuffix, StringComparison.OrdinalIgnoreCase)
                    && url is not null && url.StartsWith($"https://github.com/{Repository}/", StringComparison.OrdinalIgnoreCase) && hash is not null && hash.StartsWith("sha256:", StringComparison.Ordinal))
                    return new(UpdateStatus.Available, v, url, hash[7..], a.GetProperty("size").GetInt64());
            }
            return new(UpdateStatus.UpToDate, v);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return new(UpdateStatus.NotReached);
        }
    }

    public async Task DownloadAsync(UpdateCheck update, string path, IProgress<double> progress, CancellationToken ct)
    {
        using var r = await _http.GetAsync(update.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        r.EnsureSuccessStatusCode();
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var from = await r.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var to = File.Create(path))
        {
            var buffer = new byte[81920];
            long done = 0;
            int n;
            while ((n = await from.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                sha.AppendData(buffer, 0, n);
                await to.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                done += n;
                if (update.Size > 0) progress.Report(Math.Min(1, (double)done / update.Size));
            }
        }
        if (!Convert.ToHexString(sha.GetHashAndReset()).Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(path);
            throw new InvalidDataException("The download was damaged.");
        }
    }

    public void Dispose() => _http.Dispose();
}
