using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Linked.Core;

/// <summary>A private folder that is showing right now. The key only ever lives in memory.</summary>
public sealed record PrivateFolder(string Id, string Name, byte[] Salt, byte[] Key)
{
    public static PrivateFolder Create(string name, string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        return new(Guid.NewGuid().ToString("N"), name, salt, Vault.Key(password, salt));
    }
}

/// <summary>What the bookmarks file holds for one private folder. Its name and bookmarks can't be read without the password.</summary>
public sealed record HiddenFolder(string Id, byte[] Salt, byte[] Data);

/// <summary>Locks and unlocks private folders (AES-256-GCM, with a key made from the password by PBKDF2).</summary>
public static class Vault
{
    private const int Rounds = 600_000, NonceSize = 12, TagSize = 16;
    private sealed record Item(string Title, string Url, string[] Tags, string Notes, DateTime Added, bool NeedsTitle);
    private sealed record Content(string Name, Item[] Items);

    public static byte[] Key(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password.Normalize()), salt, Rounds, HashAlgorithmName.SHA256, 32);

    public static HiddenFolder Close(PrivateFolder f, IEnumerable<Bookmark> items)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(new Content(f.Name, [.. items.Select(b => new Item(b.Title, b.Url, [.. b.Tags], b.Notes, b.Added, b.NeedsTitle))]));
        var data = new byte[NonceSize + TagSize + plain.Length];
        var nonce = data.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(f.Key, TagSize);
        aes.Encrypt(nonce, plain, data.AsSpan(NonceSize + TagSize), data.AsSpan(NonceSize, TagSize), Encoding.UTF8.GetBytes(f.Id));
        return new(f.Id, f.Salt, data);
    }

    /// <summary>Opens a private folder, or gives null when the password is not the right one.</summary>
    public static (PrivateFolder Folder, ImmutableArray<Bookmark> Items)? Open(HiddenFolder h, string password)
    {
        if (h.Data.Length < NonceSize + TagSize) return null;
        var key = Key(password, h.Salt);
        var plain = new byte[h.Data.Length - NonceSize - TagSize];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(h.Data.AsSpan(0, NonceSize), h.Data.AsSpan(NonceSize + TagSize), h.Data.AsSpan(NonceSize, TagSize), plain, Encoding.UTF8.GetBytes(h.Id));
        }
        catch (AuthenticationTagMismatchException) { return null; }
        var c = JsonSerializer.Deserialize<Content>(plain)!;
        return (new(h.Id, c.Name, h.Salt, key), [.. c.Items.Select(i => new Bookmark { Title = i.Title, Url = i.Url, Folder = c.Name, Tags = [.. i.Tags], Notes = i.Notes, Added = i.Added, NeedsTitle = i.NeedsTitle })]);
    }
}
