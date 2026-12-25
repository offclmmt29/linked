using System.Text.Encodings.Web;
using System.Text.Json;

namespace Linked.Core;

public static class JsonExport
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Write(IEnumerable<Bookmark> items) => JsonSerializer.Serialize(new
    {
        App = "Linked", Exported = DateTime.UtcNow,
        Bookmarks = items.OrderBy(b => b.Folder).ThenBy(b => b.Title).Select(b => new { b.Title, b.Url, b.Folder, b.Tags, b.Notes, b.Added }),
    }, Options);
}
