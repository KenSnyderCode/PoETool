using System.Reflection;

namespace PoETool;

/// Builds the windows as Windows does on a screen with another scale, which this PC need not have. Windows Forms asks for the scale
/// once and keeps it, so that is changed here; the fonts, which Windows would enlarge, are enlarged by hand.
static class ScaleTest
{
    private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    public static int Run(string folder, string game, string font)
    {
        Directory.CreateDirectory(folder);
        Application.EnableVisualStyles();
        var log = new List<string>();
        _ = new Control(); // Loads what is changed below.
        var system = AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name!.StartsWith("System.")).Select(a => a.GetType("System.Windows.Forms.ScaleHelper")).OfType<Type>().First()
            .GetFields(Any).First(f => f.Name.Contains("InitialSystemDpi"));
        var own = typeof(Control).GetProperty("DeviceDpiInternal", Any)!;
        var normal = new Dictionary<string, List<Rectangle>>();
        foreach (int percent in new[] { 100, 125, 150, 200 })
        {
            int dpi = 96 * percent / 100;
            float k = percent / 100f;
            void Check(string what, bool ok) => log.Add($"{(ok ? "ok   " : "WRONG")} {percent}% {what}");
            foreach (var name in new[] { "settings", "intro" })
            {
                system.SetValue(null, dpi);
                var settings = new Settings();
                var filter = new FilterUpdater(settings);
                if (Directory.Exists(game)) { FilterUpdater.GameFolder = game; filter.TurnOn(); }
                using DarkWindow window = name == "intro" ? new IntroWindow(true, "Ctrl + B", font) { Hidden = true }
                    : new SettingsWindow([(Hotkey.ForCraft(settings), App.CraftLabel), (Hotkey.ForPrices(settings), App.PriceLabel), (Hotkey.ForMarket(settings), App.MarketLabel)], Hotkey.ForJewels(settings), settings, filter, new Updater(), new TradeBrowser(), font) { Hidden = true };
                // Not the window and the parts that fill it: those stop at the size of the screen.
                List<Rectangle> Parts() => [.. All(window).Where(c => c is Button or CheckBox or System.Windows.Forms.Label).Where(c => c.Parent is not SoundsPanel).Select(c => c.Bounds)];
                bool Are(float large) => Parts().Zip(normal[name]).All(p => Math.Abs(p.First.Width - p.Second.Width * large) <= 2 && Math.Abs(p.First.Height - p.Second.Height * large) <= 2
                    && Math.Abs(p.First.X - p.Second.X * large) <= 2 && Math.Abs(p.First.Y - p.Second.Y * large) <= 2);
                if (percent == 100) normal[name] = Parts();
                Check($"{name}: {Parts().Count} parts are {k}x as large, {window.ClientSize}", Are(k));
                var sizes = All(window).Prepend(window).ToDictionary(c => c, c => c.Font.Size);
                // This screen has another scale than it was made for.
                window.Show();
                Check($"{name}: on a screen at 100% they are as there, {window.ClientSize}", Are(1));
                // And pictures of it, as if this screen had that scale.
                void Enlarge()
                {
                    foreach (var c in All(window).Prepend(window)) { own.SetValue(c, dpi); c.Font = new Font(c.Font.FontFamily, sizes[c] * k, c.Font.Style, c.Font.Unit); }
                }
                system.SetValue(null, 96); // Else some of the text is enlarged twice.
                window.MinimumSize = Size.Empty;
                Enlarge();
                window.PerformAutoScale();
                Check($"{name}: and back, {window.ClientSize}", Are(k));
                Program.Photograph(window, Path.Combine(folder, $"{name}{percent}.png"));
                if (window is not SettingsWindow main) continue;
                main.ShowSounds(true);
                Enlarge();
                main.ShowSounds(true);
                Program.Photograph(window, Path.Combine(folder, $"sounds{percent}.png"));
                main.Size = new(main.Width * 5 / 4, main.Height * 3 / 5);
                Program.Photograph(window, Path.Combine(folder, $"wide{percent}.png"));
                main.Size = new(1, 1);
                Program.Photograph(window, Path.Combine(folder, $"small{percent}.png"));
                main.ShowChanges(true);
                Enlarge();
                main.ShowChanges(true);
                Program.Photograph(window, Path.Combine(folder, $"changes{percent}.png"));
                main.ShowChanges(false);
                Check($"closing the list gives the first width back: {main.ClientSize.Width}", Math.Abs(main.ClientSize.Width - 440 * k) <= 2);
            }
        }
        File.WriteAllLines(Path.Combine(folder, "scale.txt"), log);
        return 0;
    }

    private static IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => All(x).Prepend(x));
}
