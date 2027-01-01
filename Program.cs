using System.Diagnostics;
using System.Drawing.Imaging;

namespace PoETool;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        var home = AppContext.BaseDirectory;
        var reader = new TooltipReader(Weights.Load(Path.Combine(home, "data", "weights.json")));
        var font = Path.Combine(home, "assets", "MateSC-Regular.ttf");
        using var painter = new LabelPainter(font);

        // PoETool --image in.png out.png: runs on a saved picture and writes out.png and out.png.txt.
        // With folders instead of files, runs on every png in the first one.
        if (args is ["--image", var input, var output])
        {
            var inputs = Directory.Exists(input) ? Directory.GetFiles(input, "*.png") : [input];
            foreach (var path in inputs)
            {
                var target = Directory.Exists(input) ? Path.Combine(Directory.CreateDirectory(output).FullName, Path.GetFileName(path)) : output;
                using var file = new Bitmap(path);
                using var picture = new Bitmap(file.Width, file.Height, PixelFormat.Format32bppPArgb);
                using (var g = Graphics.FromImage(picture)) g.DrawImage(file, new Rectangle(0, 0, file.Width, file.Height));
                var stages = new List<string>();
                var clock = Stopwatch.StartNew();
                var result = reader.Read(picture, labels => stages.Add(
                    $"{clock.ElapsedMilliseconds,4} ms  shown: {labels.Count(l => l.State == LabelState.Working)} dots, {labels.Count(l => l.State == LabelState.Done)} numbers"));
                using (var g = Graphics.FromImage(picture)) painter.Paint(g, result.Labels, 0.3);
                picture.Save(target);
                File.WriteAllLines(target + ".txt", result.Log.Concat(stages));
                GC.Collect();
            }
            return 0;
        }

        // PoETool --frames in.png folder: the first half second of the overlay as pictures, to judge the animation.
        if (args is ["--frames", var still, var folder])
        {
            using var file = new Bitmap(still);
            using var picture = new Bitmap(file.Width, file.Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(picture)) g.DrawImage(file, new Rectangle(0, 0, file.Width, file.Height));
            var steps = new List<List<Label>>();
            reader.Read(picture, steps.Add);
            Directory.CreateDirectory(folder);
            for (int i = 0; i < 30; i++)
            {
                using var frame = (Bitmap)picture.Clone();
                using (var g = Graphics.FromImage(frame)) painter.Paint(g, steps[i < 24 ? 0 : ^1], i / 30.0);
                frame.Save(Path.Combine(folder, $"{i:00}.png"));
            }
            return 0;
        }

        // PoETool --items folder out.txt: checks copied item texts, see SelfTest.Items.
        if (args is ["--items", var texts, var results])
        {
            File.WriteAllLines(results, SelfTest.Items(Path.Combine(home, "data", "weights.json"), texts));
            return 0;
        }

        // PoETool --craft item.txt out.txt: the Craft of Exile link for a copied item, without opening it.
        if (args is ["--craft", var item, var link])
        {
            var text = File.ReadAllText(item);
            File.WriteAllText(link, CraftOfExile.Problem(text) ?? CraftOfExile.Link(text));
            return 0;
        }

        if (PriceTest.Run(args, home, font) is { } done) return done;

        // PoETool --selftest out.txt: writes every tier as the game would and checks it is recognised.
        if (args is ["--selftest", var report])
        {
            var problems = SelfTest.Run(Path.Combine(home, "data", "weights.json"));
            SelfTest.ShowOffScreen(painter);
            File.WriteAllLines(report, problems);
            return problems.Count(p => p.StartsWith("WRONG")) == 0 ? 0 : 1;
        }

        // PoETool --filter in.filter out.filter [10]: makes the loot filter and lists every move in out.filter.txt.
        // With a number, uniques worth less than that many exalted are hidden.
        if (args is ["--filter", var original, var made, .. var least])
        {
            var prices = Prices.Parse(File.ReadAllText(Path.Combine(home, "data", "prices.json")));
            var name = Path.GetFileNameWithoutExtension(original);
            var (text, moves) = LootFilter.Build(File.ReadAllText(original), name, prices, FilterUpdater.Levels.First(l => l.File == name).Best, least is [var from] ? int.Parse(from) : 0);
            File.WriteAllText(made, text);
            File.WriteAllLines(made + ".txt", moves.OrderBy(m => m.Group).ThenByDescending(m => m.Value)
                .Select(m => $"{m.Group}: {m.Item}, {m.Value} ex, {m.From} -> {m.To}"));
            return 0;
        }

        // PoETool --window out.png [folder]: a picture of the settings window, optionally after getting the
        // filters, with the folder in place of the game's.
        if (args is ["--window", var shot, .. var instead])
        {
            var settings = Settings.Load();
            var filters = new FilterUpdater(settings);
            if (instead is [var gameFolder])
            {
                FilterUpdater.GameFolder = gameFolder;
                filters.TurnOn();
                filters.Update().GetAwaiter().GetResult();
            }
            Application.EnableVisualStyles();
            var hotkeys = new List<(Hotkey, string)> { (Hotkey.ForCraft(settings), App.CraftLabel), (Hotkey.ForPrices(settings), App.PriceLabel), (Hotkey.ForMarket(settings), App.MarketLabel) };
            var updater = new Updater();
            try { updater.Check().GetAwaiter().GetResult(); } catch (HttpRequestException) { }
            using var window = new SettingsWindow(hotkeys, Hotkey.ForJewels(settings), settings, filters, updater, new TradeBrowser(), font) { Hidden = true };
            Photograph(window, shot);
            // The same with the list of changes.
            window.ShowChanges(true);
            Photograph(window, Path.ChangeExtension(shot, ".changes.png"));
            window.ShowSounds(true);
            Photograph(window, Path.ChangeExtension(shot, ".sounds.png"));
            window.ShowSounds(false);
            Photograph(window, Path.ChangeExtension(shot, ".after.png"));
            return 0;
        }

        // PoETool --scale folder game: the windows as they are when Windows is set to 100, 125, 150 and 200%, and at other sizes.
        // `game` is a folder in place of the game's, for the filters.
        if (args is ["--scale", var scaled, var pretend]) return ScaleTest.Run(scaled, pretend, font);

        // PoETool --update out.txt: looks for a newer version, gets it and checks it, without starting it.
        if (args is ["--update", var found])
        {
            var updater = new Updater();
            var log = new List<string> { $"this is {Updater.Current}" };
            try
            {
                updater.Check().GetAwaiter().GetResult();
                log.Add($"newer: {updater.Newer?.ToString() ?? "none"}");
                log.Add($"changes: {(updater.NewerChanges is { } c ? string.Join(", ", c.Select(v => v.Version)) : "none")}");
                if (updater.Newer is not null) log.Add(updater.Download().GetAwaiter().GetResult());
            }
            catch (Exception e) { log.Add($"WRONG {e.GetType().Name}: {e.Message}"); }
            File.WriteAllLines(found, log);
            return 0;
        }

        // PoETool --intro out.png first|again: a picture of the introduction.
        if (args is ["--intro", var introShot, var when])
        {
            Application.EnableVisualStyles();
            using var window = new IntroWindow(when == "first", "Ctrl + B", font) { Hidden = true };
            Photograph(window, introShot);
            return 0;
        }

        if (args is [Installation.RemoveArgument, .. var how])
        {
            if (how is [Installation.QuietArgument] || MessageBox.Show("Remove PoETool from this PC? The loot filters it made stay in the game.", "PoETool", MessageBoxButtons.YesNo) == DialogResult.Yes) Installation.Remove();
            return 0;
        }
        if (args is [] && Installation.IsNeeded)
        {
            try { Installation.Install(); }
            catch (Exception e)
            {
                MessageBox.Show("PoETool could not be set up. " + e.Message, "PoETool", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            }
            return 0;
        }

        using var once = new Mutex(true, Installation.Name, out bool first);
        // Starting it again shows the window of the copy that is running.
        using var showWindow = new EventWaitHandle(false, EventResetMode.AutoReset, Installation.Name + ".Show");
        if (!first)
        {
            if (args is not [Startup.Quiet]) showWindow.Set();
            return 0;
        }
        Application.EnableVisualStyles();
        using var app = new App(reader, painter, font, args is [Startup.Quiet]);
        ThreadPool.RegisterWaitForSingleObject(showWindow, (_, _) => app.ShowWindowFromAnyThread(), null, Timeout.Infinite, false);
        Application.Run(app);
        return 0;
    }

    public static void Photograph(Form window, string path)
    {
        window.Show();
        // Its parts draw themselves one after another.
        for (int i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(10); }
        using var image = new Bitmap(window.Width, window.Height);
        using (var g = Graphics.FromImage(image))
        {
            Native.PrintWindow(window.Handle, g.GetHdc(), 2);
            g.ReleaseHdc();
        }
        image.Save(path);
    }
}

