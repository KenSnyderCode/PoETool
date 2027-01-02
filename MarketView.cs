using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;

namespace PoETool;

/// How the list is sorted: the dearest first, the biggest rise first, and so on. New ones go at the end, as the settings keep the number.
enum MarketOrder { Price, Rising, Falling, Cheapest, Name, NameBack }

/// What the currencies are worth now, and how that changed in a week. poe.ninja counts the changes of each in what it is
/// traded for most, which makes one look dearer that only did not fall as much as a chaos; here they are all in the same.
class Market(TradeData data, Economy economy, Prices prices)
{
    private const string Main = "Currency";
    /// The ones that things are counted in, with the names poe.ninja has for them.
    private static readonly (string Unit, string Name)[] Units = [("exalted", "Exalted Orb"), ("chaos", "Chaos Orb"), ("divine", "Divine Orb")];

    /// What is on the list until the player changes it.
    public static readonly string[] Usual =
    [
        "Mirror of Kalandra", "Hinekora's Lock", "Fracturing Orb", "Perfect Chaos Orb", "Perfect Exalted Orb", "Divine Orb", "Orb of Annulment", "Perfect Jeweller's Orb",
        "Perfect Orb of Augmentation", "Greater Chaos Orb", "Chaos Orb", "Orb of Chance", "Perfect Regal Orb", "Perfect Orb of Transmutation", "Greater Exalted Orb", "Vaal Orb",
        "Gemcutter's Prism", "Exalted Orb", "Regal Orb", "Orb of Alchemy", "Artificer's Orb", "Orb of Augmentation", "Orb of Transmutation",
    ];

    private readonly Dictionary<string, GoodsPrice> now = [];

    /// When the prices are from; null while there are only those of the day.
    public DateTime? At { get; private set; }

    /// Everything the currency exchange trades and somebody knows a price of.
    public IEnumerable<string> Names => data.Goods.Where(g => g.Value is [_, not null]).Select(g => g.Key);
    public string? Icon(string name) => data.Goods.GetValueOrDefault(name)?[0];

    /// Gets what is new for these.
    public async Task Load(IEnumerable<string> names)
    {
        foreach (var kind in names.Select(n => data.Goods.GetValueOrDefault(n) is [_, { } kind] ? kind : Main).Prepend(Main).Distinct().ToList())
        {
            if (await economy.All(kind, prices.League) is not { } list) continue;
            foreach (var (name, price) in list) now[name] = price;
            if (kind == Main && list.Count > 0) At = list.Values.First().At;
        }
    }

    /// In exalted.
    public double? Price(string name) => now.TryGetValue(name, out var price) ? price.Exalted : prices.Items.TryGetValue(name, out var known) ? known[0] : null;

    public Rates Rates => now.TryGetValue("Divine Orb", out var divine) ? new(divine.Chaos, divine.Divine, Price("Mirror of Kalandra") ?? 0) : Rates.From(prices);

    /// What it was worth on each day of the last week, in this currency, with 1 for the first. Null when that is not known.
    public double[]? Week(string name, string unit)
    {
        if (now.GetValueOrDefault(name) is not { Days: { } days, Unit: { } own }) return null;
        if (Units.FirstOrDefault(u => u.Unit == unit).Name == name) return [.. days.Select(_ => 1.0)];
        var rates = InDivine(days.Length);
        if (!rates.TryGetValue(own, out var from) || !rates.TryGetValue(unit, out var to)) return null;
        var week = days.Select((d, i) => d * from[i] / to[i]).ToArray();
        return week.All(double.IsFinite) && week[0] > 0 ? [.. week.Select(w => w / week[0])] : null;
    }

