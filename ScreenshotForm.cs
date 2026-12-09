using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Windows.Graphics.Capture;

namespace GogiScreenshot;

internal sealed class ScreenshotForm : Form
{
    private const string Origin = "https://gogi.invalid";
    private const string EditorUrl = Origin + "/crop.html";
    private const string CaptureUrl = Origin + "/capture.png";
    private const string UploadUrl = Origin + "/share-upload";
    private const string ShortenUrl = Origin + "/share-shorten";
    private const string HistoryUrl = Origin + "/share-history";
    private const string RevokeUrl = Origin + "/share-revoke";
    private const string SettingsUrl = Origin + "/share-settings";
    private const string CheckSettingsUrl = SettingsUrl + "/test";
    private const string CloudAccountsUrl = Origin + "/cloud-setup/accounts";
    private const string CloudProvisionUrl = Origin + "/cloud-setup/run";
    private const string ShortcutsUrl = Origin + "/shortcut-settings";
    private static readonly HttpClient CloudHttp = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(35)
    };
    private static readonly CloudProvisioner CloudSetup = new(CloudHttp, Sharing.AppData,
        settings => ShareConnection.CheckAsync(settings, save: true));
    private static bool captureInProgress;
    private static Task<CoreWebView2Environment>? environment;
    private readonly ScreenshotApplication application;
    private readonly WebView2 view = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(22, 26, 32) };
    private byte[]? pendingImage;
    private int? pendingMonitorCount;
    private bool hasImage;
    private CancellationTokenSource? cloudOperation;

    private enum CaptureMode { Select, Instant, All }

    public ScreenshotForm(ScreenshotApplication application, byte[]? image, int? monitorCount)
    {
        this.application = application;
        pendingImage = image;
        pendingMonitorCount = monitorCount;
        Text = "Gogi Screenshot";
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        ClientSize = new Size(1070, 740);
        MinimumSize = new Size(520, 480);
        StartPosition = FormStartPosition.CenterScreen;
        Controls.Add(view);
        Shown += async (_, _) => await OpenEditorAsync();
        FormClosed += (_, _) => cloudOperation?.Cancel();
    }

    private async Task OpenEditorAsync()
    {
        try
        {
            var dataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Gogi Screenshot", "WebView");
            var options = new CoreWebView2EnvironmentOptions("--disable-background-networking")
            {
                Language = CultureInfo.CurrentUICulture.Name
            };
            environment ??= CoreWebView2Environment.CreateAsync(userDataFolder: dataFolder, options: options);
            await view.EnsureCoreWebView2Async(await environment);
            if (IsDisposed) return;

            var core = view.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.NavigationStarting += (_, args) => args.Cancel = args.Uri != EditorUrl;
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
                CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += OnWebResourceRequested;
            core.WebMessageReceived += OnEditorMessage;
            core.DownloadStarting += OnDownloadStarting;
            core.Navigate(EditorUrl);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            StartupError("ติดตั้ง Microsoft Edge WebView2 Runtime แล้วเปิด Gogi Screenshot อีกครั้ง.\n\nInstall Microsoft Edge WebView2 Runtime, then reopen Gogi Screenshot.");
        }
        catch (Exception error)
        {
            Trace.TraceError(error.ToString());
            StartupError("เปิดหน้าแก้ไขไม่ได้ / Could not open the editor.");
        }
    }

    private void StartupError(string message)
    {
        if (IsDisposed) return;
        MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        Close();
    }

    private async void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs args)
    {
        var uri = args.Request.Uri;
        var core = view.CoreWebView2;
        var method = args.Request.Method;
        if (uri == ShortcutsUrl && method is ("GET" or "POST"))
        {
            using var deferral = args.GetDeferral();
            await HandleShortcutSettingsAsync(core, args, method);
            return;
        }
        if ((uri is SettingsUrl or CheckSettingsUrl) && (method == "POST" || uri == SettingsUrl && method == "GET"))
        {
            using var deferral = args.GetDeferral();
            await HandleShareSettingsAsync(core, args, uri, method);
            return;
        }
        if (uri is (CloudAccountsUrl or CloudProvisionUrl) && method == "POST")
        {
            using var deferral = args.GetDeferral();
            await HandleCloudSetupAsync(core, args, uri == CloudProvisionUrl);
            return;
        }
        if (uri is (UploadUrl or RevokeUrl or ShortenUrl) && method == "POST" ||
            uri == HistoryUrl && method == "GET")
        {
            using var deferral = args.GetDeferral();
            await HandleShareAsync(core, args, uri);
            return;
        }
        if (uri.StartsWith("blob:" + Origin + "/", StringComparison.Ordinal)) return;
        if (!uri.StartsWith(Origin + "/", StringComparison.Ordinal))
        {
            args.Response = core.Environment.CreateWebResourceResponse(Stream.Null, 403, "Forbidden", "");
            return;
        }
        if (uri == CaptureUrl)
        {
            var image = pendingImage;
            pendingImage = null;
            args.Response = image is null
                ? core.Environment.CreateWebResourceResponse(Stream.Null, 404, "Not Found", "")
                : Response(image, "image/png");
            return;
        }
        var relative = uri[(Origin.Length + 1)..];
        var contentType = relative switch
        {
            "crop.html" => "text/html; charset=utf-8",
            "crop.css" => "text/css; charset=utf-8",
            "crop.js" or "geometry.mjs" or "pdf.mjs" or "sharing.mjs" or "share-manager.mjs" or
                "share-settings.mjs" or "cloud-setup.mjs" or "app-settings.mjs" or "text-layout.mjs" or
                "windows-ui.mjs" or "image-effects.mjs" => "text/javascript; charset=utf-8",
            "icons/bacon-32.png" or "icons/bacon-128.png" => "image/png",
            "_locales/en/messages.json" or "_locales/th/messages.json" or "_locales/ko/messages.json" => "application/json; charset=utf-8",
            _ => null
        };
        var path = Path.Combine(AppContext.BaseDirectory, "Editor", relative.Replace('/', Path.DirectorySeparatorChar));
        args.Response = contentType is not null && File.Exists(path)
            ? Response(File.ReadAllBytes(path), contentType)
            : core.Environment.CreateWebResourceResponse(Stream.Null, 404, "Not Found", "");

        CoreWebView2WebResourceResponse Response(byte[] body, string type)
        {
            return core.Environment.CreateWebResourceResponse(new MemoryStream(body, writable: false),
                200, "OK", $"Content-Type: {type}\r\nCache-Control: no-store\r\n");
        }
    }

    private void OnEditorMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (args.Source != EditorUrl) return;
        string command;
        try { command = args.TryGetWebMessageAsString(); }
        catch (ArgumentException) { return; }
        if (command.StartsWith("copy-share:", StringComparison.Ordinal))
        {
            BeginInvoke(new Action(() => CopyShareLink(command["copy-share:".Length..])));
            return;
        }
        switch (command)
        {
            case "ready":
                if (pendingImage is not null) SendImage();
                break;
            case "image-loaded":
                hasImage = true;
                break;
            case "capture":
            case "capture-instant":
            case "capture-all":
                var mode = command switch
                {
                    "capture-all" => CaptureMode.All,
                    "capture-instant" => CaptureMode.Instant,
                    _ => CaptureMode.Select
                };
                BeginInvoke(new Action(async () => await CaptureAsync(mode)));
                break;
            case "shortcut-settings-closed":
                application.Shortcuts.EndEditing(this);
                break;
            case "open-cloudflare-api-tokens":
                try
                {
                    Process.Start(new ProcessStartInfo("https://dash.cloudflare.com/profile/api-tokens") { UseShellExecute = true });
                }
                catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    Send("cloud-setup-browser-error");
                }
                break;
        }
    }

    private async Task HandleCloudSetupAsync(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs args, bool provision)
    {
        if (cloudOperation is not null)
        {
            JsonResponse(core, args, 409, new { error = "cloud_setup_busy" });
            return;
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        cloudOperation = timeout;
        try
        {
            using var content = args.Request.Content;
            using var reader = new StreamReader(content ?? Stream.Null);
            var json = new char[1025];
            var length = await reader.ReadBlockAsync(json.AsMemory(), timeout.Token);
            if (length == 0 || length == json.Length) throw new CloudSetupException("cloud_setup_token_invalid");
            var input = JsonSerializer.Deserialize<CloudSetupRequest>(json.AsSpan(0, length), Sharing.Json);
            Array.Clear(json);
            object result = provision
                ? await CloudSetup.ProvisionAsync(input, step => Send("cloud-setup-progress", step), timeout.Token)
                : await CloudSetup.AccountsAsync(input, timeout.Token);
            JsonResponse(core, args, 200, result);
        }
        catch (CloudSetupException error)
        {
            JsonResponse(core, args, 400, new { error = error.Key, step = error.Step, code = error.Code });
        }
        catch (Exception error) when (error is IOException or COMException or HttpRequestException or JsonException or OperationCanceledException)
        {
            JsonResponse(core, args, 503, new { error = "cloud_setup_network" });
        }
        finally
        {
            cloudOperation = null;
        }
    }

    private async Task HandleShortcutSettingsAsync(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs args,
        string method)
    {
        int status;
        object body;
        try
        {
            if (method == "GET")
            {
                body = application.Shortcuts.BeginEditing(this);
            }
            else
            {
                using var stream = args.Request.Content;
                using var reader = new StreamReader(stream ?? Stream.Null);
                var json = new char[513];
                var count = await reader.ReadBlockAsync(json.AsMemory());
                if (count == 0 || count == json.Length) throw new ShortcutException("shortcuts_invalid");
                body = application.Shortcuts.Save(this,
                    JsonSerializer.Deserialize<ShortcutSettings>(json.AsSpan(0, count), Sharing.Json));
            }
            status = 200;
        }
        catch (ShortcutException error)
        {
            body = new { error = error.Message };
            status = 409;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or COMException)
        {
            body = new { error = "shortcuts_error" };
            status = 503;
        }
        JsonResponse(core, args, status, body);
    }

    private async Task HandleShareSettingsAsync(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs args,
        string uri, string method)
    {
        int status;
        object body;
        try
        {
            if (method == "GET")
            {
                body = await ShareConnection.ConfigurationAsync();
            }
            else
            {
                using var content = args.Request.Content;
                using var reader = new StreamReader(content ?? Stream.Null);
                var json = new char[2049];
                var length = await reader.ReadBlockAsync(json.AsMemory());
                if (length == 0 || length == json.Length)
                    throw new ShareException("share_settings_invalid_url", 400);
                var setup = JsonSerializer.Deserialize<ShareSetupRequest>(json.AsSpan(0, length), Sharing.Json);
                body = await ShareConnection.CheckAsync(setup, save: uri == SettingsUrl);
            }
            status = 200;
        }
        catch (ShareException error)
        {
            body = new { error = error.Key };
            status = error.Status;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or JsonException or IOException or COMException)
        {
            body = new { error = "share_settings_connection_failed" };
            status = 503;
        }
        JsonResponse(core, args, status, body);
    }

    private async Task HandleShareAsync(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs args, string uri)
    {
        int status;
        object body;
        try
        {
            if (uri == HistoryUrl)
            {
                body = ShareHistory.List();
                status = 200;
            }
            else if (uri is RevokeUrl or ShortenUrl)
            {
                using var content = args.Request.Content;
                using var reader = new StreamReader(content ?? Stream.Null);
                var link = new char[513];
                var length = await reader.ReadBlockAsync(link.AsMemory());
                if (length == 0 || length == link.Length) throw new ShareException("share_invalid_link", 400);
                var supplied = new string(link, 0, length);
                if (uri == ShortenUrl)
                    body = new { link = await Sharing.ShortenAsync(supplied) };
                else
                {
                    await Sharing.RevokeAsync(supplied);
                    body = new { revoked = true };
                }
                status = 200;
            }
            else
            {
                var hours = args.Request.Headers.GetHeader("X-Gogi-Share-Hours");
                var key = args.Request.Headers.GetHeader("X-Gogi-Share-Key");
                using var content = args.Request.Content;
                body = await Sharing.UploadAsync(content, hours, key);
                status = 201;
            }
        }
        catch (ShareException error)
        {
            body = new { error = error.Key };
            status = error.Status;
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or JsonException or
            IOException or UnauthorizedAccessException or COMException or System.Security.Cryptography.CryptographicException)
        {
            body = new { error = uri switch
            {
                RevokeUrl => "share_revoke_failed",
                ShortenUrl => "share_shorten_failed",
                _ => "share_unavailable"
            } };
            status = 503;
        }
        JsonResponse(core, args, status, body);
    }

    private void JsonResponse(CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs args, int status, object body)
    {
        if (IsDisposed) return;
        args.Response = core.Environment.CreateWebResourceResponse(
            new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(body, Sharing.Json), writable: false),
            status, status switch { 200 => "OK", 201 => "Created", _ => "Share failed" },
            "Content-Type: application/json; charset=utf-8\r\nCache-Control: no-store");
    }

    private void CopyShareLink(string link)
    {
        try
        {
            if (!ShareHistory.CanCopy(link))
            {
                Send("share-closed-link");
                return;
            }
            Clipboard.SetText(link, TextDataFormat.UnicodeText);
            Send("share-copied");
        }
        catch (Exception error) when (error is ExternalException or IOException or UnauthorizedAccessException)
        {
            Send("share-copy-failed");
        }
    }

    public void NotifyCaptureShortcut(bool instant) => Send("capture-shortcut", instant ? "instant" : "select");

    private void SendImage() => Send("image", pendingMonitorCount?.ToString(CultureInfo.InvariantCulture));

    private async Task CaptureAsync(CaptureMode mode)
    {
        if (captureInProgress || IsDisposed)
        {
            Send("capture-cancelled");
            return;
        }
        captureInProgress = true;
        ScreenshotForm[] hiddenWindows = [];
        byte[]? png = null;
        int? monitorCount = null;
        try
        {
            if (!GraphicsCaptureSession.IsSupported())
                throw new CaptureException("windows_capture_unsupported");

            var item = mode switch
            {
                CaptureMode.Select => await PickCaptureSourceAsync(),
                CaptureMode.Instant => DesktopCapture.MonitorAtCursor(),
                _ => null
            };
            if (mode == CaptureMode.Select && item is null)
            {
                Send("capture-cancelled");
                return;
            }

            hiddenWindows = Application.OpenForms.OfType<ScreenshotForm>().Where(window => window.Visible).ToArray();
            foreach (var window in hiddenWindows) window.Hide();
            await Task.Delay(180);
            if (mode == CaptureMode.All)
            {
                var captured = await Task.Run(DesktopCapture.TakeAllMonitorsPngAsync);
                (png, monitorCount) = captured;
            }
            else
            {
                png = await Task.Run(() => DesktopCapture.TakePngAsync(item!));
            }
        }
        catch (Exception error)
        {
            Trace.TraceError(error.ToString());
            BringForward();
            var key = (error as CaptureException)?.MessageKey;
            if (mode == CaptureMode.All && key is not ("windows_capture_unsupported" or "windows_capture_layout_changed"))
                key = "windows_capture_all_failed";
            Send("capture-error", key ?? "error_frame_unavailable");
        }
        finally
        {
            foreach (var window in hiddenWindows)
                if (!window.IsDisposed) window.Show();
            captureInProgress = false;
        }

        if (IsDisposed || png is null) return;
        if (hasImage)
        {
            Send("capture-cancelled");
            application.Open(png, monitorCount);
        }
        else
        {
            pendingImage = png;
            pendingMonitorCount = monitorCount;
            BringForward();
            SendImage();
        }
    }

    private async Task<GraphicsCaptureItem?> PickCaptureSourceAsync()
    {
        BringForward();
        var picker = new GraphicsCapturePicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Handle);
        return await picker.PickSingleItemAsync();
    }

    private void BringForward()
    {
        if (IsDisposed) return;
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Show();
        Activate();
    }

    private void OnDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs args)
    {
        var operation = args.DownloadOperation;
        string? format = operation.MimeType switch
        {
            "image/png" => "png",
            "application/pdf" => "pdf",
            _ => null
        };
        if (format is null || !operation.Uri.StartsWith("blob:" + Origin + "/", StringComparison.Ordinal))
        {
            args.Cancel = true;
            return;
        }
        args.Handled = true;
        var deferral = args.GetDeferral();
        BeginInvoke(new Action(() =>
        {
            using (deferral)
            {
                try
                {
                    using var dialog = new SaveFileDialog
                    {
                        FileName = Path.GetFileName(args.ResultFilePath),
                        DefaultExt = format,
                        Filter = format == "png" ? "PNG (*.png)|*.png" : "PDF (*.pdf)|*.pdf",
                        InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                        OverwritePrompt = true
                    };
                    if (dialog.ShowDialog(this) != DialogResult.OK)
                    {
                        args.Cancel = true;
                        Send("save-cancelled");
                        return;
                    }
                    args.ResultFilePath = dialog.FileName;
                    void FileSaved(object? source, object parameters)
                    {
                        if (operation.State == CoreWebView2DownloadState.InProgress) return;
                        operation.StateChanged -= FileSaved;
                        Send(operation.State == CoreWebView2DownloadState.Completed ? "saved" : "save-failed", format);
                    }
                    operation.StateChanged += FileSaved;
                }
                catch (Exception error)
                {
                    Trace.TraceError(error.ToString());
                    args.Cancel = true;
                    Send("save-failed", format);
                }
            }
        }));
    }

    private void Send(string type, string? value = null)
    {
        if (!IsDisposed && view.CoreWebView2 is { } core)
            core.PostWebMessageAsJson(JsonSerializer.Serialize(new { type, value }));
    }

}