/// Tray icon, the Alt loop (one Alt press, one look at the screen) and the hotkeys.
/// A hotkey sends the game one copy per press, and a click on a search for the stash fills in its search box;
/// nothing else is ever sent to it.
/// The game pins the tooltip while Alt is held, so the numbers stay until Alt is released.
class App : ApplicationContext
{
    /// Time for the game to draw its detailed tooltip after Alt goes down.
    private const int TooltipDelay = 90;
    /// How many reads the debug folder holds.
    private const int KeptReads = 20;
    public const string CraftLabel = "Open item in Craft of Exile", PriceLabel = "Price check an item", MarketLabel = "Currency prices", JewelLabel = "Timeless jewels";

    private readonly TooltipReader reader;
    private readonly OverlayWindow overlay;
    private readonly NotifyIcon tray;
    private readonly Settings settings = Settings.Load();
    private readonly Hotkey hotkey, priceKeys, marketKeys, jewelKeys;
    private readonly PriceCheck prices;
    private readonly TradeBrowser browser = new();
    private readonly StashHelper stash;
    private readonly RitualHelper ritual;
    private readonly RuneHelper runes;
    private readonly ExchangeHelper exchange;
    /// Every hotkey and what it does, for the settings window.
    private readonly List<(Hotkey Hotkey, string What)> hotkeys = [];
    private readonly Updater updater = new();
    private readonly ToolStripMenuItem updateItem = new() { Visible = false };
    private readonly FilterUpdater filter;
    private readonly System.Windows.Forms.Timer hourly = new() { Interval = 60 * 60 * 1000 };
    private readonly string font;
    private SettingsWindow? window;
    private IntroWindow? intro;
    private bool copying;
    /// While the price check takes its picture of the item, our own numbers have to stay away.
    private bool keepClear;
    /// Keys the player has been told are taken, to say it once.
    private readonly HashSet<Keys> takenKeys = [];
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 15 };
    /// The current Alt press; null while Alt is up.
    private CancellationTokenSource? press;

    public App(TooltipReader reader, LabelPainter painter, string font, bool quiet)
    {
        this.font = font;
        hotkey = Hotkey.ForCraft(settings);
        filter = new FilterUpdater(settings);
        this.reader = reader;
        overlay = new OverlayWindow(painter);
        _ = overlay.Handle;
        var menu = new ContextMenuStrip();
        var built = File.GetLastWriteTime(Environment.ProcessPath!);
        menu.Items.Add(new ToolStripMenuItem($"PoETool {Updater.Current}, built {built:MMM d, HH:mm}") { Enabled = false });
        updateItem.Click += (_, _) => InstallUpdate();
        menu.Items.Add(updateItem);
        menu.Items.Add("Settings", null, (_, _) => ShowWindow());
        menu.Items.Add("Open debug folder", null, (_, _) => Process.Start("explorer.exe", DebugFolder));
        menu.Items.Add("Quit", null, (_, _) => ExitThread());
        tray = new NotifyIcon { Icon = Installation.Icon, Text = "PoETool: hold Alt over an item", ContextMenuStrip = menu, Visible = true };
        tray.DoubleClick += (_, _) => ShowWindow();
        hotkey.Pressed += OpenCraftOfExile;
        hotkeys.Add((hotkey, CraftLabel));
        priceKeys = Hotkey.ForPrices(settings);
        priceKeys.Pressed += CheckPrice;
        hotkeys.Add((priceKeys, PriceLabel));
        prices = new PriceCheck(AppContext.BaseDirectory, font, settings, browser, Say);
        stash = new StashHelper(settings, font, Say, prices);
        marketKeys = Hotkey.ForMarket(settings);
        marketKeys.Pressed += OpenMarket;
        hotkeys.Add((marketKeys, MarketLabel));
        jewelKeys = Hotkey.ForJewels(settings);
        jewelKeys.Pressed += OpenJewels;
        exchange = new ExchangeHelper(font, settings, () => marketKeys.Keys == Keys.None ? "" : Hotkey.Name(marketKeys.Keys), OpenMarket);
        var logos = new Lazy<CurrencyPictures>(() => new(TradeData.Load(Path.Combine(AppContext.BaseDirectory, "data", "trade.json")).Currencies, Path.Combine(Installation.Home, "currency")));
        ritual = new RitualHelper(AppContext.BaseDirectory, font, settings, logos);
        runes = new RuneHelper(font, settings, logos);
        timer.Tick += (_, _) => Tick();
        timer.Start();
        hourly.Tick += (_, _) => { UpdateFilter(); CheckForUpdate(); };
        hourly.Start();
        Startup.KeepPath();
        if (!settings.SeenIntro) ShowIntro();
        else if (!quiet) ShowWindow();
        UpdateFilter();
        CheckForUpdate();
    }

    public void ShowWindowFromAnyThread() => overlay.BeginInvoke(ShowWindow);

    private void ShowWindow()
    {
        if (window is null)
        {
            window = new SettingsWindow(hotkeys, jewelKeys, settings, filter, updater, browser, font);
            window.QuitPressed += ExitThread;
            window.IntroPressed += ShowIntro;
            window.UpdatePressed += InstallUpdate;
            window.FormClosed += (_, _) => window = null;
            window.Show();
        }
        window.Activate();
    }

    /// The first time it sets things up; after that it only explains.
    private void ShowIntro()
    {
        if (intro is null)
        {
            bool first = !settings.SeenIntro;
            intro = new IntroWindow(first, hotkey.Keys == Keys.None ? "" : Hotkey.Name(hotkey.Keys).Replace("+", " + "), font);
            intro.Started += (filters, startup) =>
            {
                if (startup) Startup.Set(true);
                if (!filters || filter.IsOn) return;
                filter.TurnOn();
                UpdateFilter();
            };
            intro.FormClosed += (_, _) =>
            {
                intro = null;
                if (!first) return;
                settings.SeenIntro = true;
                settings.Save();
                ShowWindow();
            };
            intro.Show();
        }
        intro.Activate();
    }

    private void Tick()
    {
        var game = Native.GameArea();
        foreach (var (keys, _) in hotkeys)
            if (!keys.SetActive(game is not null) && takenKeys.Add(keys.Keys))
            {
                window?.ShowTaken(keys);
                Say($"{Hotkey.Name(keys.Keys)} is used by another program. Double-click this icon to pick other keys.");
            }
        // Only while the player wants to try things out.
        if (!jewelKeys.SetActive(game is not null && Experimental.Any && settings.Experiments) && takenKeys.Add(jewelKeys.Keys))
        {
            window?.ShowTaken(jewelKeys);
            Say($"{Hotkey.Name(jewelKeys.Keys)} is used by another program. Double-click this icon to pick other keys.");
        }
        stash.Follow(game);
        ritual.Follow(game);
        runes.Follow(game);
        exchange.Follow(game);
        prices.Follow(game);
        if (!Native.AltHeld || keepClear) game = null;
        if (game is null)
        {
            if (press is null) return;
            press.Cancel();
            press = null;
            overlay.HideLabels();
        }
        else if (press is null)
        {
            press = new CancellationTokenSource();
            _ = Look(press.Token, game.Value);
        }
    }

    private async void UpdateFilter()
    {
        try
        {
            bool changed = await filter.Update();
            window?.ShowFilter();
            if (changed && Native.GameRunning)
                tray.ShowBalloonTip(4000, "PoETool", "New loot prices are ready. They load when you next go through character select, or type /reloaditemfilter in chat.", ToolTipIcon.Info);
        }
        catch (Exception e) { Say(e.Message); }
    }

    /// Only tells the player. Nothing is downloaded until they ask for it.
    private async void CheckForUpdate()
    {
        try { await updater.CheckDaily(); }
        catch (Exception) { return; } // Without internet there is nothing to tell.
        if (updater.Newer is not { } newer) return;
        updateItem.Text = $"Update to {newer}";
        updateItem.Visible = true;
        window?.ShowUpdate();
        // Said once for each version, and never over the game.
        if (window is not null || Native.GameRunning || settings.ToldVersion == newer.ToString()) return;
        settings.ToldVersion = newer.ToString();
        settings.Save();
        tray.ShowBalloonTip(4000, "PoETool", $"Version {newer} is ready. Double-click this icon if you want it.", ToolTipIcon.Info);
    }

    /// The new version puts itself in place of this one and starts.
    private async void InstallUpdate()
    {
        if (updater.Busy) return;
        try
        {
            var download = updater.Download();
            window?.ShowUpdate();
            Updater.Start(await download);
            ExitThread();
        }
        catch (Exception e)
        {
            window?.ShowUpdate();
            Say("Could not update, so this version stays. " + e.Message);
        }
    }

    private void Say(string message) => tray.ShowBalloonTip(4000, "PoETool", message, ToolTipIcon.Warning);

    private async void OpenCraftOfExile()
    {
        if (copying || Native.GameArea() is null) return;
        copying = true;
        try
        {
            if (await CraftOfExile.OpenItemUnderMouse() is { } problem) Say(problem);
        }
        catch (Exception e) { Say(e.Message); }
        finally { copying = false; }
    }

    private void OpenMarket() => OpenList(() => prices.OpenMarket(marketKeys.Keys));
    private void OpenJewels() => OpenList(() => prices.OpenJewels(jewelKeys.Keys));

    private async void OpenList(Func<Task> open)
    {
        if (copying) return;
        copying = keepClear = true;
        try
        {
            // The hotkey has Alt in it, and the numbers on an item would stay under the list.
            if (press is not null) Tick();
            await open();
        }
        catch (Exception e) { Say(e.Message); }
        finally { copying = keepClear = false; }
    }

    private async void CheckPrice()
    {
        if (copying) return;
        copying = keepClear = true;
        try
        {
            if (press is not null)
            {
                Tick();
                await Task.Delay(30); // Until the numbers are really gone from the screen.
            }
            if (await prices.Open(priceKeys.Keys) is { } problem) Say(problem);
        }
        catch (Exception e) { Say(e.Message); }
        finally { copying = keepClear = false; }
    }

    private async Task Look(CancellationToken released, Rectangle game)
    {
        try
        {
            using var picture = new Bitmap(game.Width, game.Height, PixelFormat.Format32bppPArgb);
            // There are tooltips in the price checks too.
            using (prices.StayOutOfPictures())
            {
                await Task.Delay(TooltipDelay);
                if (released.IsCancellationRequested) return;
                using var g = Graphics.FromImage(picture);
                g.CopyFromScreen(game.Location, Point.Empty, game.Size);
            }

            // Labels come from other threads; BeginInvoke brings them to this one, in order.
            void Show(List<Label> labels) => overlay.BeginInvoke(() =>
            {
                if (!released.IsCancellationRequested) overlay.ShowLabels(labels, game.Location);
            });
            var result = await Task.Run(() => reader.Read(picture, Show, released));
            if (settings.KeepReads && result.Tooltips > 0) await Task.Run(() => KeepRead(picture, result.Log));
            // A read leaves a lot of picture data behind; hand it back rather than sit on it beside a game.
            await Task.Run(GC.Collect);
        }
        catch (Exception e)
        {
            Say(e.Message);
        }
    }

    /// Keeps the latest reads that found an item: what the screen showed and what was made of it.
    /// They stay on this PC, in the debug folder next to the program.
    public static void KeepRead(Bitmap picture, List<string> log)
    {
        var name = Path.Combine(DebugFolder, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
        picture.Save(name + ".png", ImageFormat.Png);
        File.WriteAllLines(name + ".txt", log);
        foreach (var old in Directory.GetFiles(DebugFolder).OrderDescending().Skip(2 * KeptReads)) File.Delete(old);
    }

    private static string DebugFolder => Directory.CreateDirectory(Path.Combine(Installation.Home, "debug")).FullName;

    protected override void ExitThreadCore()
    {
        timer.Stop();
        hourly.Stop();
        foreach (var (keys, _) in hotkeys) keys.Dispose();
        jewelKeys.Dispose();
        prices.Dispose();
        stash.Dispose();
        ritual.Dispose();
        runes.Dispose();
        exchange.Dispose();
        browser.Dispose();
        tray.Visible = false;
        base.ExitThreadCore();
    }
}
