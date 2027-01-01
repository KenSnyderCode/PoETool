using System.Drawing.Imaging;

namespace PoETool;

/// Opens the price check for the item under the mouse. One copy is sent to the game for each press of the hotkey;
/// the trade site is only asked when the player clicks Search.
class PriceCheck(string home, string fontPath, Settings settings, TradeBrowser browser, Action<string> say) : IDisposable
{
    /// Time for the game to draw its detailed tooltip after Alt goes down.
    private const int TooltipDelay = 110;

    // Read at the first use: most days nobody needs them.
    private TradeData? data;
    private TradeSite? site;
    private CurrencyPictures? logos;
    private Economy? economy;
    private PricePanel? panel;

    /// The ones that stay, to compare items.
    private readonly List<PricePanel> pinned = [];

    public bool IsOpen => panel is not null;

    /// `game` is null when it is not in front. What is pinned goes with the game.
    public void Follow(Rectangle? game)
    {
        if (panel is null && pinned.Count == 0) return;
        bool ours = panel is not null && Native.IsInFront(panel.Handle) || pinned.Any(p => Native.IsInFront(p.Handle));
        if (panel is { IsWaiting: true } && !ours) panel.Close();
        // While the keyboard goes from one window to another, nothing or something else is in front for a moment.
        if (game is not null || ours) lastFront = Environment.TickCount64;
        bool front = Environment.TickCount64 - lastFront < 400;
        foreach (var p in pinned) p.Appear(front);
    }

    private int unseen;
    private long lastFront;
    private Keywords? keywords;

    /// Until it is given back, pictures of the screen are without the price checks; the player sees them all the time. Windows
    /// takes a frame or two for that.
    public IDisposable StayOutOfPictures()
    {
        unseen++;
        Hide();
        return new End(() => { unseen--; Hide(); });
    }

    public bool AnyPinned => pinned.Count > 0;

    private void Hide()
    {
        foreach (var p in pinned.Append(panel).OfType<PricePanel>()) p.StayOutOfPictures(unseen > 0);
    }

    private class End(Action what) : IDisposable
    {
        private bool done;
        public void Dispose() { if (!done) what(); done = true; }
    }

