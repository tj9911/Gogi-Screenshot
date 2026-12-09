using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GogiScreenshot;

internal sealed record CloudSetupRequest(string? ApiToken, string? AccountId, string? Project);
internal sealed record CloudAccount(string Id, string Name);

internal sealed partial class CloudProvisioner(
    HttpClient client, string appData, Func<ShareSetupRequest, Task<ShareConfiguration>> saveVerified)
{
    private const string Branch = "main";
    private const string CompatibilityDate = "2026-12-01";
    private const string AccountStep = "cloud_step_account";
    private const string SubdomainStep = "cloud_step_subdomain";
    private const string StorageStep = "cloud_step_storage";
    private const string WorkerStep = "cloud_step_worker";
    private const string PagesStep = "cloud_step_pages";
    private const string ReadyStep = "cloud_step_verify";

    private sealed record SetupState(string Tag, string UploadToken,
        string? Namespace = null, string? Database = null, bool WorkerReady = false, string? Deployment = null);

    public async Task<CloudAccount[]> AccountsAsync(CloudSetupRequest? input, CancellationToken cancellation)
    {
        var api = Connect(input);
        var accounts = new List<CloudAccount>();
        // The token's account permissions limit this list. Display the accounts for the user to select.
        for (int page = 1; page <= 20; page++)
        {
            var result = await api.SendAsync(HttpMethod.Get, $"accounts?per_page=50&page={page}", AccountStep, cancellation);
            if (result.ValueKind != JsonValueKind.Array) throw new CloudSetupException("cloud_setup_api", AccountStep);
            foreach (var entry in result.EnumerateArray())
            {
                var id = CloudflareApi.Text(entry, "id");
                if (id is null || !AccountIdPattern().IsMatch(id)) continue;
                accounts.Add(new CloudAccount(id, CloudflareApi.Text(entry, "name") ?? id));
            }
            if (result.GetArrayLength() < 50) break;
        }
        if (accounts.Count == 0) throw new CloudSetupException("cloud_setup_no_accounts");
        return accounts.DistinctBy(account => account.Id).ToArray();
    }

    public async Task<ShareConfiguration> ProvisionAsync(CloudSetupRequest? input, Action<string> progress,
        CancellationToken cancellation)
    {
        var account = input?.AccountId?.Trim();
        var project = input?.Project?.Trim().ToLowerInvariant();
        if (account is null || !AccountIdPattern().IsMatch(account))
            throw new CloudSetupException("cloud_setup_account_invalid");
        if (project is null || !ProjectPattern().IsMatch(project))
            throw new CloudSetupException("cloud_setup_project_invalid");
        var api = Connect(input);
        var step = AccountStep;
        try
        {
            progress(step);
            var listed = await api.SendAsync(HttpMethod.Get, "accounts/" + account, step, cancellation);
            if (CloudflareApi.Text(listed, "id") != account) throw new CloudSetupException("cloud_setup_account_invalid");

            var folder = Path.Combine(appData, "cloud-setup");
            Directory.CreateDirectory(folder);
            var filename = Path.Combine(folder, account + "-" + project);
            using var setupLock = LockAccount(Path.Combine(folder, account + ".lock"));
            var accountPath = "accounts/" + account;
            var projectPath = accountPath + "/pages/projects/" + project;

            step = PagesStep;
            progress(step);
            var existingProject = await api.SendAsync(HttpMethod.Get, projectPath, step, cancellation, allowNotFound: true);
            var state = ReadState(filename);
            if (existingProject.ValueKind != JsonValueKind.Undefined && (state is null || !MatchesProject(existingProject, state.Tag)))
                throw new CloudSetupException("cloud_setup_name_used", step);
            if (state is null)
            {
                state = new SetupState(RandomHex(6), Base64Url(RandomNumberGenerator.GetBytes(32)));
                WriteState(filename, state);
            }

            var worker = "gogi-" + state.Tag;
            step = SubdomainStep;
            progress(step);
            var workerSubdomain = await GetSubdomainAsync(api, accountPath, worker, cancellation);
            var workerOrigin = "https://" + worker + "." + workerSubdomain + ".workers.dev";

            if (!state.WorkerReady)
            {
                step = StorageStep;
                progress(step);
                var kv = state.Namespace ?? await GetNamespaceAsync(api, accountPath, worker + "-shares", cancellation);
                state = state with { Namespace = kv };
                WriteState(filename, state);
                var database = state.Database ?? await GetDatabaseAsync(api, accountPath, worker + "-revocations", cancellation);
                state = state with { Database = database };
                WriteState(filename, state);
                var query = await api.JsonAsync(HttpMethod.Post, $"{accountPath}/d1/database/{database}/query",
                    new { sql = Resource("revocations.sql") }, step, cancellation);
                if (query.ValueKind != JsonValueKind.Array || query.GetArrayLength() != 1 ||
                    !query[0].TryGetProperty("success", out var queried) || queried.ValueKind != JsonValueKind.True)
                    throw new CloudSetupException("cloud_setup_api", step);

                step = WorkerStep;
                progress(step);
                var scriptPath = $"{accountPath}/workers/scripts/{worker}";
                using var workerUpload = WorkerUpload(kv, database, state.UploadToken);
                await api.SendAsync(HttpMethod.Put, scriptPath, step, cancellation, workerUpload);
                await api.JsonAsync(HttpMethod.Post, scriptPath + "/subdomain",
                    new { enabled = true, previews_enabled = false }, step, cancellation);
                state = state with { WorkerReady = true };
                WriteState(filename, state);
            }

            step = PagesStep;
            progress(step);
            if (existingProject.ValueKind == JsonValueKind.Undefined)
            {
                existingProject = await CreatePagesProjectAsync(api, accountPath, project, state.Tag, cancellation);
                state = state with { Deployment = null };
                WriteState(filename, state);
            }
            var pagesHost = CloudflareApi.Text(existingProject, "subdomain");
            if (pagesHost is null || !PagesHostPattern().IsMatch(pagesHost))
                throw new CloudSetupException("cloud_setup_api", step);
            var deployments = projectPath + "/deployments";
            var deployment = state.Deployment is null
                ? default
                : await api.SendAsync(HttpMethod.Get, deployments + "/" + state.Deployment, step, cancellation, allowNotFound: true);
            if (deployment.ValueKind == JsonValueKind.Undefined || DeploymentFailed(deployment))
            {
                using var pagesUpload = PagesUpload(workerOrigin);
                deployment = await api.SendAsync(HttpMethod.Post, deployments, step, cancellation, pagesUpload);
                var deploymentId = CloudflareApi.Text(deployment, "id");
                if (!Guid.TryParseExact(deploymentId, "D", out _)) throw new CloudSetupException("cloud_setup_api", step);
                state = state with { Deployment = deploymentId };
                WriteState(filename, state);
            }

            for (int attempt = 0; DeploymentStatus(deployment) != "success"; attempt++)
            {
                if (DeploymentFailed(deployment)) throw new CloudSetupException("cloud_setup_deploy_failed", step);
                if (attempt == 14) throw new CloudSetupException("cloud_setup_pending", step);
                await Task.Delay(TimeSpan.FromSeconds(2), cancellation);
                deployment = await api.SendAsync(HttpMethod.Get, deployments + "/" + state.Deployment, step, cancellation);
            }
            if (CloudflareApi.Text(deployment, "environment") != "production")
                throw new CloudSetupException("cloud_setup_deploy_failed", step);

            step = ReadyStep;
            progress(step);
            var settings = new ShareSetupRequest(workerOrigin, state.UploadToken, "https://" + pagesHost);
            for (int attempt = 0; ; attempt++)
            {
                cancellation.ThrowIfCancellationRequested();
                try { return await saveVerified(settings); }
                catch (ShareException error) when (error.Key == "share_settings_write_failed")
                {
                    throw new CloudSetupException("cloud_setup_disk", step);
                }
                catch (Exception error) when (error is ShareException or HttpRequestException or TaskCanceledException)
                {
                    if (attempt == 5) throw new CloudSetupException("cloud_setup_pending", step);
                    await Task.Delay(TimeSpan.FromSeconds(3), cancellation);
                }
            }
        }
        catch (CloudSetupException) { throw; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        {
            throw new CloudSetupException("cloud_setup_disk", step);
        }
        catch (Exception error) when (error is HttpRequestException or JsonException or InvalidOperationException or OperationCanceledException)
        {
            throw new CloudSetupException("cloud_setup_network", step);
        }
    }

    private CloudflareApi Connect(CloudSetupRequest? input)
    {
        var token = input?.ApiToken?.Trim();
        if (token is null || !ApiTokenPattern().IsMatch(token)) throw new CloudSetupException("cloud_setup_token_invalid");
        return new CloudflareApi(client, token);
    }

    private static async Task<string> GetSubdomainAsync(CloudflareApi api, string accountPath, string suggested,
        CancellationToken cancellation)
    {
        var path = accountPath + "/workers/subdomain";
        var info = await api.SendAsync(HttpMethod.Get, path, SubdomainStep, cancellation, allowNotFound: true);
        var name = CloudflareApi.Text(info, "subdomain");
        if (string.IsNullOrEmpty(name))
        {
            var created = await api.JsonAsync(HttpMethod.Put, path, new { subdomain = suggested }, SubdomainStep, cancellation);
            name = CloudflareApi.Text(created, "subdomain");
        }
        if (name is null || !DnsLabelPattern().IsMatch(name)) throw new CloudSetupException("cloud_setup_api", SubdomainStep);
        return name;
    }

    private static async Task<string> GetNamespaceAsync(CloudflareApi api, string account, string name, CancellationToken cancellation)
    {
        var path = account + "/storage/kv/namespaces";
        var found = await FindResourceAsync(api, path + "?per_page=25", "title", name, "id", cancellation);
        var id = found ?? CloudflareApi.Text(await api.JsonAsync(HttpMethod.Post, path, new { title = name }, StorageStep, cancellation), "id");
        if (id is null || !AccountIdPattern().IsMatch(id)) throw new CloudSetupException("cloud_setup_api", StorageStep);
        return id;
    }

    private static async Task<string> GetDatabaseAsync(CloudflareApi api, string account, string name, CancellationToken cancellation)
    {
        var path = account + "/d1/database";
        var found = await FindResourceAsync(api, path + "?per_page=25&name=" + name, "name", name, "uuid", cancellation);
        var id = found ?? CloudflareApi.Text(await api.JsonAsync(HttpMethod.Post, path, new { name }, StorageStep, cancellation), "uuid");
        if (!Guid.TryParseExact(id, "D", out _)) throw new CloudSetupException("cloud_setup_api", StorageStep);
        return id;
    }

    private static async Task<string?> FindResourceAsync(CloudflareApi api, string path, string nameKey, string name,
        string idKey, CancellationToken cancellation)
    {
        for (int page = 1; page <= 80; page++)
        {
            var entries = await api.SendAsync(HttpMethod.Get, path + "&page=" + page, StorageStep, cancellation);
            if (entries.ValueKind != JsonValueKind.Array) throw new CloudSetupException("cloud_setup_api", StorageStep);
            foreach (var entry in entries.EnumerateArray())
                if (CloudflareApi.Text(entry, nameKey) == name)
                    return CloudflareApi.Text(entry, idKey) ?? throw new CloudSetupException("cloud_setup_api", StorageStep);
            if (entries.GetArrayLength() < 25) return null;
        }
        throw new CloudSetupException("cloud_setup_api", StorageStep);
    }

    private static Task<JsonElement> CreatePagesProjectAsync(CloudflareApi api, string account, string project, string tag,
        CancellationToken cancellation) => api.JsonAsync(HttpMethod.Post, account + "/pages/projects", new
        {
            name = project,
            production_branch = Branch,
            deployment_configs = new
            {
                production = new
                {
                    compatibility_date = CompatibilityDate,
                    env_vars = new Dictionary<string, object> { ["GOGI_SETUP_ID"] = new { type = "plain_text", value = tag } }
                }
            }
        }, PagesStep, cancellation);

    private static bool MatchesProject(JsonElement project, string tag) =>
        project.TryGetProperty("deployment_configs", out var configs) && configs.ValueKind == JsonValueKind.Object &&
        configs.TryGetProperty("production", out var production) && production.ValueKind == JsonValueKind.Object &&
        production.TryGetProperty("env_vars", out var vars) && vars.ValueKind == JsonValueKind.Object &&
        vars.TryGetProperty("GOGI_SETUP_ID", out var marker) && CloudflareApi.Text(marker, "value") == tag;

    private static bool DeploymentFailed(JsonElement deployment) =>
        DeploymentStatus(deployment) is "failure" or "canceled" or "skipped";

    private static string? DeploymentStatus(JsonElement deployment) =>
        deployment.ValueKind == JsonValueKind.Object && deployment.TryGetProperty("latest_stage", out var stage)
            ? CloudflareApi.Text(stage, "status") : null;

    private static MultipartFormDataContent WorkerUpload(string kv, string database, string token)
    {
        var upload = new MultipartFormDataContent();
        upload.Add(new StringContent(JsonSerializer.Serialize(new
        {
            main_module = "worker.mjs",
            compatibility_date = CompatibilityDate,
            observability = new { enabled = false },
            bindings = new object[]
            {
                new { type = "kv_namespace", name = "SHARES", namespace_id = kv },
                new { type = "d1", name = "REVOCATIONS", id = database },
                new { type = "secret_text", name = "UPLOAD_TOKEN", text = token }
            }
        }, Sharing.Json), Encoding.UTF8, "application/json"), "metadata");
        upload.Add(Module(Resource("worker.mjs")), "worker.mjs", "worker.mjs");
        upload.Add(Module(Resource("viewer.mjs")), "viewer.mjs", "viewer.mjs");
        return upload;
    }

    private static MultipartFormDataContent PagesUpload(string worker)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(worker))).ToLowerInvariant();
        var source = "const upstream = " + JsonSerializer.Serialize(worker) + ";\n" +
            "const originHash = " + JsonSerializer.Serialize(hash) + ";\n" +
            ExportPrefix().Replace(Resource("viewer.mjs"), "const ") + "\n" + Resource("pages-viewer.mjs");
        var upload = new MultipartFormDataContent();
        upload.Add(new StringContent(Branch), "branch");
        // The Pages worker serves the viewer itself, so there are no static assets to upload.
        upload.Add(new StringContent("{}"), "manifest");
        upload.Add(Module(source), "_worker.js", "_worker.js");
        return upload;
    }

    private static StringContent Module(string source) => new(source, new MediaTypeHeaderValue("application/javascript+module"));

    private static string Resource(string filename)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Gogi.Cloud." + filename)
            ?? throw new IOException();
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static FileStream LockAccount(string path)
    {
        try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { throw new CloudSetupException("cloud_setup_busy"); }
    }

    private static SetupState? ReadState(string path)
    {
        if (!File.Exists(path)) return null;
        var bytes = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
        try { return JsonSerializer.Deserialize<SetupState>(bytes, Sharing.Json) ?? throw new IOException(); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static void WriteState(string path, SetupState state)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(state, Sharing.Json);
        var temp = path + ".tmp";
        try
        {
            File.WriteAllBytes(temp, ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            try { File.Delete(temp); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private static string RandomHex(int bytes) => Convert.ToHexString(RandomNumberGenerator.GetBytes(bytes)).ToLowerInvariant();
    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    [GeneratedRegex("\\A[a-f0-9]{32}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex AccountIdPattern();
    [GeneratedRegex("\\A[a-z0-9][a-z0-9-]{1,22}[a-z0-9]\\z", RegexOptions.CultureInvariant)]
    private static partial Regex ProjectPattern();
    [GeneratedRegex("\\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\\z", RegexOptions.CultureInvariant)]
    private static partial Regex DnsLabelPattern();
    [GeneratedRegex("\\A[a-z0-9][a-z0-9-]{0,61}[a-z0-9]\\.pages\\.dev\\z", RegexOptions.CultureInvariant)]
    private static partial Regex PagesHostPattern();
    [GeneratedRegex("\\A[A-Za-z0-9_-]{20,256}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex ApiTokenPattern();
    [GeneratedRegex("^export const ", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ExportPrefix();
}
