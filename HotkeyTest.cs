using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PoETool;

/// Watches the keyboard in the two ways a game can, while a hotkey is pressed and held: the presses themselves (raw input),
/// which Windows keeps back for a hotkey, and whether a key is down now, which it does not.
class HotkeyTest : NativeWindow
{
    private readonly List<(double At, bool Up)> seen = [];
    private readonly Stopwatch clock = Stopwatch.StartNew();

    public static List<string> Run()
    {
        var test = new HotkeyTest();
        test.CreateHandle(new CreateParams());
        const int Always = 0x100, Keyboard = 6;
        RegisterRawInputDevices([new() { Page = 1, Usage = Keyboard, Flags = Always, Target = test.Handle }], 1, Marshal.SizeOf<Device>());
        int pressed = 0;
        using var hotkey = new Hotkey("F23", Keys.F23, _ => { });
        hotkey.Pressed += () => pressed++;
        var lines = new List<string>();
        void Check(string what, bool good) => lines.Add((good ? "ok     " : "WRONG  ") + what);
        Check("registers F23", hotkey.SetActive(true));
        void Wait(int ms) { var until = Stopwatch.StartNew(); while (until.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(1); } }

        // Every millisecond or so, whether it is down: how long in all, and for how long at a time.
        double all = 0, longest = 0;
        bool stop = false, held = false;
        var poll = new Thread(() =>
        {
            double since = -1, before = 0;
            while (!Volatile.Read(ref stop))
            {
                double now = test.clock.Elapsed.TotalMilliseconds;
                bool down = (GetAsyncKeyState(0x86) & 0x8000) != 0;
                // Shift, Ctrl or a Windows key that the person at the keyboard holds makes it another combination.
                held |= new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C }.Any(key => (GetAsyncKeyState(key) & 0x8000) != 0);
                if (down && since < 0) since = now;
                if (down && since < now) { all += now - Math.Max(since, before); longest = Math.Max(longest, now - since); }
                if (!down) since = -1;
                before = now;
                Thread.Sleep(1);
            }
        });
        poll.Start();

        // Held: the keyboard repeats it after a while.
        keybd_event(0x86, 0, 0, 0);
        Wait(400);
        for (int i = 0; i < 6; i++) { keybd_event(0x86, 0, 0, 0); Wait(33); }
        keybd_event(0x86, 0, 2, 0);
        Wait(50);
        Check($"a game does not get the presses: {test.seen.Count(s => !s.Up)}", !test.seen.Any(s => !s.Up));
        Check($"held for 600 ms, the key was down for {all:0} ms, and for {longest:0} ms at a time", longest < 25);
        Check($"the hotkey does its work once: {pressed}", pressed == 1);
        Wait(900);
        keybd_event(0x86, 0, 0, 0);
        keybd_event(0x86, 0, 2, 0);
        Wait(50);
        Volatile.Write(ref stop, true);
        poll.Join();
        Check($"and again when it is pressed again: {pressed}", pressed == 2);
        test.DestroyHandle();
        if (Volatile.Read(ref held)) lines.Add("       somebody held Shift, Ctrl, Alt or Windows meanwhile, so this says nothing");
        return lines;
    }

    protected override void WndProc(ref Message m)
    {
        const int Input = 0xFF, Read = 0x10000003;
        if (m.Msg == Input)
        {
            int size = Marshal.SizeOf<Raw>();
            if (GetRawInputData(m.LParam, Read, out var raw, ref size, Marshal.SizeOf<Header>()) > 0 && raw.Key == 0x86) seen.Add((clock.Elapsed.TotalMilliseconds, (raw.Flags & 1) != 0));
        }
        base.WndProc(ref m);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Device { public ushort Page, Usage; public int Flags; public nint Target; }
    [StructLayout(LayoutKind.Sequential)] private struct Header { public int Type, Size; public nint Device, Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct Raw { public Header Header; public ushort Scan, Flags, Reserved, Key; public uint Message, Extra; public ulong Room; }
    [DllImport("user32.dll")] private static extern bool RegisterRawInputDevices(Device[] devices, int count, int size);
    [DllImport("user32.dll")] private static extern int GetRawInputData(nint input, int what, out Raw data, ref int size, int header);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, int flags, nint extra);
}