    /// Now that the mouse is on our window the game's tooltip goes, and the panel can lose what was behind it.
    private async Task Uncover(PricePanel made, PriceView view, Point game)
    {
        using var away = StayOutOfPictures();
        bool gone = false;
        for (int i = 0; i < 12; i++)
        {
            await Task.Delay(60);
            if (made.IsDisposed || view.Covered is not { } area) return;
            using var now = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(now)) g.CopyFromScreen(game.X + area.X, game.Y + area.Y, 0, 0, area.Size);
            // Once more after it has gone, as it may fade.
            if (gone) { view.Uncover(now); return; }
            gone = !view.IsTooltipIn(now);
        }
    }

    private PricePanel? market;

    /// Opens the prices of currencies, or closes them when they are pinned. `key` is their hotkey.
    public async Task OpenMarket(Keys key)
    {
        if (market is not null) { market.Close(); return; }
        panel?.Close();
        if (Native.GameArea() is not { } game) return;
        var window = Native.FrontWindow;
        var prices = FilterUpdater.NewestPrices();
        var known = data ?? await Task.Run(() => TradeData.Load(Path.Combine(home, "data", "trade.json")));
        data ??= known;
        logos ??= new CurrencyPictures(known.Currencies, Path.Combine(Installation.Home, "currency"));
        economy ??= new Economy(known);
        // The player may have gone elsewhere in the meantime, or pressed again.
        if (Native.FrontWindow != window || market is not null) return;
        // Beside the game's currency exchange, whether that is open or not.
        var view = new MarketView(new Market(known, economy, prices), settings, game.Size, new(StashSpot.ShopMiddle(game.Size) + ExchangeSpot.Side + 14, ExchangeSpot.WindowTop), logos, fontPath);
        var made = market = Made(view, game, window, key);
        made.FormClosed += (_, _) => { if (market == made) market = null; };
        view.IsSeen = () => made.Visible;
        Show(made);
        _ = view.Search();
    }

    private JewelState? jewels;

    /// Opens what timeless jewels do. `key` is the hotkey that opened it, which closes it as well.
    public async Task OpenJewels(Keys key)
    {
        if (panel is not null) { panel.Close(); return; }
        if (Native.GameArea() is not { } game) return;
        var window = Native.FrontWindow;
        await PrepareJewels();
        if (Native.FrontWindow != window || panel is not null) return;
        ShowJewels(game, window, key);
    }

    private async Task PrepareJewels()
    {
        jewels ??= new(await Task.Run(() => Timeless.Load(Path.Combine(home, "data", "timeless.json"))));
        data ??= await Task.Run(() => TradeData.Load(Path.Combine(home, "data", "trade.json")));
    }

    /// A panel that is open already closes when this one gets the keyboard.
    private void ShowJewels(Rectangle game, nint window, Keys key)
    {
        logos ??= new CurrencyPictures(data!.Currencies, Path.Combine(Installation.Home, "currency"));
        var view = new TimelessView(jewels!, settings, game.Size, logos, fontPath);
        var made = Made(view, game, window, key);
        view.NumbersWanted += numbers => made.BeginInvoke(() => SearchJewels(numbers, game, window, key));
        Show(made);
    }

    /// The click that leads here is the click for the first search.
    private void SearchJewels(JewelSearch numbers, Rectangle game, nint window, Keys key)
    {
        using var nothing = new Bitmap(game.Width, game.Height);
        var view = new PriceView(numbers.Item, data!, nothing, null, new(game.Width / 2, game.Height / 2), Site(), logos!, FilterUpdater.NewestPrices(), fontPath, numbers) { Travels = settings.TravelByClick };
        var made = Made(view, game, window, key);
        Connect(made);
        view.JewelsWanted += () => made.BeginInvoke(() => ShowJewels(game, window, key));
        Show(made);
        economy ??= new Economy(data!);
        _ = view.Follow(economy);
        _ = view.Search();
    }

    private TradeSite Site() => site ??= new TradeSite(data!, log: Path.Combine(Installation.Home, "trade-log.txt")) { Login = new BrowserLogin(settings, browser) };

    private void Connect(PricePanel made)
    {
        made.TravelWanted += async (page, offer) =>
        {
            try { if (await browser.Travel(page, offer) is { } trouble) say(trouble); }
            catch (Exception e) { say(e.Message); }
        };
        made.SignInWanted += async () =>
        {
            try { if (await browser.SignIn() is { } trouble) say(trouble); }
            catch (Exception e) { say(e.Message); }
        };
    }

    private PricePanel Made(PanelView view, Rectangle game, nint window, Keys key)
    {
        var made = panel = new PricePanel(view, game, window, key);
        made.FormClosed += (_, _) => { pinned.Remove(made); if (panel == made) panel = null; };
        made.Pinned += () => { pinned.Add(made); if (panel == made) panel = null; };
        return made;
    }

    /// Over the ones that are pinned.
    private void Show(PricePanel made)
    {
        made.Open();
        // Above what catches the clicks beside the new one, and under the new one.
        foreach (var p in pinned) p.Raise();
        made.Raise();
    }

    /// Null when it worked, otherwise what to tell the player.
    public async Task<string?> Open(Keys key)
    {
        if (panel is not null) { panel.Close(); return null; }
        if (Native.GameArea() is not { } game) return null;
        using var away = StayOutOfPictures();
        return await Open(key, game);
    }

    private async Task<string?> Open(Keys key, Rectangle game)
    {
        var window = Native.FrontWindow;
        using var screen = new Bitmap(game.Width, game.Height, PixelFormat.Format32bppPArgb);
        var mouse = new Point(Cursor.Position.X - game.X, Cursor.Position.Y - game.Y);
        // The tooltip is gone as soon as our window is there, so its picture is taken while Alt is still down.
        var (text, problem) = await CraftOfExile.CopyItemUnderMouse(async () =>
        {
            await Task.Delay(TooltipDelay);
            using var g = Graphics.FromImage(screen);
            g.CopyFromScreen(game.Location, Point.Empty, game.Size);
        });
        if (problem is not null) return problem;

        var prices = FilterUpdater.NewestPrices();
        try
        {
            var (goods, item, spot) = await Task.Run<(Goods?, TradeItem?, TooltipSpot?)>(() =>
            {
                data ??= TradeData.Load(Path.Combine(home, "data", "trade.json"));
                if (Goods.Read(text, data, prices) is { } goods) return (goods, null, null);
                var item = TradeItem.Parse(text, data);
                var log = new List<string>();
                var spot = TooltipSpot.Find(screen, item, mouse, log.Add);
                if (item.IsGem && settings.KeepReads) App.KeepRead(screen, [.. log, $"mouse {mouse}", text]);
                return (null, item, spot);
            });
            JewelText? jewel = null;
            if (settings.Experiments && item is { IsUnique: true, Base: "Timeless Jewel" })
            {
                await PrepareJewels();
                jewel = jewels!.Timeless.Read(text);
            }
            logos ??= new CurrencyPictures(data!.Currencies, Path.Combine(Installation.Home, "currency"));
            // The player may have gone elsewhere in the meantime.
            if (Native.FrontWindow != window) return null;
            economy ??= new Economy(data!);
            PanelView view = goods is not null ? new GoodsView(goods, data!, screen.Size, mouse, economy, logos, prices, fontPath)
                : new PriceView(item!, data!, screen, spot, mouse, Site(), logos, prices, fontPath) { Travels = settings.TravelByClick, IsTimeless = jewel is not null };
            var made = Made(view, game, window, key);
            if (view is PriceView { } words)
            {
                keywords ??= Keywords.Load(Path.Combine(home, "data", "keywords.json"));
                words.Explain(keywords);
                made.Explain(fontPath, keywords);
            }
            Connect(made);
            if (jewel is not null) view.JewelsWanted += () => made.BeginInvoke(() => { jewels!.Take(jewel); ShowJewels(game, window, key); });
            Show(made);
            if (view is PriceView covered) _ = Uncover(made, covered, game.Location);
            // The price of a stack is no search on the trade site, so it comes by itself.
            if (goods is not null) _ = view.Search();
            // Nor is what a unique or a tablet usually goes for.
            else if (view is PriceView { } check) _ = check.Follow(economy);
            return null;
        }
        catch (FormatException e) { return e.Message; }
    }

    public void Dispose()
    {
        panel?.Close();
        foreach (var p in pinned.ToList()) p.Close();
        site?.Dispose();
    }

    public class BrowserLogin(Settings settings, TradeBrowser browser) : ITradeLogin
    {
        public bool IsOn => settings.SearchWithLogin;
        public bool Exists => TradeBrowser.HasLogin;
        public void TurnOn()
        {
            settings.SearchWithLogin = true;
            settings.Save();
        }

        public async Task<HttpResponseMessage> Send(HttpRequestMessage request, CancellationToken stop) =>
            await browser.Send(request.Method, request.RequestUri!.PathAndQuery, request.Content is { } body ? await body.ReadAsStringAsync(stop) : null, stop);
    }
}