    /// The currencies themselves, as far as they can be counted in divines.
    private Dictionary<string, double[]> InDivine(int length)
    {
        var known = new Dictionary<string, double[]> { ["divine"] = [.. Enumerable.Repeat(1.0, length)] };
        for (int round = 0; round < Units.Length; round++)
            foreach (var (unit, name) in Units)
            {
                if (now.GetValueOrDefault(name) is not { Days: { } days, Unit: { } own } || days.Length != length || own == unit) continue;
                if (!known.ContainsKey(unit) && known.TryGetValue(own, out var rate)) known[unit] = [.. days.Zip(rate, (d, r) => d * r)];
                // How many of the other one it was, the other way around.
                if (known.TryGetValue(unit, out var mine) && !known.ContainsKey(own)) known[own] = [.. mine.Zip(days, (m, d) => m / d)];
            }
        return known;
    }

    /// Those with all these words in their name, the ones that begin with them first.
    public List<string> Find(string words)
    {
        var all = words.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return [.. Names.Where(n => all.All(w => n.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(n => n.StartsWith(words.Trim(), StringComparison.OrdinalIgnoreCase)).ThenByDescending(n => data.Goods[n][1] == Main).ThenByDescending(n => Price(n) ?? 0)];
    }
}

/// The list of them, with a small chart for each. The search box is for adding others and taking some away.
class MarketView : PanelView
{
    private const float Wide = 620, High = 38, ListTop = 134, PriceEnd = 424, ChartLeft = 446, ChartWide = 92, ChangeEnd = Wide - 22;
    private const int Rows = 14, Longest = 30;
    private static readonly Color Name = Rgb(0xd8c79a), Falling = Rgb(0xd2705c);
    /// The changes are all in this, as they could not be compared otherwise.
    public const string Unit = "chaos";

    private readonly Market market;
    private readonly Settings settings;
    private readonly PointF usual;
    private readonly System.Windows.Forms.Timer minute = new() { Interval = 60_000 }, soon = new() { Interval = 250 };
    private bool busy, typing;
    private string typed = "";
    private int top;

    /// Whether anybody sees it; if not, it does not ask for new prices.
    public Func<bool> IsSeen = () => true;
    public Task Pictures { get; private set; } = Task.CompletedTask;

    /// `usual`: where it opens, for a game 1440 pixels high.
    public MarketView(Market market, Settings settings, Size game, PointF usual, CurrencyPictures logos, string fontPath) : base(game, logos, fontPath)
    {
        (this.market, this.settings, this.usual, PanelWidth) = (market, settings, usual, Wide);
        minute.Tick += (_, _) => { if (IsSeen()) _ = Search(); };
        minute.Start();
        // Not for every letter.
        soon.Tick += (_, _) => { soon.Stop(); LoadPictures(); };
        LoadPictures();
    }

    private List<string> Mine => settings.MarketItems ?? [.. Market.Usual];
    private bool Searching => typed.Trim() != "";

    /// For tests.
    public List<string> Names => Shown();

    private List<string> Shown()
    {
        if (Searching) return market.Find(typed);
        var mine = Mine;
        double? Change(string name) => market.Week(name, Unit)?[^1];
        // Those with nothing to sort by are last either way.
        List<string> By(Func<string, double?> value, bool most) => [.. mine.OrderBy(n => value(n) is null).ThenBy(n => (value(n) ?? 0) * (most ? -1 : 1)).ThenBy(n => n)];
        return settings.MarketOrder switch
        {
            MarketOrder.Rising => By(Change, true),
            MarketOrder.Falling => By(Change, false),
            MarketOrder.Cheapest => By(market.Price, false),
            MarketOrder.Name => [.. mine.Order()],
            MarketOrder.NameBack => [.. mine.OrderDescending()],
            _ => By(market.Price, true),
        };
    }

    /// The pictures of what is shown, and for what was found the week of that.
    public void LoadPictures() => Pictures = Fetch();

    private async Task Fetch()
    {
        var shown = Shown();
        if (Searching) shown = [.. shown.Skip(top).Take(Rows + 6)];
        var week = Searching && typed.Trim().Length > 2 ? market.Load(shown) : Task.CompletedTask;
        await Task.WhenAll(Logos.Load(Rates.Names), ItemPictures.Load(shown.Select(market.Icon)));
        Change();
        await week;
        Change();
    }

    public override bool IsMoving => busy && market.At is null;

    /// The newest prices, which costs nothing while the last ones are still good.
    public override async Task Search()
    {
        if (busy) return;
        busy = true;
        Change();
        try { await market.Load(Mine); }
        finally { busy = false; }
        Change();
    }

    // ---- The search box.

    public override bool IsTyping => typing;

    public override void Type(char key)
    {
        if (!typing) return;
        if (key == '\b') typed = typed == "" ? "" : typed[..^1];
        else if (!char.IsControl(key) && typed.Length < Longest) typed += key;
        else return;
        Searched();
    }

    public override void FinishTyping(bool keep = true)
    {
        if (!typing) return;
        typing = false;
        if (!keep) typed = "";
        Searched();
    }

    private void Searched()
    {
        top = 0;
        soon.Stop();
        soon.Start();
        Change();
    }

    private void Toggle(string name)
    {
        var mine = Mine;
        bool added = !mine.Remove(name);
        if (added) mine.Add(name);
        // The usual ones again follow what those are in later versions.
        settings.MarketItems = mine.ToHashSet().SetEquals(Market.Usual) ? null : mine;
        settings.Save();
        if (added) _ = Search();
        Change();
    }

    // ---- What it looks like.

    public override Bitmap Draw(double time, out Point corner)
    {
        // Below the list there is only what brings the usual one back.
        float Whole = ListTop + Rows * High + (settings.MarketItems is null ? 12 : 40);
        var picture = new Bitmap((int)MathF.Ceiling(Wide * Scale), (int)MathF.Ceiling(Whole * Scale), PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(picture))
        {
            g.Clear(Color.FromArgb(TooltipCleaner.Dark, 0, 0, 0));
            Compose(g, time);
        }
        corner = Placed(new(usual.X * Scale, usual.Y * Scale), picture.Size);
        Origin = Point.Empty;
        return Framed(picture, ref corner);
    }

    private void Compose(Graphics g, double time)
    {
        Prepare(g, Scale);
        Spots.Clear();
        using (var edge = new SolidBrush(Rgb(0x6b5630))) g.FillRectangle(edge, 0, 0, Wide, 2);
        DrawPin(g, Wide - 4, 8, drawn: false);
        Centred(g, "Currency prices", 27, Name, 28);
        Rule(g, 42);
        DrawBox(g, new(Wide / 2 - 170, 57, 340, 32), time);
        DrawHeadings(g, ListTop - 17);

        var shown = Shown();
        top = Math.Clamp(top, 0, Math.Max(0, shown.Count - Rows));
        var list = new RectangleF(0, ListTop, Wide, Rows * High);
        Spots.Add(new(list, Wheel: steps => { top -= steps * 3; if (Searching) { soon.Stop(); soon.Start(); } }));
        if (busy && market.At is null && !Searching) DrawDots(g, ListTop - 46, time);
        for (int i = 0; i < Rows && top + i < shown.Count; i++) DrawRow(g, shown[top + i], ListTop + i * High, i % 2 == 0);
        if (shown.Count == 0) Centred(g, Searching ? "Nothing on the exchange is called that" : "Search for a currency to add it", 20, Hint, ListTop + 60);
        if (shown.Count > Rows)
        {
            float part = (float)Rows / shown.Count, high = list.Height * part;
            using var bar = new SolidBrush(Color.FromArgb(170, 0x8a, 0x6d, 0x3a));
            g.FillRectangle(bar, Wide - 5, ListTop + (list.Height - high) * top / (shown.Count - Rows), 4, high);
        }

        float end = ListTop + list.Height, middle = end + 21;
        if (settings.MarketItems is not null)
        {
            using (var line = new SolidBrush(Color.FromArgb(60, Line))) g.FillRectangle(line, 24, end + 2, Wide - 48, 1);
            const string Again = "Reset list";
            float w = Width(g, Again, 16);
            Text(g, Again, 16, Hover == "reset" ? Gold : Hint, Wide - 24 - w, middle);
            Spots.Add(new(new(Wide - 34 - w, middle - 13, w + 20, 26), () => { settings.MarketItems = null; settings.Save(); LoadPictures(); }, Id: "reset"));
        }
        DrawBottom(g, end + (settings.MarketItems is null ? 10 : 38));
    }

    private void DrawBox(Graphics g, RectangleF box, double time)
    {
        bool over = Hover == "box";
        using (var fill = new SolidBrush(Rgb(0x0d0b08))) g.FillRectangle(fill, box);
        using (var border = new Pen(typing ? LineBright : over ? Line : Rgb(0x4d4028))) g.DrawRectangle(border, box);
        float middle = box.Y + box.Height / 2, x = box.X + 36;
        using (var glass = new Pen(typing || over ? Gold : Hint, 1.8f))
        {
            g.DrawEllipse(glass, box.X + 12, middle - 7, 10, 10);
            g.DrawLine(glass, box.X + 20.5f, middle + 1.5f, box.X + 26, middle + 7);
        }
        Spots.Add(new(box, () => typing = true, Id: "box"));
        if (typed == "" && !typing) Text(g, "Search to add or remove", 18, Hint, x, middle);
        else x = Text(g, typed, 18, Color.White, x, middle);
        if (typing) using (var caret = new Pen(Color.White, 1.5f)) g.DrawLine(caret, x + 2, middle - 9, x + 2, middle + 9);
        if (typed == "") return;
        DrawCross(g, box.Right - 16, middle, 4.5f, Hover == "clear" ? Gold : Hint);
        Spots.Add(new(new(box.Right - 32, box.Y, 32, box.Height), () => { typed = ""; Searched(); }, Id: "clear"));
    }

    /// The head of the table. A click sorts by that column, another one turns it around.
    private void DrawHeadings(Graphics g, float middle)
    {
        const float Top = ListTop - 32, Tall = 30;
        using (var band = new SolidBrush(Color.FromArgb(150, 0x2a, 0x21, 0x12))) g.FillRectangle(band, 12, Top, Wide - 24, Tall);
        using (var line = new SolidBrush(Color.FromArgb(150, Line))) g.FillRectangle(line, 12, Top + Tall, Wide - 24, 1);
        void Heading(string text, float from, float to, float x, bool right, MarketOrder usual, MarketOrder turned, bool usualUp)
        {
            string id = "by " + usual;
            // What is found goes by how well it fits.
            bool on = !Searching && settings.MarketOrder is var order && (order == usual || order == turned), over = !Searching && Hover == id;
            if (over) Glow(g, from, Top, to - from, Tall, 70);
            float w = Width(g, text, 18);
            if (right) x -= w;
            Text(g, text, 18, over ? Gold : on ? Name : Hint, x, middle);
            if (on) DrawArrow(g, right ? x - 11 : x + w + 11, middle, settings.MarketOrder == usual == usualUp, over ? Gold : Name);
            Spots.Add(new(new(from, Top, to - from, Tall), Searching ? null : () =>
            {
                settings.MarketOrder = settings.MarketOrder == usual ? turned : usual;
                settings.Save();
                top = 0;
            }, Id: id));
        }
        Heading("Name", 12, 330, 84, false, MarketOrder.Name, MarketOrder.NameBack, true);
        Heading("Price", 330, ChartLeft - 11, PriceEnd, true, MarketOrder.Price, MarketOrder.Cheapest, false);
        Heading("7-day change", ChartLeft - 11, Wide - 12, ChangeEnd, true, MarketOrder.Rising, MarketOrder.Falling, false);
    }

    private static string Percent(double change) => (change > 0 ? "+" : "") + change.ToString(Math.Abs(change) >= 1000 ? "#,##0" : "0", CultureInfo.InvariantCulture) + "%";

    private static void DrawArrow(Graphics g, float x, float middle, bool up, Color ink)
    {
        using var mark = new SolidBrush(ink);
        g.FillPolygon(mark, up ? [new(x - 4, middle + 3), new(x + 4, middle + 3), new(x, middle - 4)] : new PointF[] { new(x - 4, middle - 3), new(x + 4, middle - 3), new(x, middle + 4) });
    }

    private void DrawRow(Graphics g, string name, float y, bool striped)
    {
        float middle = y + High / 2;
        string away = "x " + name;
        bool over = Hover == name || Hover == away, listed = Mine.Contains(name);
        if (striped) using (var stripe = new SolidBrush(Color.FromArgb(14, 255, 255, 255))) g.FillRectangle(stripe, 12, y, Wide - 24, High);
        if (over) Glow(g, 12, y, Wide - 24, High, 48);
        // Found ones are for ticking. On the list itself nothing is in the way: what takes one off is only there under the mouse.
        Spots.Add(new(new(0, y, Wide, High), Searching ? () => Toggle(name) : null, Id: name));
        if (Searching) DrawDiamond(g, 26, middle, 6, listed);
        else
        {
            if (over) DrawCross(g, 26, middle, 5, Hover == away ? Gold : Hint);
            Spots.Add(new(new(12, y, 30, High), () => Toggle(name), Id: away));
        }
        if (ItemPictures.Get(market.Icon(name)) is { } icon) DrawPicture(g, icon, 60, middle, 32, 32, 255);

        var price = market.Price(name);
        var rates = market.Rates;
        // In itself it says nothing.
        if (name == "Mirror of Kalandra") rates = rates with { Mirror = 0 };
        if (name == "Divine Orb") rates = rates with { Divine = 0 };
        if (name == "Chaos Orb") rates = rates with { Chaos = 0 };
        float left = PriceEnd;
        if (price is { } worth)
        {
            var piece = ((object)(Worth(worth, rates), Pale, 19f));
            left -= Measure(g, piece);
            Piece(g, piece, left, middle, c => c, 255);
        }
        else { left -= Width(g, "–", 19); Text(g, "–", 19, Hint, left, middle); }

        float size = 19;
        while (size > 14 && Width(g, name, size) > left - 84 - 10) size--;
        var written = name;
        while (written.Length > 4 && Width(g, written, size) > left - 84 - 10) written = written[..^2].TrimEnd() + "…";
        Text(g, written, size, over ? Gold : Name, 84, middle);

        if (market.Week(name, Unit) is not { } week) return;
        double change = (week[^1] - 1) * 100;
        var ink = Math.Abs(change) < 1 ? Hint : change > 0 ? Rising : Falling;
        DrawChart(g, week, new(ChartLeft, y + 7, ChartWide, High - 14), ink);
        var text = Math.Abs(change) < 1 ? "–" : Percent(change);
        Text(g, text, 18, ink, ChangeEnd - Width(g, text, 18), middle);
    }

    private static void DrawChart(Graphics g, double[] week, RectangleF area, Color ink)
    {
        // A few percent up and down are no mountains.
        double low = week.Min(), high = week.Max(), room = Math.Max(high - low, 0.08 * high), from = (low + high - room) / 2;
        var line = week.Select((w, i) => new PointF(area.X + area.Width * i / (week.Length - 1), (float)(area.Bottom - (w - from) / room * area.Height))).ToArray();
        using (var under = new LinearGradientBrush(RectangleF.Inflate(area, 2, 3), Color.FromArgb(70, ink), Color.FromArgb(0, ink), 90f))
            g.FillPolygon(under, [.. line, new(area.Right, area.Bottom + 2), new(area.X, area.Bottom + 2)]);
        using var pen = new Pen(ink, 1.8f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLines(pen, line);
        using var end = new SolidBrush(ink);
        g.FillEllipse(end, line[^1].X - 2.6f, line[^1].Y - 2.6f, 5.2f, 5.2f);
    }

    private static void DrawCross(Graphics g, float x, float y, float half, Color ink)
    {
        using var pen = new Pen(ink, 1.8f);
        g.DrawLine(pen, x - half, y - half, x + half, y + half);
        g.DrawLine(pen, x - half, y + half, x + half, y - half);
    }

    public override void Dispose()
    {
        minute.Dispose();
        soon.Dispose();
        base.Dispose();
    }
}
