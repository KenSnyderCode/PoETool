using System.Runtime.InteropServices;

namespace PoETool;

/// A key combination that works while the game is in front, and is left alone everywhere else.
class Hotkey : NativeWindow, IDisposable
{
    public const Keys CraftDefault = Keys.Control | Keys.B, PriceDefault = Keys.Control | Keys.D;
    private const int WM_HOTKEY = 0x312, NoRepeat = 0x4000;

    private readonly Action<string> save;
    private bool active;

    public event Action? Pressed;
    /// None when it is off.
    public Keys Keys { get; private set; }

    /// `name` is what the settings have, and `save` puts a new one there.
    public Hotkey(string name, Keys usual, Action<string> save)
    {
        this.save = save;
        Keys = Parse(name, usual);
        CreateHandle(new CreateParams());
    }

    /// False when another program already has this combination.
    public bool SetActive(bool on)
    {
        if (on == active) return true;
        active = on;
        UnregisterHotKey(Handle, 1);
        UnregisterHotKey(Handle, 2);
        if (!on || Keys == Keys.None) return true;
        // Also with Alt down, because that is when the player is looking at an item's numbers.
        RegisterHotKey(Handle, 2, Modifiers(Keys | Keys.Alt), (int)(Keys & Keys.KeyCode));
        return Keys.HasFlag(Keys.Alt) || RegisterHotKey(Handle, 1, Modifiers(Keys), (int)(Keys & Keys.KeyCode));
    }

    public void Change(Keys keys)
    {
        SetActive(false);
        Keys = keys;
        save(keys == Keys.None ? "" : Name(keys));
    }

    public static Hotkey ForCraft(Settings settings) => new(settings.CraftHotkey, CraftDefault, name => { settings.CraftHotkey = name; settings.Save(); });
    public static Hotkey ForPrices(Settings settings) => new(settings.PriceHotkey, PriceDefault, name => { settings.PriceHotkey = name; settings.Save(); });

    public static string Name(Keys keys) => new KeysConverter().ConvertToInvariantString(keys)!;

    /// A key alone would be lost for typing and skills, so it needs Ctrl, Shift or Alt, or has to be an F key.
    public static bool IsUsable(Keys keys)
    {
        var key = keys & Keys.KeyCode;
        if (key is Keys.None or Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin) return false;
        // The game's own copy keys, and Alt+F4.
        if (key == Keys.F4 || (key == Keys.C && keys.HasFlag(Keys.Control))) return false;
        return (keys & Keys.Modifiers) != 0 || key is >= Keys.F1 and <= Keys.F24;
    }

    private static Keys Parse(string name, Keys usual)
    {
        if (name == "") return Keys.None;
        try
        {
            if (new KeysConverter().ConvertFromInvariantString(name) is Keys keys && IsUsable(keys)) return keys;
        }
        catch (Exception e) when (e is ArgumentException or FormatException) { }
        return usual;
    }

    /// Whether no other program has taken it.
    public static bool IsFree(Keys keys)
    {
        const int Trial = 99;
        if (!RegisterHotKey(0, Trial, Modifiers(keys), (int)(keys & Keys.KeyCode))) return false;
        UnregisterHotKey(0, Trial);
        return true;
    }

    private static int Modifiers(Keys keys) => NoRepeat | (keys.HasFlag(Keys.Alt) ? 1 : 0) | (keys.HasFlag(Keys.Control) ? 2 : 0) | (keys.HasFlag(Keys.Shift) ? 4 : 0);

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY) Pressed?.Invoke();
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        SetActive(false);
        DestroyHandle();
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint window, int id, int modifiers, int key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
}
