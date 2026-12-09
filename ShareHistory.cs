using System.Security.Cryptography;
using System.Text.Json;

namespace GogiScreenshot;

internal static class ShareHistory
{
    private static readonly string Folder = Path.Combine(Sharing.AppData, "shares");

    public static void Add(SharedImage item) => Locked(() =>
    {
        Directory.CreateDirectory(Folder);
        Write(item, overwrite: false);
        return true;
    });

    public static bool Confirm(SharedImage item) => Locked(() =>
    {
        if (!File.Exists(ItemPath(item.Id))) return false;
        Write(item, overwrite: true);
        return true;
    });

    public static void Remove(string id) => Locked(() =>
    {
        if (Directory.Exists(Folder)) File.Delete(ItemPath(id));
        return true;
    });

    public static SharedImage[] List() => Locked(() =>
    {
        if (!Directory.Exists(Folder)) return [];
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return Directory.EnumerateFiles(Folder, "*.share")
            .Select(Read)
            .OfType<SharedImage>()
            .Where(item => item.ExpiresAt is null || item.ExpiresAt > now)
            .OrderByDescending(item => item.CreatedAt)
            .ToArray();
    });

    public static bool CanCopy(string link)
    {
        if (!Sharing.TryReadShareLink(link, out _, out var id)) return false;
        return CanUse(Find(link, id));
    }

    public static SharedImage? Find(string link, string id) => Locked(() =>
    {
        var saved = Read(ItemPath(id));
        return saved?.Link == link || saved?.ShortLink == link ? saved : null;
    });

    public static bool SetShortLink(string id, string link, string shortLink, string workerOrigin) => Locked(() =>
    {
        var saved = Read(ItemPath(id));
        if (saved is null || saved.Link != link || !CanUse(saved)) return false;
        if (saved.ShortLink != shortLink)
            Write(saved with { ShortLink = shortLink, WorkerOrigin = workerOrigin }, overwrite: true);
        return true;
    });

    private static bool CanUse(SharedImage? item) => item is { Confirmed: true } &&
        (item.ExpiresAt is null || item.ExpiresAt > DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    private static string ItemPath(string id) => Path.Combine(Folder, id + ".share");

    private static SharedImage? Read(string file)
    {
        byte[]? plaintext = null;
        try
        {
            plaintext = ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
            var item = JsonSerializer.Deserialize<SharedImage>(plaintext, Sharing.Json);
            if (item is null || !Sharing.TryReadShareLink(item.Link, out var url, out var id) ||
                id != item.Id || id != Path.GetFileNameWithoutExtension(file) || url.Fragment == "")
                return null;
            if (item.ShortLink is not null && (!Sharing.TryReadShareLink(item.ShortLink, out var shortUrl, out var shortId) ||
                !Sharing.IsShortViewerLink(shortUrl) || shortId != id))
                return item with { ShortLink = null };
            return item;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            CryptographicException or JsonException or ArgumentException)
        {
            return null;
        }
        finally
        {
            if (plaintext is not null) CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static void Write(SharedImage item, bool overwrite)
    {
        var path = ItemPath(item.Id);
        var temp = path + ".tmp";
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(item, Sharing.Json);
        try
        {
            File.WriteAllBytes(temp, ProtectedData.Protect(plaintext, null, DataProtectionScope.CurrentUser));
            File.Move(temp, path, overwrite);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            File.Delete(temp);
        }
    }

    private static T Locked<T>(Func<T> action)
    {
        using var mutex = new Mutex(false, @"Local\GogiScreenshotShareHistory");
        try { mutex.WaitOne(); }
        catch (AbandonedMutexException) { }
        try { return action(); }
        finally { mutex.ReleaseMutex(); }
    }
}
