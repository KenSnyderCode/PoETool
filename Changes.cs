using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace PoETool;

/// What changed in each version, newest first, from CHANGELOG.md.
static partial class Changes
{
    public record Entry(Version Version, string Date, List<string> Lines);

    public static List<Entry> Read(string text)
    {
        var all = new List<Entry>();
        foreach (var line in text.Split('\n').Select(l => l.TrimEnd()))
            if (Head().Match(line) is { Success: true } head) all.Add(new(Version.Parse(head.Groups[1].Value), head.Groups[2].Value, []));
            else if (line.StartsWith("- ") && all.Count > 0) all[^1].Lines.Add(line[2..]);
        return all;
    }

    /// Those that came with this copy.
    public static List<Entry> Own()
    {
        try { return Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "CHANGELOG.md"))); }
        catch (IOException) { return []; }
    }

    [GeneratedRegex(@"^## (\d+\.\d+\.\d+) \((.+)\)$")] private static partial Regex Head();
}

/// Text to read and scroll, without a cursor in it.
class ChangesBox : RichTextBox
{
    private readonly Font head = new("Segoe UI Semibold", 11), plain = new("Segoe UI", 9.75f), space = new("Segoe UI", 5);

    public ChangesBox()
    {
        ReadOnly = true;
        BorderStyle = BorderStyle.None;
        ScrollBars = RichTextBoxScrollBars.Vertical;
        TabStop = false;
        DetectUrls = false;
        Cursor = Cursors.Default;
    }

    public void Show(List<Changes.Entry> entries, Version have, Color gold, Color soft, Color dim)
    {
        Clear();
        void Add(string text, Font font, Color color, int indent = 0, int hanging = 0)
        {
            Select(TextLength, 0);
            (SelectionFont, SelectionColor, SelectionIndent, SelectionHangingIndent) = (font, color, indent, hanging);
            AppendText(text);
        }
        int bullet = LogicalToDeviceUnits(14);
        foreach (var entry in entries)
        {
            Add(entry.Version.ToString(), head, gold);
            Add("   " + (entry.Version > have ? "ready to install" : entry.Version == have ? entry.Date + ", the one you have" : entry.Date) + "\n", plain, dim);
            SelectionTabs = [bullet];
            foreach (var line in entry.Lines) { Add("•\t" + line + "\n", plain, soft, 0, bullet); }
            Add("\n", space, dim);
        }
        Select(0, 0);
        ScrollToCaret();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _ = SetWindowTheme(Handle, "DarkMode_Explorer", null);
    }

    /// Nothing is typed here, so no cursor blinks.
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        const int SetFocus = 0x7, Paint = 0xF, MouseDown = 0x201;
        if (m.Msg is SetFocus or Paint or MouseDown) HideCaret(Handle);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) { head.Dispose(); plain.Dispose(); space.Dispose(); }
    }

    [DllImport("user32.dll")] private static extern bool HideCaret(nint window);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] private static extern int SetWindowTheme(nint window, string name, string? list);
}
