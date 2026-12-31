using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;

namespace PoETool;

enum MarketOrder { Price, Rising, Falling }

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
    private static readonly string[] UnitNames = ["exalted", "chaos", "divine"];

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

    private List<string> Shown()
    {
        if (Searching) return market.Find(typed);
        var mine = Mine;
        double Change(string name) => market.Week(name, settings.MarketUnit) is { } week ? week[^1] : settings.MarketOrder == MarketOrder.Rising ? -1 : double.MaxValue;
        return settings.MarketOrder switch
        {
            MarketOrder.Rising => [.. mine.OrderByDescending(Change)],
            MarketOrder.Falling => [.. mine.OrderBy(Change)],
            _ => [.. mine.OrderByDescending(n => market.Price(n) ?? 0)],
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
        const float Whole = ListTop + Rows * High + 40;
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
        DrawBox(g, new(Wide / 2 - 170, 64, 340, 32), time);
        DrawHeadings(g, 118);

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
        using (var line = new SolidBrush(Color.FromArgb(60, Line))) g.FillRectangle(line, 24, end + 2, Wide - 48, 1);
        var age = market.At is { } at ? (DateTime.UtcNow - at).TotalMinutes : -1;
        Text(g, "poe.ninja, " + (age < 0 ? busy ? "asking…" : "today's list" : age < 2 ? "just now" : $"{age:0} min ago"), 16, Hint, 24, middle);
        if (settings.MarketItems is not null)
        {
            const string Again = "Reset list";
            float w = Width(g, Again, 16);
            Text(g, Again, 16, Hover == "reset" ? Gold : Hint, Wide - 24 - w, middle);
            Spots.Add(new(new(Wide - 34 - w, middle - 13, w + 20, 26), () => { settings.MarketItems = null; settings.Save(); LoadPictures(); }, Id: "reset"));
        }
        DrawBottom(g, end + 38);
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

    private void DrawHeadings(Graphics g, float middle)
    {
        var order = settings.MarketOrder;
        void Heading(string text, float right, string id, bool on, bool up, Color arrow, Action click)
        {
            float w = Width(g, text, 16), x = right - w;
            Text(g, text, 16, Hover == id ? Gold : on ? Name : Hint, x, middle);
            if (on) DrawArrow(g, x - 8, middle, up, arrow);
            Spots.Add(new(new(x - 14, middle - 13, w + 18, 26), () => { click(); settings.Save(); top = 0; }, Id: id));
        }
        // What is found goes by its name.
        bool sorted = !Searching;
        Heading("Price", PriceEnd, "by price", sorted && order == MarketOrder.Price, false, Name, () => settings.MarketOrder = MarketOrder.Price);
        if (sorted) DrawMovers(g, middle);
        // The arrow says which way those at the top went.
        Heading("7-day change in", ChangeEnd - 32, "by change", sorted && order != MarketOrder.Price, order != MarketOrder.Falling, order == MarketOrder.Falling ? Falling : Rising, () => settings.MarketOrder = order == MarketOrder.Rising ? MarketOrder.Falling : MarketOrder.Rising);
        var unit = new RectangleF(ChangeEnd - 27, middle - 14, 28, 28);
        if (Hover == "unit") Glow(g, unit.X - 6, unit.Y, unit.Width + 12, unit.Height, 120);
        if (Logos[settings.MarketUnit] is { } logo) DrawPicture(g, logo, unit.X + 14, middle, 24, 24, 255);
        else Text(g, settings.MarketUnit[..1].ToUpperInvariant(), 18, Gold, unit.X + 8, middle);
        Spots.Add(new(unit, () =>
        {
            settings.MarketUnit = UnitNames[(Array.IndexOf(UnitNames, settings.MarketUnit) + 1) % UnitNames.Length];
            settings.Save();
        }, Id: "unit"));
    }

    /// What rose and what fell the most of those on the list. A click puts the others like it below.
    private void DrawMovers(Graphics g, float middle)
    {
        var changes = Mine.Select(n => (Name: n, Week: market.Week(n, settings.MarketUnit))).Where(c => c.Week is not null).Select(c => (c.Name, By: (c.Week![^1] - 1) * 100)).ToList();
        if (changes.Count == 0) return;
        float x = 24;
        foreach (var (name, by, order) in new[] { (changes.MaxBy(c => c.By).Name, changes.Max(c => c.By), MarketOrder.Rising), (changes.MinBy(c => c.By).Name, changes.Min(c => c.By), MarketOrder.Falling) })
        {
            bool up = order == MarketOrder.Rising;
            if (up ? by < 1 : by > -1) continue;
            string id = "most " + order, text = Percent(by);
            var ink = Hover == id ? Gold : up ? Rising : Falling;
            float w = 46 + Width(g, text, 17);
            if (Hover == id) Glow(g, x - 6, middle - 14, w + 12, 28, 70);
            DrawArrow(g, x + 4, middle, up, ink);
            if (ItemPictures.Get(market.Icon(name)) is { } icon) DrawPicture(g, icon, x + 26, middle, 26, 26, 255);
            Text(g, text, 17, ink, x + 44, middle);
            Spots.Add(new(new(x - 6, middle - 14, w + 12, 28), () => { settings.MarketOrder = order; settings.Save(); top = 0; }, Id: id));
            x += w + 26;
        }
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

        if (market.Week(name, settings.MarketUnit) is not { } week) return;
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
