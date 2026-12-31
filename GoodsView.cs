using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PoETool;

/// Something that is traded by the stack: currency, runes, essences, uncut gems.
partial record Goods(string Name, int Count)
{
    [GeneratedRegex(@"^Stack Size: ([\d,.\u00a0 ]+)/", RegexOptions.Multiline)] private static partial Regex StackSize();

    /// Null when the copied text is something else.
    public static Goods? Read(string copied, TradeData data, Prices prices)
    {
        var lines = copied.ReplaceLineEndings("\n").Trim().Split('\n');
        int rarity = Array.FindIndex(lines, l => l.StartsWith("Rarity: "));
        if (rarity < 0 || rarity > 2 || rarity + 1 >= lines.Length) return null;
        var name = lines[rarity + 1].Trim();
        if (data.Bases.ContainsKey(name) || !(data.Goods.ContainsKey(name) || prices.Items.ContainsKey(name))) return null;
        var stack = StackSize().Match(copied.ReplaceLineEndings("\n"));
        return new(name, stack.Success && int.TryParse(string.Concat(stack.Groups[1].Value.Where(char.IsAsciiDigit)), out int count) ? Math.Max(1, count) : 1);
    }
}

/// The price of one, a chaos and a divine, in exalted. Change is in percent over the last week, and Trades how many change hands.
/// Days is what it was worth on each of those days, with 1 for the first, counted in Unit: the currency it is traded for most.
record GoodsPrice(double Exalted, double Chaos, double Divine, double? Change, double Trades, DateTime At, double[]? Days = null, string? Unit = null)
{
    /// Null when it hardly changed.
    public string? Week => Change is { } change && Math.Abs(change) >= 1 ? $"{(change > 0 ? "up" : "down")} {Math.Abs(change):0}% this week{(Unit is null ? "" : $", in {Unit}")}" : null;
}

/// poe.ninja's prices of now: of what is traded by the stack from the game's own currency exchange, of uniques and
/// tablets from what they are listed for. A list is fetched when the player looks at something on it, and at most every ten
/// minutes: for that long poe.ninja itself gives out the same one.
class Economy(TradeData data)
{
    private const string Address = "https://poe.ninja/poe2/api/economy/", Stacks = "exchange/current/overview", Items = "stash/current/item/overview";
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(10);
    private static readonly HttpClient Client = Make();
    private readonly Dictionary<string, (DateTime At, Dictionary<string, GoodsPrice> Prices)> lists = [];

