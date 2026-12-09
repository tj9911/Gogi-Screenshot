using System.Runtime.InteropServices;
using System.Text.Json;

namespace GogiScreenshot;

internal sealed record ShortcutKey(uint Modifiers, uint Key);
internal sealed record ShortcutSettings(ShortcutKey? Instant, ShortcutKey? Select);
internal sealed record ShortcutStatus(ShortcutSettings Keys, bool InstantRegistered, bool SelectRegistered);
internal sealed class ShortcutException(string key) : Exception(key);

internal sealed class GlobalShortcuts : NativeWindow, IDisposable
{
    private const int InstantId = 1;
    private const int SelectId = 2;
    private const int HotkeyMessage = 0x0312;
    private const uint NoRepeat = 0x4000;
    private static readonly ShortcutSettings Defaults = new(new(6, 0x78), new(6, 0x79));
    private static string SettingsPath => Path.Combine(Sharing.AppData, "shortcuts.json");
    private readonly Action<bool> capture;
    private ShortcutSettings settings;
    private Form? editingWindow;
    private bool instantRegistered, selectRegistered;

    public GlobalShortcuts(Action<bool> capture)
    {
        this.capture = capture;
        settings = Load();
        CreateHandle(new CreateParams { Parent = new IntPtr(-3) });
        Register(settings);
    }

    public ShortcutStatus BeginEditing(Form window)
    {
        if (editingWindow is not null && editingWindow != window)
            throw new ShortcutException("shortcuts_in_use");
        var status = Status();
        editingWindow = window;
        Unregister();
        return status;
    }

    public void EndEditing(Form window)
    {
        if (editingWindow != window) return;
        editingWindow = null;
        Register(settings);
    }

    public ShortcutStatus Save(Form window, ShortcutSettings? proposed)
    {
        if (editingWindow != window) throw new ShortcutException("shortcuts_in_use");
        if (proposed is null || !Valid(proposed.Instant) || !Valid(proposed.Select))
            throw new ShortcutException("shortcuts_invalid");
        if (proposed.Instant is not null && proposed.Instant == proposed.Select)
            throw new ShortcutException("shortcuts_duplicate");

        Register(proposed);
        try
        {
            if (proposed.Instant is not null && !instantRegistered || proposed.Select is not null && !selectRegistered)
                throw new ShortcutException("shortcuts_conflict");

            Directory.CreateDirectory(Sharing.AppData);
            string temporary = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(proposed, Sharing.Json));
                File.Move(temporary, SettingsPath, overwrite: true);
            }
            finally { File.Delete(temporary); }

            settings = proposed;
            return Status();
        }
        finally
        {
            // Release the keys while the editor is listening for keypresses.
            Unregister();
        }
    }

    private ShortcutStatus Status() => new(settings, instantRegistered, selectRegistered);

    private static ShortcutSettings Load()
    {
        try
        {
            var saved = JsonSerializer.Deserialize<ShortcutSettings>(File.ReadAllText(SettingsPath), Sharing.Json);
            if (saved is not null && Valid(saved.Instant) && Valid(saved.Select) &&
                (saved.Instant is null || saved.Instant != saved.Select))
                return saved;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return Defaults;
    }

    private static bool Valid(ShortcutKey? key) => key is null ||
        (key.Modifiers & ~7u) == 0 && (key.Modifiers & 3u) != 0 &&
        key.Key is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A or >= 0x70 and <= 0x7A;

    private void Register(ShortcutSettings value)
    {
        instantRegistered = Register(InstantId, value.Instant);
        selectRegistered = Register(SelectId, value.Select);
    }

    private bool Register(int id, ShortcutKey? key) => key is not null &&
        RegisterHotKey(Handle, id, key.Modifiers | NoRepeat, key.Key);

    private void Unregister()
    {
        if (instantRegistered) UnregisterHotKey(Handle, InstantId);
        if (selectRegistered) UnregisterHotKey(Handle, SelectId);
        instantRegistered = selectRegistered = false;
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == HotkeyMessage && editingWindow is null)
        {
            int id = message.WParam.ToInt32();
            if ((id == InstantId && instantRegistered) || (id == SelectId && selectRegistered))
                capture(id == InstantId);
        }
        base.WndProc(ref message);
    }

    public void Dispose()
    {
        if (Handle == IntPtr.Zero) return;
        Unregister();
        DestroyHandle();
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint window, int id);
}
