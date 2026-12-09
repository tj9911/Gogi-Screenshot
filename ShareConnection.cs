using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GogiScreenshot;

internal sealed record ShareSettings(string Endpoint, string ProtectedUploadToken, string? Viewer = null,
    bool CodeLinks = false);
internal sealed record ShareConfiguration(string? Endpoint, string? Viewer);
internal sealed record ShareSetupRequest(string? Endpoint, string? Token, string? Viewer);
internal sealed record ShareConnectionReply(string Service, bool Authenticated, bool ShortLinks);
internal sealed record ShareViewerReply(string Service, string OriginHash);

internal static class ShareConnection
{
    private const string Protocol = "gogi-screenshot-share/1";
    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    });
    private static string PathOnDisk => Path.Combine(Sharing.AppData, "share-settings.json");

    public static async Task<ShareConfiguration> ConfigurationAsync()
    {
        var saved = await ReadAsync();
        return new ShareConfiguration(Authority(saved?.Origin), Authority(saved?.Viewer));
    }

    public static async Task<(Uri Origin, string Token, Uri? Viewer, bool CodeLinks)> RequireAsync() =>
        await ReadAsync() ?? throw new ShareException("share_unconfigured", 503);

    public static async Task<ShareConfiguration> CheckAsync(ShareSetupRequest? input, bool save)
    {
        if (!TryOrigin(input?.Endpoint?.Trim(), out var origin))
            throw new ShareException("share_settings_invalid_url", 400);
        Uri? viewer = null;
        var viewerInput = input?.Viewer?.Trim();
        if (!string.IsNullOrEmpty(viewerInput) && (!TryOrigin(viewerInput, out viewer) || viewer == origin))
            throw new ShareException("share_settings_viewer_invalid", 400);

        var saved = await ReadAsync();
        var sameOrigin = saved?.Origin == origin;
        var token = input?.Token?.Trim();
        if (string.IsNullOrEmpty(token) && sameOrigin)
            token = saved!.Value.Token;
        if (token is null || !Sharing.IsShareKey(token))
            throw new ShareException("share_settings_invalid_token", 400);

        // Identify the service before transmitting the upload credential.
        var codeLinks = viewer is not null && await CheckViewerAsync(origin, viewer);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        await CheckRequestAsync(origin, null, timeout.Token);
        var connection = await CheckRequestAsync(origin, token, timeout.Token);
        if (codeLinks && !connection.ShortLinks)
            throw new ShareException("share_viewer_unavailable", 503);

        if (save && (!sameOrigin || saved!.Value.Token != token || saved.Value.Viewer != viewer || saved.Value.CodeLinks != codeLinks))
            await WriteAsync(origin, token, viewer, codeLinks);
        return new ShareConfiguration(Authority(origin), Authority(viewer));
    }

    public static async Task<bool> CheckViewerAsync(Uri origin, Uri viewer)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(viewer, "/api/viewer"));
            request.Headers.CacheControl = new CacheControlHeaderValue { NoStore = true };
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType == "application/json")
            {
                using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
                var bytes = new byte[1025];
                var count = await stream.ReadAtLeastAsync(bytes.AsMemory(), bytes.Length, false, timeout.Token);
                if (count < bytes.Length)
                {
                    var info = JsonSerializer.Deserialize<ShareViewerReply>(bytes.AsSpan(0, count), Sharing.Json);
                    var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Authority(origin)!)));
                    if (info?.Service is ("gogi-screenshot-viewer/1" or "gogi-screenshot-viewer/2") &&
                        string.Equals(info.OriginHash, hash, StringComparison.OrdinalIgnoreCase))
                        return info.Service == "gogi-screenshot-viewer/2";
                }
            }
        }
        catch (Exception error) when (error is HttpRequestException or IOException or OperationCanceledException or JsonException) { }
        throw new ShareException("share_viewer_unavailable", 503);
    }

    private static async Task<ShareConnectionReply> CheckRequestAsync(Uri origin, string? token, CancellationToken cancellation)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(origin, "/api/connection"));
        request.Headers.CacheControl = new CacheControlHeaderValue { NoStore = true };
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
        if (response.StatusCode == HttpStatusCode.Unauthorized && token is not null)
            throw new ShareException("share_settings_token_rejected", 401);
        if (response.StatusCode is HttpStatusCode.ServiceUnavailable or HttpStatusCode.TooManyRequests)
            throw new ShareException("share_settings_connection_failed", 503);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType != "application/json")
            throw new ShareException("share_settings_worker_mismatch", 400);

        using var stream = await response.Content.ReadAsStreamAsync(cancellation);
        var bytes = new byte[2049];
        var count = await stream.ReadAtLeastAsync(bytes.AsMemory(), bytes.Length, false, cancellation);
        if (count == bytes.Length)
            throw new ShareException("share_settings_worker_mismatch", 400);
        ShareConnectionReply? info;
        try { info = JsonSerializer.Deserialize<ShareConnectionReply>(bytes.AsSpan(0, count), Sharing.Json); }
        catch (JsonException) { throw new ShareException("share_settings_worker_mismatch", 400); }
        if (info?.Service != Protocol || info.Authenticated != (token is not null))
            throw new ShareException("share_settings_worker_mismatch", 400);
        return info;
    }

    private static async Task<(Uri Origin, string Token, Uri? Viewer, bool CodeLinks)?> ReadAsync()
    {
        try
        {
            var settings = JsonSerializer.Deserialize<ShareSettings>(await File.ReadAllTextAsync(PathOnDisk), Sharing.Json);
            if (settings is not null && TryOrigin(settings.Endpoint, out var origin))
            {
                var secret = ProtectedData.Unprotect(Convert.FromHexString(settings.ProtectedUploadToken), null,
                    DataProtectionScope.CurrentUser);
                try
                {
                    var token = Encoding.Unicode.GetString(secret);
                    if (Sharing.IsShareKey(token))
                    {
                        var viewer = TryOrigin(settings.Viewer, out var configured) && configured != origin ? configured : null;
                        return (origin, token, viewer, viewer is not null && settings.CodeLinks);
                    }
                }
                finally { CryptographicOperations.ZeroMemory(secret); }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or
            CryptographicException or FormatException or ArgumentException)
        {
            // Missing or unusable settings leave local capture and export available.
        }
        return null;
    }

    private static async Task WriteAsync(Uri origin, string token, Uri? viewer, bool codeLinks)
    {
        var bytes = Encoding.Unicode.GetBytes(token);
        var temp = PathOnDisk + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Sharing.AppData);
            var protectedToken = Convert.ToHexString(ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
            var settings = new ShareSettings(Authority(origin)!, protectedToken, Authority(viewer), codeLinks);
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(settings, Sharing.Json));
            File.Move(temp, PathOnDisk, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        {
            throw new ShareException("share_settings_write_failed", 503);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            try { File.Delete(temp); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    internal static string? Authority(Uri? origin) => origin?.GetLeftPart(UriPartial.Authority);

    private static bool TryOrigin(string? endpoint, out Uri origin)
    {
        origin = null!;
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var candidate) ||
            candidate.Scheme != Uri.UriSchemeHttps || !candidate.IsDefaultPort ||
            candidate.AbsolutePath != "/" || candidate.UserInfo != "" ||
            candidate.Query != "" || candidate.Fragment != "")
            return false;
        origin = candidate;
        return true;
    }
}
