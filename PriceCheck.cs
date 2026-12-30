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

    public bool IsOpen => panel is not null;

    /// Null when it worked, otherwise what to tell the player.
    public async Task<string?> Open(Keys key)
    {
        if (panel is not null) { panel.Close(); return null; }
        if (Native.GameArea() is not { } game) return null;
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
                return (null, item, TooltipSpot.Find(screen, item, mouse));
            });
            site ??= new TradeSite(data!, log: Path.Combine(Installation.Home, "trade-log.txt")) { Login = new BrowserLogin(settings, browser) };
            logos ??= new CurrencyPictures(data!.Currencies, Path.Combine(Installation.Home, "currency"));
            // The player may have gone elsewhere in the meantime.
            if (Native.FrontWindow != window) return null;
            economy ??= new Economy(data!);
            PanelView view = goods is not null ? new GoodsView(goods, data!, screen.Size, mouse, economy, logos, prices, fontPath)
                : new PriceView(item!, data!, screen, spot, mouse, site, logos, prices, fontPath) { Travels = settings.TravelByClick };
            panel = new PricePanel(view, game, window, key);
            panel.FormClosed += (_, _) => panel = null;
            panel.TravelWanted += async (page, offer) =>
            {
                try { if (await browser.Travel(page, offer) is { } trouble) say(trouble); }
                catch (Exception e) { say(e.Message); }
            };
            panel.SignInWanted += async () =>
            {
                try { if (await browser.SignIn() is { } trouble) say(trouble); }
                catch (Exception e) { say(e.Message); }
            };
            panel.Open();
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
