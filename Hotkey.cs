using System.Runtime.InteropServices;

namespace PoETool;

/// A key combination that works while the game is in front, and is left alone everywhere else.
class Hotkey : NativeWindow, IDisposable
{
    public const Keys CraftDefault = Keys.Control | Keys.B, PriceDefault = Keys.Control | Keys.D, MarketDefault = Keys.Alt | Keys.M, JewelDefault = Keys.Alt | Keys.J;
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
        bool withAlt = RegisterHotKey(Handle, 2, Modifiers(Keys | Keys.Alt), (int)(Keys & Keys.KeyCode));
        return Keys.HasFlag(Keys.Alt) ? withAlt : RegisterHotKey(Handle, 1, Modifiers(Keys), (int)(Keys & Keys.KeyCode));
    }

    public void Change(Keys keys)
    {
        SetActive(false);
        Keys = keys;
        save(keys == Keys.None ? "" : Name(keys));
    }

    public static Hotkey ForCraft(Settings settings) => new(settings.CraftHotkey, CraftDefault, name => { settings.CraftHotkey = name; settings.Save(); });
    public static Hotkey ForPrices(Settings settings) => new(settings.PriceHotkey, PriceDefault, name => { settings.PriceHotkey = name; settings.Save(); });

    public static Hotkey ForJewels(Settings settings) => new(settings.JewelHotkey, JewelDefault, name => { settings.JewelHotkey = name; settings.Save(); });
    public static Hotkey ForMarket(Settings settings) => new(settings.MarketHotkey, MarketDefault, name => { settings.MarketHotkey = name; settings.Save(); });

    /// Whether these keys, pressed in one of our own windows, are the hotkey. Alt can be down as well, but one with Alt needs it:
    /// M alone is a letter.
    public static bool Is(Keys pressed, Keys hotkey) => pressed == hotkey || !hotkey.HasFlag(Keys.Alt) && (pressed & ~Keys.Alt) == hotkey;

    public static string Name(Keys keys) => new KeysConverter().ConvertToInvariantString(keys)!;

    /// A key alone would be lost for typing and skills, so it needs Ctrl, Shift or Alt, or has to be an F key.
    public static bool IsUsable(Keys keys)
    {
        var key = keys & Keys.KeyCode;
        if (key is Keys.None or Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin) return false;
        // The game's own copy keys, and Alt+F4.
        if (key == Keys.F4 || (key == Keys.C && keys.HasFlag(Keys.Control))) return false;
        if (IsForSearch(keys)) return false;
        return (keys & Keys.Modifiers) != 0 || key is >= Keys.F1 and <= Keys.F24;
    }

    /// The keys that fill in the game's search box, see Native.PressSearch. As a hotkey they would come to us instead.
    public static bool IsForSearch(Keys keys) => keys.HasFlag(Keys.Control) && !keys.HasFlag(Keys.Shift) && (keys & Keys.KeyCode) is Keys.F or Keys.A or Keys.V;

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
        if (m.Msg == WM_HOTKEY)
        {
            // Windows keeps the press from the game, but still says that the key is down when the game asks, and D is a step to
            // the right for who walks with WASD. So before anything else it is up again, as in Exiled Exchange 2.
            Native.Release(Keys & Keys.KeyCode);
            if (!IsRepeat()) Pressed?.Invoke();
        }
        base.WndProc(ref m);
    }

    private static long lastSeen = long.MinValue / 2;

    /// Whether this press of a hotkey is only the keyboard repeating a key that is held down. After Release, Windows takes each
    /// repeat for a new press, so it goes by the time: longer than the keyboard waits before it repeats.
    public static bool IsRepeat()
    {
        long before = lastSeen;
        lastSeen = Environment.TickCount64;
        return lastSeen - before < (SystemInformation.KeyboardDelay + 1) * 250 + 100;
    }

    public void Dispose()
    {
        SetActive(false);
        DestroyHandle();
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint window, int id, int modifiers, int key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
}
