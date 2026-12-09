namespace GogiScreenshot;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using var application = new ScreenshotApplication();
        Application.Run(application);
    }
}

internal sealed class ScreenshotApplication : ApplicationContext
{
    private int windowCount;
    private ScreenshotForm? recentWindow;
    public GlobalShortcuts Shortcuts { get; }

    public ScreenshotApplication()
    {
        Shortcuts = new GlobalShortcuts(ShortcutPressed);
        Open();
    }

    public void Open(byte[]? image = null, int? monitorCount = null)
    {
        var window = new ScreenshotForm(this, image, monitorCount);
        windowCount++;
        recentWindow = window;
        window.Activated += (_, _) => recentWindow = window;
        window.FormClosed += (_, _) =>
        {
            Shortcuts.EndEditing(window);
            if (recentWindow == window) recentWindow = null;
            if (--windowCount == 0) ExitThread();
        };
        window.Show();
    }

    private void ShortcutPressed(bool instant)
    {
        var target = recentWindow ?? Application.OpenForms.OfType<ScreenshotForm>().LastOrDefault();
        if (target is { IsDisposed: false })
            target.BeginInvoke(new Action(() => target.NotifyCaptureShortcut(instant)));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) Shortcuts.Dispose();
        base.Dispose(disposing);
    }
}
