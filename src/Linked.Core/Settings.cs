using System.Text.Json;
using System.Text.Json.Serialization;

namespace Linked.Core;

public enum BackupFrequency { Daily, Weekly, OnClose }
public enum OpenWith { SystemDefault, Edge, Chrome, Firefox, Brave }

public sealed record Settings
{
    public bool AutoFetchTitles { get; init; } = true;
    public bool SuggestTags { get; init; } = true;
    public bool ConfirmDelete { get; init; } = true;
    public bool QuickAdd { get; init; } = true;
    public string QuickAddKeys { get; init; } = "Ctrl + Alt + B";
    public OpenWith OpenWith { get; init; }
    public string? BackupFolder { get; init; }
    public bool AutoBackup { get; init; } = true;
    public BackupFrequency Frequency { get; init; }
    public int KeepBackups { get; init; } = 10;
    public DateTime? LastUpdateCheck { get; init; }
    public double Width { get; init; } = 1100;
    public double Height { get; init; } = 700;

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
