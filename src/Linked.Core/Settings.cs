using System.Text.Json;
using System.Text.Json.Serialization;

namespace Linked.Core;

/// <summary>Turned-down tags by site. Compares by what it holds, so unchanged settings still count as equal.</summary>
public sealed class RejectedMap : Dictionary<string, string[]>
{
    public RejectedMap() { }
    public RejectedMap(IDictionary<string, string[]> from) : base(from) { }
    public override bool Equals(object? o) => o is RejectedMap m && m.Count == Count && this.All(x => m.TryGetValue(x.Key, out var v) && v.SequenceEqual(x.Value));
    public override int GetHashCode() => Count;
}

public enum BackupFrequency { Daily, Weekly, OnClose }
public enum OpenWith { SystemDefault, Edge, Chrome, Firefox, Brave }

public sealed record Settings
{
    public bool AutoFetchTitles { get; init; } = true;
    public bool SuggestTags { get; init; } = true;
    public int MaxSuggestedTags { get; init; } = 5;
    public int MaxNewTags { get; init; } = 2;
    /// <summary>Tags the person turned down, by site, so they are not suggested there again.</summary>
    public RejectedMap RejectedTags { get; init; } = [];
    public bool ConfirmDelete { get; init; } = true;
    public bool QuickAdd { get; init; } = true;
    public string QuickAddKeys { get; init; } = "Ctrl + Alt + B";
    public OpenWith OpenWith { get; init; }
    public string? BackupFolder { get; init; }
    public bool AutoBackup { get; init; } = true;
    public BackupFrequency Frequency { get; init; }
    public int KeepBackups { get; init; } = 10;
    public DateTime? LastUpdateCheck { get; init; }
    /// <summary>Width of the name column, or null to fit the window.</summary>
    public double? NameWidth { get; init; }
    public double Width { get; init; } = 1100;
    public double Height { get; init; } = 700;

    [JsonIgnore]
    public TagLimits TagLimits => new TagLimits(MaxSuggestedTags, MaxNewTags).Clamped();

    public IReadOnlySet<string> RejectedFor(string host) => RejectedTags.TryGetValue(host, out var t) ? t.ToHashSet() : new HashSet<string>();

    public Settings WithRejected(string host, string tag)
    {
        var old = RejectedTags.TryGetValue(host, out var t) ? t : Array.Empty<string>();
        if (old.Contains(tag)) return this;
        return this with { RejectedTags = new RejectedMap(RejectedTags) { [host] = [.. old, tag] } };
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    /// <summary>Reads settings, or gives the defaults when the file is missing or damaged.</summary>
    public static Settings Load(string path)
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Json) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
        File.Move(temp, path, true);
    }
}