    private static HttpClient Make()
    {
        var client = new HttpClient(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("PoETool/" + (typeof(Economy).Assembly.GetName().Version?.ToString(2) ?? "1"));
        return client;
    }

    /// Null when poe.ninja has no price or can't be reached.
    public async Task<GoodsPrice?> Now(string name, string league) =>
        data.Goods.GetValueOrDefault(name) is [_, { } kind] ? await Now(name, Stacks, kind, league) : null;

    /// The same for a unique, whatever its rolls, or a tablet of this rarity, whatever its modifiers.
    public Task<GoodsPrice?> Now(TradeItem item, string league) => !item.IsUnique ? Now(Key(item.Base, item.Rarity), Items, "PrecursorTablets", league) : Now(Key(item.Name, item.WrittenBase), Items, item.Category switch
    {
        "Amulet" or "Ring" or "Belt" => "UniqueAccessories",
        "Flask" => "UniqueFlasks",
        "Charm" => "UniqueCharms",
        "Jewel" => "UniqueJewels",
        "Relic" => "UniqueSanctumRelics",
        TradeItem.TabletKind => "UniqueTablets",
        var c => TradeItem.Weapons.Contains(c) ? "UniqueWeapons" : "UniqueArmours",
    }, league);

    private static string Key(string name, string kind) => name + ", " + kind;

    /// Everything of one kind that is traded by the stack. The last ones when poe.ninja can't be reached, or null.
    public async Task<Dictionary<string, GoodsPrice>?> All(string kind, string league) =>
        await List(Stacks, kind, league) ?? (lists.TryGetValue(league + kind, out var last) ? last.Prices : null);

    /// For tests.
    public Func<string, Task<string>> Get = Client.GetStringAsync;

    private async Task<GoodsPrice?> Now(string name, string part, string kind, string league) => (await List(part, kind, league))?.GetValueOrDefault(name);

    private async Task<Dictionary<string, GoodsPrice>?> List(string part, string kind, string league)
    {
        if (!lists.TryGetValue(league + kind, out var list) || DateTime.UtcNow - list.At > Fresh)
        {
            try
            {
                using var json = JsonDocument.Parse(await Get($"{Address}{part}?league={Uri.EscapeDataString(league)}&type={kind}"));
                list = (DateTime.UtcNow, Read(json.RootElement));
                lists[league + kind] = list;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { return null; }
        }
        return list.Prices;
    }

    private static Dictionary<string, GoodsPrice> Read(JsonElement root)
    {
        var now = DateTime.UtcNow;
        // Values are in divine.
        var rates = root.GetProperty("core").GetProperty("rates");
        double rate = rates.GetProperty("exalted").GetDouble();
        // Uniques have their names with them, the others are in a list of their own.
        var names = !root.TryGetProperty("items", out var items) ? [] : root.GetProperty("core").GetProperty("items").EnumerateArray().Concat(items.EnumerateArray())
            .DistinctBy(i => i.GetProperty("id").GetString()).ToDictionary(i => i.GetProperty("id").GetString()!, i => i.GetProperty("name").GetString()!);
        string? NameOf(JsonElement line) => line.TryGetProperty("baseType", out var kind) && (line.GetProperty("name").GetString() != kind.GetString() || line.TryGetProperty("variant", out kind))
            ? Key(line.GetProperty("name").GetString()!, kind.GetString()!)
            : names.GetValueOrDefault(line.GetProperty("id").GetString()!);
        double? Number(JsonElement of, string name) => of.TryGetProperty(name, out var n) && n.ValueKind == JsonValueKind.Number ? n.GetDouble() : null;
        double chaos = Number(rates, "chaos") ?? 0;
        var prices = new Dictionary<string, GoodsPrice>();
        foreach (var line in root.GetProperty("lines").EnumerateArray())
            if (Number(line, "primaryValue") is > 0 and var value && NameOf(line) is { } name)
            {
                bool known = (line.TryGetProperty("sparkline", out var week) || line.TryGetProperty("sparkLine", out week)) && week.ValueKind == JsonValueKind.Object;
                // In percent since the day before the first.
                double[]? days = known && week.TryGetProperty("data", out var points) && points.ValueKind == JsonValueKind.Array && points.GetArrayLength() > 1 && points.EnumerateArray().All(p => p.ValueKind == JsonValueKind.Number)
                    ? [1, .. points.EnumerateArray().Select(p => 1 + p.GetDouble() / 100)] : null;
                prices[name] = new(value * rate, chaos > 0 ? rate / chaos : 0, rate, known ? Number(week, "totalChange") : null, (Number(line, "volumePrimaryValue") ?? 0) / value, now, days,
                    line.TryGetProperty("maxVolumeCurrency", out var unit) && unit.ValueKind == JsonValueKind.String ? unit.GetString() : null);
            }
        return prices;
    }
}

/// The price of something traded by the stack. There is nothing to choose, so it is a small panel at the mouse.
class GoodsView : PanelView
{
    private const float Wide = 520;
    private const int FewTrades = 20;
    private static readonly Color Name = Rgb(0xd8c79a);

    private readonly Goods goods;
    private readonly Economy economy;
    private readonly Prices prices;
    private readonly Rates rates;
    private readonly Point mouse;
    private readonly string? icon;
    private GoodsPrice? price;
    private bool asked, busy, old = true;

    public Task Pictures { get; }

    public GoodsView(Goods goods, TradeData data, Size game, Point mouse, Economy economy, CurrencyPictures logos, Prices prices, string fontPath) : base(game, logos, fontPath)
    {
        (this.goods, this.mouse, this.economy, this.prices, rates, PanelWidth) = (goods, mouse, economy, prices, Rates.From(prices), Wide);
        icon = data.Goods.GetValueOrDefault(goods.Name)?[0];
        // Today's price list will do until the price of now is there.
        if (prices.Items.TryGetValue(goods.Name, out var known)) price = new(known[0], rates.Chaos, prices.Divine, null, known[1], prices.Date.UtcDateTime);
        Pictures = LoadPictures();
    }

    private async Task LoadPictures()
    {
        await Task.WhenAll(Logos.Load(Rates.Names), ItemPictures.Load([icon]));
        Change();
    }

    public override bool IsMoving => busy;

    public override async Task Search()
    {
        if (asked) return;
        asked = busy = true;
        Change();
        if (await economy.Now(goods.Name, prices.League) is { } now) (price, old) = (now, false);
        busy = false;
        await Pictures;
        Change();
    }

    public override Bitmap Draw(double time, out Point corner)
    {
        float height;
        using (var none = new Bitmap(1, 1))
        using (var g = Graphics.FromImage(none)) height = Compose(g, time);
        var picture = new Bitmap((int)MathF.Ceiling(Wide * Scale), (int)MathF.Ceiling(height * Scale), System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(picture))
        {
            g.Clear(Color.FromArgb(240, 0, 0, 0));
            Compose(g, time);
        }
        int below = mouse.Y + (int)(40 * Scale), y = below + picture.Height <= Game.Height ? below : mouse.Y - (int)(40 * Scale) - picture.Height;
        corner = Placed(new(mouse.X - picture.Width / 2, y), picture.Size);
        Origin = Point.Empty;
        return Framed(picture, ref corner);
    }

    private float Compose(Graphics g, double time)
    {
        Prepare(g, Scale);
        Spots.Clear();
        using (var edge = new SolidBrush(Rgb(0x6b5630))) g.FillRectangle(edge, 0, 0, Wide, 2);
        DrawPin(g, Wide - 4, 8, drawn: false);
        float y = 12;
        if (ItemPictures.Get(icon) is { } picture) { DrawPicture(g, picture, Wide / 2, y + 34, 68, 68, 255); y += 72; }
        float size = 27;
        while (size > 16 && Width(g, goods.Name, size) > Wide - 40) size--;
        Centred(g, goods.Name, size, Name, y + 17);
        y = Rule(g, y + 34);

        if (price is { } p)
        {
            var now = rates with { Chaos = p.Chaos > 0 ? p.Chaos : rates.Chaos, Divine = p.Divine, Mirror = rates.Divine > 0 ? rates.Mirror * p.Divine / rates.Divine : 0 };
            y = DrawTable(g, y, p.Exalted, now);
            var notes = new List<string>();
            if (p.Week is { } week) notes.Add(week);
            if (p.Trades < FewTrades) notes.Add("rarely traded, so a rough guide");
            if (notes.Count > 0) { Centred(g, string.Join(" · ", notes), 18, p.Change > 0 ? Rising : Pale, y + 11); y += 25; }
        }
        else if (!busy) { Centred(g, "No price known", 22, Problem, y + 14); y += 34; }

        if (busy) { DrawDots(g, y, time); y += 36; }
        else if (price is { } q)
        {
            Centred(g, "poe.ninja, " + (old ? "prices of " + q.At.ToLocalTime().ToString("MMM d", CultureInfo.InvariantCulture) : (DateTime.UtcNow - q.At).TotalMinutes < 2 ? "just now" : $"{(DateTime.UtcNow - q.At).TotalMinutes:0} min ago"), 17, Hint, y + 10);
            y += 24;
        }
        return DrawEnd(g, y, () => Open($"https://www.pathofexile.com/trade2/exchange/poe2/{Uri.EscapeDataString(prices.League)}"));
    }

    /// What one and the whole stack are worth in each of the currencies people trade in.
    private float DrawTable(Graphics g, float y, double exalted, Rates now)
    {
        const float High = 36;
        bool stack = goods.Count > 1;
        float one = stack ? 285 : 330, all = 445;
        // Its own price in itself says nothing, and neither does next to nothing.
        var rows = now.All.Where(r => r.Value > 0 && r.Name != goods.Name && exalted * goods.Count / r.Value >= 0.005).ToList();
        if (rows.Count == 0) rows = now.All.Where(r => r.Name != goods.Name).Take(1).ToList();
        void Right(string text, float size, Color color, float x, float middle) => Text(g, text, size, color, x - Width(g, text, size), middle);
        if (stack)
        {
            Right("One", 18, Hint, one, y + 11);
            Right("Your " + goods.Count.ToString("N0", CultureInfo.InvariantCulture), 18, Hint, all, y + 11);
            y += 26;
        }
        // The one it is best counted in stands out.
        var best = rows.LastOrDefault(r => exalted * goods.Count >= r.Value, rows[0]).Currency;
        for (int i = 0; i < rows.Count; i++, y += High)
        {
            var (currency, name, value) = rows[i];
            if (i % 2 == 0) using (var stripe = new SolidBrush(Color.FromArgb(14, 255, 255, 255))) g.FillRectangle(stripe, 40, y, Wide - 80, High);
            float middle = y + High / 2;
            if (Logos[currency] is { } logo) DrawPicture(g, logo, 74, middle, 30, 30, 255);
            Text(g, currency == "exalted" ? "Exalted" : currency == "chaos" ? "Chaos" : currency == "divine" ? "Divine" : "Mirror", 20, Pale, 98, middle);
            var ink = currency == best ? Gold : Pale;
            Right(Shown(exalted / value), 23, ink, one, middle);
            if (stack) Right(Shown(exalted * goods.Count / value), 23, ink, all, middle);
        }
        return y + 6;
    }

    private static string Shown(double amount) => amount < 0.005 ? "< 0.01" : new Money(Neat(amount), "").Shown;
}
