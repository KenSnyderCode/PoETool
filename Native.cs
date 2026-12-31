using System.ComponentModel;
using System.Runtime.InteropServices;

namespace PoETool;

static class Native
{
    public const int WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x8000000, WS_EX_TOPMOST = 8;
    public const int SW_SHOWNOACTIVATE = 4;
    public const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10;
    public static readonly nint HWND_TOPMOST = -1;
    private const ushort VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LMENU = 0xA4, VK_RMENU = 0xA5, VK_C = 0x43, VK_A = 0x41, VK_F = 0x46, VK_V = 0x56, VK_BACK = 8, VK_RETURN = 13;

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out RECT rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint window, ref Point point);
    [DllImport("user32.dll")] public static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(nint window, nint screen, ref Point position, ref Size size, nint source, ref Point sourcePosition, int key, ref BLENDFUNCTION blend, int flags);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);

    [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern uint SendInput(int count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint key, uint how);

    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort Key, Scan; public uint Flags, Time; public nint Extra; }
    // Padding: Windows uses one size for keyboard and mouse input, and mouse input is 8 bytes bigger.
    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint Type; public KEYBDINPUT Keyboard; public ulong Padding; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct BLENDFUNCTION { public byte Op, Flags, Alpha, Format; }

    public static bool LeftHeld => IsDown((ushort)(GetSystemMetrics(23) != 0 ? 2 : 1)); // With the buttons swapped it is the other one.
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int what);

    /// Whether a mouse button is down, or a key that opens or closes something in the game or walks away from it.
    public static bool AnyHeld => WindowKeys.Any(IsDown);
    private static readonly ushort[] WindowKeys = [1, 2, 0x0D, 0x1B, 0x20, .. Enumerable.Range('A', 26).Select(k => (ushort)k)];

    public static bool AltHeld => IsDown(VK_MENU);

    [DllImport("user32.dll")] private static extern uint GetMessagePos();

    /// Where the mouse was on the screen when what is handled now happened.
    public static Point MessageMouse
    {
        get
        {
            uint at = GetMessagePos();
            return new((short)(at & 0xFFFF), (short)(at >> 16));
        }
    }

    /// The keys that change what others do, as Windows sees them now.
    public static string HeldKeys
    {
        get
        {
            (ushort Key, string Name)[] all = [(VK_LMENU, "left Alt"), (VK_RMENU, "right Alt"), (VK_CONTROL, "Ctrl"), (VK_SHIFT, "Shift"), (0x5B, "Windows"), (0x5C, "right Windows")];
            var held = all.Where(k => IsDown(k.Key)).Select(k => k.Name).ToList();
            return held.Count == 0 ? "none" : string.Join(" + ", held);
        }
    }

    /// The name of the program in front.
    public static string FrontProgram
    {
        get
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out uint process);
            try { using var p = System.Diagnostics.Process.GetProcessById((int)process); return p.ProcessName; }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return "nothing"; }
        }
    }

    private static bool IsDown(ushort key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    /// Presses the game's own copy keys once: Ctrl+C, or Ctrl+Alt+C. `whileAltIsDown` runs with Alt down, which without
    /// `withAlt` is only pressed after C is up again: Alt+C is Discord's key to save a clip.
    /// Keys the player already holds are left as they are.
    public static async Task PressCopy(bool withAlt, Func<Task>? whileAltIsDown = null)
    {
        bool control = !IsDown(VK_CONTROL), alt = !IsDown(VK_MENU), altPressed = alt && withAlt;
        var keys = new List<INPUT>();
        if (IsDown(VK_SHIFT)) keys.Add(Key(VK_SHIFT, up: true));
        if (control) keys.Add(Key(VK_CONTROL));
        if (altPressed) keys.Add(Key(VK_MENU));
        keys.Add(Key(VK_C));
        keys.Add(Key(VK_C, up: true));
        Send(keys);
        try
        {
            // The game misses a release that comes too soon.
            await Task.Delay(30);
            if (whileAltIsDown is null) return;
            if (alt && !altPressed)
            {
                Send([Key(VK_MENU)]);
                altPressed = true;
            }
            await whileAltIsDown();
        }
        finally
        {
            var up = new List<INPUT>();
            if (altPressed) up.Add(Key(VK_MENU, up: true));
            if (control) up.Add(Key(VK_CONTROL, up: true));
            Send(up);
        }
    }

    /// Goes to the game's search box, replaces what is in it by the clipboard or by nothing, and leaves it again.
    /// While the player types in the chat all of this goes there, and Enter would send it. So `boxHas` waits until the box has
    /// text, or none, and when that does not come it stops, and gives back false.
    /// Alt must be up at every step: a key that is held comes back by itself, and Alt+Enter takes the game out of fullscreen.
    public static async Task<bool> PressSearch(bool paste, bool hadText, Func<bool, Task<bool>> boxHas)
    {
        const int Between = 30; // The game misses keys that come too soon.
        INPUT[] Tap(ushort key) => [Key(key), Key(key, up: true)];
        INPUT[] altUp = [Key(VK_LMENU, up: true), Key(VK_RMENU, up: true)];
        // On some keyboards the right Alt takes Ctrl with it, so Ctrl goes down after it.
        async Task WithControl(params ushort[] keys)
        {
            try
            {
                if (IsDown(VK_SHIFT)) Send([Key(VK_SHIFT, up: true)]);
                foreach (var key in keys)
                {
                    Send([.. IsDown(VK_MENU) ? altUp : [], Key(VK_CONTROL), .. Tap(key)]);
                    await Task.Delay(Between);
                }
            }
            finally { Send([Key(VK_CONTROL, up: true)]); }
            await Task.Delay(Between);
        }

        await WithControl(VK_F, VK_A);
        if (hadText || !paste)
        {
            Send([.. Tap(VK_BACK)]);
            if (!await boxHas(false)) return false;
        }
        if (paste)
        {
            await WithControl(VK_V);
            if (!await boxHas(true))
            {
                await WithControl(VK_A);
                Send([.. Tap(VK_BACK)]);
                return false;
            }
        }
        // In one go with Enter, so nothing can come between.
        Send([.. altUp, .. Tap(VK_RETURN)]);
        return true;
    }

    /// Tells every program that a key is up, also when the player still holds it.
    public static void Release(Keys key)
    {
        var up = new[] { Key((ushort)key, up: true) };
        // When Windows refuses, all is as if this was never tried.
        _ = SendInput(1, up, Marshal.SizeOf<INPUT>());
    }

    private static INPUT Key(ushort key, bool up = false) =>
        new() { Type = 1, Keyboard = new() { Key = key, Scan = (ushort)MapVirtualKey(key, 0), Flags = (up ? 2u : 0) | (key == VK_RMENU ? 1u : 0) } };

    private static void Send(List<INPUT> keys)
    {
        if (keys.Count > 0 && SendInput(keys.Count, [.. keys], Marshal.SizeOf<INPUT>()) != keys.Count) throw new Win32Exception("Windows blocked the keys for the game.");
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")] public static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point point);
    public static nint WindowAt(Point point) => WindowFromPoint(point);

    public static nint FrontWindow => GetForegroundWindow();
    public static bool IsInFront(nint window) => GetForegroundWindow() == window;

    /// Gives a window the keyboard. Windows can refuse that to a program the player has not just clicked, unless
    /// it shares its input with the one in front.
    public static void BringToFront(nint window)
    {
        SetForegroundWindow(window);
        if (IsInFront(window)) return;
        uint mine = GetCurrentThreadId(), theirs = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        if (theirs == 0 || !AttachThreadInput(mine, theirs, true)) return;
        SetForegroundWindow(window);
        AttachThreadInput(mine, theirs, false);
    }

    private static uint lastProcess;
    private static bool lastWasGame;

    /// The game's picture area on the screen, or null when the game is not in front.
    public static Rectangle? GameArea()
    {
        var window = GetForegroundWindow();
        if (window == 0) return null;
        GetWindowThreadProcessId(window, out uint process);
        if (process != lastProcess)
        {
            lastProcess = process;
            try
            {
                using var p = System.Diagnostics.Process.GetProcessById((int)process);
                lastWasGame = p.ProcessName.StartsWith("PathOfExile", StringComparison.OrdinalIgnoreCase);
            }
            catch (ArgumentException) { lastWasGame = false; }
        }
        if (!lastWasGame || !GetClientRect(window, out var r) || r.Right < 200 || r.Bottom < 200) return null;
        var corner = Point.Empty;
        ClientToScreen(window, ref corner);
        return new Rectangle(corner, new Size(r.Right, r.Bottom));
    }

    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint window, uint how);

    /// Leaves a window out of pictures of the screen, or no longer; the player sees it all the time. Takes a frame to work.
    public static bool HideFromPictures(nint window, bool hide) => SetWindowDisplayAffinity(window, hide ? 0x11u : 0);

    [DllImport("user32.dll")] public static extern bool PrintWindow(nint window, nint target, int flags);

    public static bool GameRunning => System.Diagnostics.Process.GetProcesses()
        .Any(p => { using (p) return p.ProcessName.StartsWith("PathOfExile", StringComparison.OrdinalIgnoreCase); });

    public static void SetLayeredPicture(nint window, Bitmap picture, Point position)
    {
        nint screen = GetDC(0), memory = CreateCompatibleDC(screen), bitmap = picture.GetHbitmap(Color.FromArgb(0)), old = SelectObject(memory, bitmap);
        try
        {
            var size = picture.Size;
            var zero = Point.Empty;
            var blend = new BLENDFUNCTION { Alpha = 255, Format = 1 };
            if (!UpdateLayeredWindow(window, screen, ref position, ref size, memory, ref zero, 0, ref blend, 2))
                throw new Win32Exception();
        }
        finally
        {
            SelectObject(memory, old);
            DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(0, screen);
        }
    }
}
