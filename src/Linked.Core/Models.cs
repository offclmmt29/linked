using System.Collections.Immutable;

namespace Linked.Core;

/// <summary>One saved link. Immutable, so earlier states can be kept for undo.</summary>
public sealed record Bookmark
{
    public long Id { get; init; }
    public required string Title { get; init; }
    public required string Url { get; init; }
    public required string Folder { get; init; }
    public ImmutableArray<string> Tags { get; init; } = [];
    public string Notes { get; init; } = "";
    public DateTime Added { get; init; } = DateTime.UtcNow;

    /// <summary>True when the title is only a stand-in because the page could not be reached yet.</summary>
    public bool NeedsTitle { get; init; }
}

/// <summary>Everything in the library at one moment.</summary>
public sealed record LibraryState(ImmutableDictionary<long, Bookmark> Bookmarks, ImmutableList<string> Folders)
{
    /// <summary>Private folders that are showing. Hidden ones are not in here at all.</summary>
    public ImmutableList<PrivateFolder> Open { get; init; } = [];

    public bool IsPrivate(string folder) => Open.Any(p => p.Name == folder);

    public static LibraryState Empty { get; } = new(ImmutableDictionary<long, Bookmark>.Empty, []);
}
