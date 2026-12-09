using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GogiScreenshot;

internal sealed class ShareException(string key, int status) : Exception(key)
{
    public string Key { get; } = key;
    public int Status { get; } = status;
}

internal sealed record SharedImage(string Id, string Link, long? ExpiresAt, long CreatedAt, bool Confirmed,
    string? WorkerOrigin = null, string? ShortLink = null);
internal sealed record ShareResponse(string Path, long? ExpiresAt);
internal sealed record ShareUploadResult(string Link, long? ExpiresAt, bool CanShorten, bool CodeLinks);

internal static partial class Sharing
{
    private const int MaxBytes = 20 * 1024 * 1024;
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(45)
    };
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static string AppData { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Gogi Screenshot");

    public static async Task<ShareUploadResult> UploadAsync(Stream? content, string hours, string key)
    {
        if (content is null || !IsShareKey(key) || hours is not ("1" or "6" or "24" or "72" or "never"))
            throw new ShareException("share_unavailable", 400);

        var (origin, token, viewer, codeLinks) = await ShareConnection.RequireAsync();
        var bytes = await ReadEncryptedImageAsync(content);
        var id = codeLinks ? CodeShareId(ShareCode(key)) : ShortShareId(key);
        var link = new UriBuilder(origin) { Path = "/s/" + id, Fragment = "key=" + key }.Uri.AbsoluteUri;
        var created = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long? expectedExpiry = hours == "never" ? null : created + int.Parse(hours) * 3600;
        var item = new SharedImage(id, link, expectedExpiry, created, Confirmed: false);

        // Save the management link first so an interrupted permanent upload can still be revoked.
        ShareHistory.Add(item);

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(origin, $"/api/shares?hours={hours}&id={id}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Content = new ByteArrayContent(bytes);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        using var response = await Http.SendAsync(request);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest
            or HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.Gone)
        {
            ShareHistory.Remove(id);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                throw new ShareException("share_unconfigured", 503);
        }
        if (response.StatusCode != HttpStatusCode.Created)
            throw new ShareException("share_unavailable", 503);

        var result = await response.Content.ReadFromJsonAsync<ShareResponse>(Json);
        if (result?.Path != "/s/" + id ||
            (result.ExpiresAt is null) != (expectedExpiry is null) ||
            result.ExpiresAt <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            throw new ShareException("share_unavailable", 503);

        var confirmed = item with { ExpiresAt = result.ExpiresAt, Confirmed = true };
        if (!ShareHistory.Confirm(confirmed))
            throw new ShareException("share_unavailable", 503);
        return new ShareUploadResult(confirmed.Link, confirmed.ExpiresAt, viewer is not null, codeLinks);
    }

    public static async Task<string> ShortenAsync(string link)
    {
        if (!TryReadShareLink(link, out var url, out var id) || !url.Fragment.StartsWith("#key=", StringComparison.Ordinal))
            throw new ShareException("share_invalid_link", 400);
        var key = url.Fragment[5..];
        var code = ShareCode(key);
        var codeLink = id == CodeShareId(code);
        if (!codeLink && id != ShortShareId(key))
            throw new ShareException("share_invalid_link", 400);
        if (!ShareHistory.CanCopy(link))
            throw new ShareException("share_closed_link", 409);

        var (origin, token, viewer, _) = await ShareConnection.RequireAsync();
        var worker = ShareConnection.Authority(origin)!;
        if (ShareConnection.Authority(url) != worker)
            throw new ShareException("share_invalid_link", 400);
        if (viewer is null)
            throw new ShareException("share_viewer_unavailable", 503);
        var offersCodes = await ShareConnection.CheckViewerAsync(origin, viewer);
        if (codeLink)
        {
            if (!offersCodes) throw new ShareException("share_viewer_unavailable", 503);
            await PublishShortCodeAsync(origin, token, code, key);
        }
        var shortened = new UriBuilder(viewer) { Path = codeLink ? "/" + code : "/s", Fragment = codeLink ? "" : key }.Uri.AbsoluteUri;
        if (!ShareHistory.SetShortLink(id, link, shortened, worker))
            throw new ShareException("share_closed_link", 409);
        return shortened;
    }

    private static async Task PublishShortCodeAsync(Uri origin, string token, string code, string key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, new Uri(origin, "/api/short-links/" + code));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Add("X-Gogi-Share-Key", key);
        using var response = await Http.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new ShareException("share_unconfigured", 503);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            throw new ShareException("share_closed_link", 409);
        if (response.StatusCode != HttpStatusCode.NoContent)
            throw new ShareException("share_shorten_failed", 503);
    }

    public static async Task RevokeAsync(string link)
    {
        if (!TryReadShareLink(link.Trim(), out var url, out var id))
            throw new ShareException("share_invalid_link", 400);
        var (origin, token, viewer, _) = await ShareConnection.RequireAsync();
        var authority = ShareConnection.Authority(url);
        var worker = ShareConnection.Authority(origin);
        var allowed = IsShortViewerLink(url)
            ? authority == ShareConnection.Authority(viewer) || ShareHistory.Find(link.Trim(), id)?.WorkerOrigin == worker
            : authority == worker;
        if (!allowed)
            throw new ShareException("share_invalid_link", 400);

        using var request = new HttpRequestMessage(HttpMethod.Delete, new Uri(origin, "/api/shares/" + id));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await Http.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new ShareException("share_unconfigured", 503);
        if (response.StatusCode != HttpStatusCode.NoContent)
            throw new ShareException("share_revoke_failed", 503);
        ShareHistory.Remove(id);
    }

    public static bool TryReadShareLink(string link, out Uri url, out string id)
    {
        id = "";
        url = null!;
        if (!Uri.TryCreate(link, UriKind.Absolute, out var candidate) || candidate.Scheme != Uri.UriSchemeHttps ||
            !candidate.IsDefaultPort || candidate.UserInfo != "" || candidate.Query != "")
            return false;
        if (CodePath().IsMatch(candidate.AbsolutePath) && candidate.Fragment == "")
        {
            id = CodeShareId(candidate.AbsolutePath[1..]);
        }
        else if (candidate.AbsolutePath == "/s" && candidate.Fragment.Length == 44 && IsShareKey(candidate.Fragment[1..]))
        {
            id = ShortShareId(candidate.Fragment[1..]);
        }
        else
        {
            if (!SharePath().IsMatch(candidate.AbsolutePath) ||
                (candidate.Fragment != "" && (!candidate.Fragment.StartsWith("#key=", StringComparison.Ordinal) ||
                    !IsShareKey(candidate.Fragment[5..]))))
                return false;
            id = candidate.AbsolutePath[3..];
        }
        url = candidate;
        return true;
    }

    public static bool IsShortViewerLink(Uri url) => url.AbsolutePath == "/s" || CodePath().IsMatch(url.AbsolutePath);

    private static string ShareCode(string key)
    {
        var hash = SHA256.HashData(Encoding.ASCII.GetBytes("gogi-screenshot:code:v2:" + key));
        return Convert.ToBase64String(hash, 0, 9).Replace('+', '-').Replace('/', '_');
    }

    private static string CodeShareId(string code) => HashId("gogi-screenshot:code-id:v2:" + code);

    private static string ShortShareId(string key)
    {
        // The viewer can derive the object ID locally without sending the decryption key in a request.
        return HashId("gogi-screenshot:v1:" + key);
    }

    private static string HashId(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(value)).AsSpan(0, 24)).ToLowerInvariant();

    public static bool IsShareKey(string key) => KeyPattern().IsMatch(key);

    private static async Task<byte[]> ReadEncryptedImageAsync(Stream input)
    {
        using var buffer = new MemoryStream();
        var block = new byte[64 * 1024];
        while (true)
        {
            int read = await input.ReadAsync(block);
            if (read == 0) break;
            if (buffer.Length + read > MaxBytes) throw new ShareException("share_too_large", 413);
            buffer.Write(block.AsSpan(0, read));
        }
        return buffer.ToArray();
    }

    [GeneratedRegex("\\A/s/[a-f0-9]{48}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex SharePath();

    [GeneratedRegex("\\A/[A-Za-z0-9_-]{12}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex CodePath();

    [GeneratedRegex("\\A[A-Za-z0-9_-]{43}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();
}
