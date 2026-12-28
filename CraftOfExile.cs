using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace PoETool;

/// Copies the item under the mouse with the game's own copy keys and opens it in Craft of Exile.
static partial class CraftOfExile
{
    /// The new site: its crafting page has the emulator, and it imports the item from the link.
    private const string Site = "https://beta.craftofexile.com/?game=poe2&eimport=";
    private const int CopyTimeout = 800, CopyPoll = 15;
    /// Windows' own way to open a link cuts it off a little above 2,000 characters.
    private const int LongestShellLink = 2000;

    [GeneratedRegex(@"^Rarity: (\w+)", RegexOptions.Multiline)]
    private static partial Regex Rarity();

    /// Implicits the site does not know; it then stops with a warning instead of importing. They come with
    /// the base, so they don't matter for crafting.
    [GeneratedRegex(@"^(50% reduced Projectile Range|Loads an additional bolt)\n", RegexOptions.Multiline)]
    private static partial Regex UnknownImplicits();

    /// An "{ Implicit Modifier }" heading with nothing left under it.
    [GeneratedRegex(@"^\{ Implicit Modifier[^\n]*\}\n(?=--------|\{)", RegexOptions.Multiline)]
    private static partial Regex EmptyImplicit();

    /// Null when it worked, otherwise what to tell the player. Needs the interface thread, for the clipboard.
    public static async Task<string?> OpenItemUnderMouse()
    {
        var (text, missing) = await CopyItemUnderMouse();
        if ((missing ?? Problem(text)) is { } problem) return problem;
        OpenLink(Link(text));
        return null;
    }

    /// The text of the item, or what to tell the player. `whileAltIsDown` runs before the keys are released.
    public static async Task<(string Text, string? Problem)> CopyItemUnderMouse(Func<Task>? whileAltIsDown = null)
    {
        var (text, problem) = await Copy(needsAlt, whileAltIsDown);
        if (problem is not null || needsAlt || !LacksDetails(text)) return (text, problem);
        // This game wants Alt for the modifiers' details. From now on it gets it at once.
        var second = await Copy(true, null);
        if (second.Problem is not null) return (text, null);
        needsAlt = !LacksDetails(second.Text);
        return second;
    }

    /// Whether Ctrl+C alone gave a text without the modifiers' details.
    private static bool needsAlt;

    /// No "{ Prefix Modifier ... }" on an item that must have some.
    private static bool LacksDetails(string item) =>
        Rarity().Match(item).Groups[1].Value is "Magic" or "Rare" && !item.Contains("\n{ ") && !item.Contains("\nUnidentified");

    private static async Task<(string Text, string? Problem)> Copy(bool withAlt, Func<Task>? whileAltIsDown)
    {
        uint before = Native.GetClipboardSequenceNumber();
        await Native.PressCopy(withAlt, whileAltIsDown);
        for (int waited = 0; Native.GetClipboardSequenceNumber() == before; waited += CopyPoll)
        {
            if (waited >= CopyTimeout) return ("", "No item copied. Is the mouse on an item?");
            await Task.Delay(CopyPoll);
        }
        return (await ReadClipboard(), null);
    }

    public static string? Problem(string item)
    {
        if (!item.StartsWith("Item Class:")) return "That is not an item, or the game is not in English.";
        return Rarity().Match(item).Groups[1].Value is "Normal" or "Magic" or "Rare" ? null : "Only normal, magic and rare items can be crafted.";
    }

    public static string Link(string item)
    {
        var text = UnknownImplicits().Replace(item.ReplaceLineEndings("\n").Trim(), "");
        return Site + Uri.EscapeDataString(EmptyImplicit().Replace(text, "").Replace("--------\n--------\n", "--------\n"));
    }

    private static async Task<string> ReadClipboard()
    {
        // Another program can have the clipboard open for a moment.
        for (int attempt = 0; ; attempt++)
        {
            try { return Clipboard.GetText(); }
            catch (ExternalException) when (attempt < 10) { }
            await Task.Delay(20);
        }
    }

    public static void OpenLink(string link)
    {
        if (link.Length > LongestShellLink && Browser() is { } browser)
        {
            // Every character that means something on a command line is escaped in the link.
            Process.Start(new ProcessStartInfo(browser, $"\"{link}\"") { UseShellExecute = false })?.Dispose();
            return;
        }
        Process.Start(new ProcessStartInfo(link) { UseShellExecute = true })?.Dispose();
    }

    /// The program of the default browser.
    public static string? Browser()
    {
        const int IsProtocol = 0x1000, Executable = 2;
        var path = new StringBuilder(1024);
        int size = path.Capacity;
        return AssocQueryString(IsProtocol, Executable, "https", null, path, ref size) == 0 && File.Exists(path.ToString()) ? path.ToString() : null;
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryString(int flags, int what, string association, string? extra, StringBuilder result, ref int size);
}
