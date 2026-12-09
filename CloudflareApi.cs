using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace GogiScreenshot;

internal sealed class CloudSetupException(string key, string? step = null, int? code = null) : Exception(key)
{
    public string Key { get; } = key;
    public string? Step { get; } = step;
    public int? Code { get; } = code;
}

internal sealed class CloudflareApi(HttpClient client, string token)
{
    private static readonly Uri Origin = new("https://api.cloudflare.com/client/v4/");

    public async Task<JsonElement> SendAsync(HttpMethod method, string path, string step,
        CancellationToken cancellation, HttpContent? content = null, bool allowNotFound = false)
    {
        using var request = new HttpRequestMessage(method, new Uri(Origin, path)) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new CloudSetupException("cloud_setup_permissions", step);

        if (allowNotFound && response.StatusCode == HttpStatusCode.NotFound) return default;

        using var document = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: cancellation);
        var envelope = document?.RootElement ?? default;
        if (response.IsSuccessStatusCode && envelope.ValueKind == JsonValueKind.Object &&
            envelope.TryGetProperty("success", out var success) && success.ValueKind == JsonValueKind.True)
            return envelope.TryGetProperty("result", out var result) ? result.Clone() : default;

        int? code = null;
        if (envelope.ValueKind == JsonValueKind.Object && envelope.TryGetProperty("errors", out var errors) &&
            errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() != 0 &&
            errors[0].ValueKind == JsonValueKind.Object && errors[0].TryGetProperty("code", out var raw) &&
            raw.ValueKind == JsonValueKind.Number && raw.TryGetInt32(out var number))
            code = number;
        // A first-time Workers account may report that a subdomain has not been created.
        if (allowNotFound && step == "cloud_step_subdomain" && code == 10007) return default;
        if (code is 10000 or 9109 or 10001)
            throw new CloudSetupException("cloud_setup_permissions", step, code);
        throw new CloudSetupException("cloud_setup_api", step, code ?? (int)response.StatusCode);
    }

    public Task<JsonElement> JsonAsync(HttpMethod method, string path, object body, string step, CancellationToken cancellation) =>
        SendAsync(method, path, step, cancellation, JsonContent.Create(body, options: Sharing.Json));

    public static string? Text(JsonElement item, string key) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
