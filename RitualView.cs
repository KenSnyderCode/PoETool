using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text.Json;

namespace PoETool;

/// What an item goes for, in exalted. The two differ when the game has one picture for several items.
record struct RitualPrice(double Least, double Most)
{
    /// Better versions of a base, which players make themselves; a ritual only has the usual one.
    private static readonly string[] Made = ["Runemastered ", "Runeforged "];

    /// Null when none of the names has a price.
    public static RitualPrice? Of(RitualItem item, Prices prices)
    {
        var all = new List<double>();
        foreach (var name in item.Names)
        {
            if (!item.Unique) { if (prices.Items.TryGetValue(name, out var price)) all.Add(price[0]); continue; }
            var bases = prices.Uniques.SelectMany(b => b.Value.Where(u => u[0].GetString() == name).Select(u => (Base: b.Key, Value: u[1].GetDouble()))).ToList();
            var usual = bases.Where(b => !Made.Any(b.Base.StartsWith)).ToList();
            all.AddRange((usual.Count > 0 ? usual : bases).Select(b => b.Value));
        }
        return all.Count > 0 ? new(all.Min(), all.Max()) : null;
    }

    /// Whether the difference is worth telling.
    public bool Varies => Most > 1.3 * Least;
}

/// From which price on items get a frame: the stops of the slider.
static class RitualStops
{
    public const int Usual = 4;
    private static readonly (double Amount, string Currency)[] All =
        [(0, ""), (1, "exalted"), (2, "exalted"), (5, "exalted"), (10, "exalted"), (20, "exalted"), (50, "exalted"), (100, "exalted"), (200, "exalted"),
         (1, "divine"), (2, "divine"), (5, "divine"), (10, "divine"), (20, "divine")];

    public static int Last => All.Length - 1;
    /// Null when it is off.
    public static Money? Shown(int stop) => stop <= 0 ? null : new(All[stop].Amount, All[stop].Currency);
    public static double Exalted(int stop, double divine) => stop <= 0 ? double.MaxValue : All[stop].Amount * (All[stop].Currency == "divine" ? divine : 1);
}

/// Prices over one of the game's windows, and a bright frame around what is worth it.
abstract class PriceTagsView(Size game, CurrencyPictures logos, string font, Prices prices) : PanelView(game, logos, font)
{
    protected static readonly Color Bright = Rgb(0x6ff2dc), Ink = Rgb(0xf3e6c4), Faint = Rgb(0x8f897c);
    protected readonly Prices Prices = prices;
    protected readonly Rates Rates = Rates.From(prices);

    /// Worth a frame from this many exalted.
    public double From;

    public override bool IsMoving => false;
    public override Task Search() => Task.CompletedTask;

    /// Without more digits than anybody needs.
    protected static Money Short(Money money) =>
        money with { Amount = money.Amount >= 10 ? Math.Round(money.Amount) : Math.Round(money.Amount, 1, MidpointRounding.AwayFromZero) is > 0 and var some ? some : 0.1 };

    /// In the middle of a dark strip.
    protected void DrawPrice(Graphics g, RectangleF strip, double exalted, bool varies, bool good)
    {
        var money = Short(Worth(exalted, Rates));
        var ink = good ? Ink : Faint;
        object[] pieces = [(money, ink, 19f), .. varies ? new object[] { ("+", ink, 19f) } : []];
        float wide = pieces.Sum(p => Measure(g, p)), room = strip.Width - 2;
        // A long price on a small item.
        if (wide > room) { pieces = [.. pieces.Select(p => p is (Money m, Color c, float s) ? (object)(m, c, s * room / wide) : p)]; wide = pieces.Sum(p => Measure(g, p)); }
        using (var back = new SolidBrush(Color.FromArgb(215, 0, 0, 0))) g.FillRectangle(back, strip);
        float x = strip.X + (strip.Width - wide) / 2;
        foreach (var piece in pieces) x = Piece(g, piece, x, strip.Y + strip.Height / 2, c => c, good ? 255 : 130);
    }

    protected void DrawNoPrice(Graphics g, RectangleF strip)
    {
        using (var back = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) g.FillRectangle(back, strip);
        Text(g, "no price", 16, Faint, strip.X + (strip.Width - Width(g, "no price", 16)) / 2, strip.Y + strip.Height / 2);
    }

    protected static void DrawFrame(Graphics g, RectangleF area, Color? colour = null)
    {
        using var soft = new Pen(Color.FromArgb(90, colour ?? Bright), 5);
        using var line = new Pen(colour ?? Bright, 2);
        g.DrawRectangle(soft, area.X + 2.5f, area.Y + 2.5f, area.Width - 5, area.Height - 5);
        g.DrawRectangle(line, area.X + 1.5f, area.Y + 1.5f, area.Width - 3, area.Height - 3);
    }
}

/// The price on each item of a ritual, and a bright frame around the ones that are worth it.
class RitualTagsView(Size game, CurrencyPictures logos, string font, Prices prices) : PriceTagsView(game, logos, font, prices)
{
    private const float High = 22, Cell = RitualSpot.Cell;
    private readonly Dictionary<string, RitualPrice?> found = [];

    public List<RitualItem> Items = [];

    public RitualPrice? PriceOf(RitualItem item) => found.TryGetValue(string.Join('|', item.Names), out var known) ? known : found[string.Join('|', item.Names)] = RitualPrice.Of(item, Prices);

    public override Bitmap Draw(double time, out Point corner)
    {
        corner = Point.Empty;
        var picture = new Bitmap((int)MathF.Ceiling(RitualSpot.Across * Cell * Scale), (int)MathF.Ceiling(RitualSpot.Down * Cell * Scale), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(picture);
        Prepare(g, Scale);
        foreach (var item in Items)
        {
            if (PriceOf(item) is not { } price) continue;
            var area = new RectangleF(item.Cells.X * Cell, item.Cells.Y * Cell, item.Cells.Width * Cell, item.Cells.Height * Cell);
            bool good = price.Most >= From;
            DrawPrice(g, new(area.X + 2, area.Bottom - High - 2, area.Width - 4, High), price.Least, price.Varies, good);
            if (good) DrawFrame(g, area);
        }
        return picture;
    }
}

/// The slider for what is worth a frame.
class PriceSliderView : PanelView
{
    private const float Wide = 320, High = 76, Edge = 34, TrackAt = 53;
    private readonly PointF at;

    public int Stop { get; private set; }
    public bool Held;
    /// Another stop was chosen.
    public event Action<int>? Moved;

    /// `top` is the middle of its upper side.
    public PriceSliderView(Size game, CurrencyPictures logos, string font, PointF top, int stop) : base(game, logos, font)
    {
        (at, Stop, PanelWidth) = (new(top.X - Wide / 2, top.Y), Math.Clamp(stop, 0, RitualStops.Last), Wide);
    }

    public Rectangle Place => new((int)(at.X * Scale), (int)(at.Y * Scale), (int)MathF.Ceiling(Wide * Scale), (int)MathF.Ceiling(High * Scale));
    public override bool IsMoving => false;
    public override Task Search() => Task.CompletedTask;

    /// To the stop nearest to the mouse.
    public void Pull(int x) => Go((int)MathF.Round((x / Scale - Edge) / (Wide - 2 * Edge) * RitualStops.Last));

    public void Go(int stop)
    {
        stop = Math.Clamp(stop, 0, RitualStops.Last);
        if (stop == Stop) return;
        Stop = stop;
        Moved?.Invoke(stop);
        Change();
    }

    public override Bitmap Draw(double time, out Point corner)
    {
        corner = Place.Location;
        Spots.Clear();
        Spots.Add(new(new(0, 0, Wide, High), () => { }, steps => Go(Stop + steps), Id: "slider"));
        var picture = new Bitmap(Place.Width, Place.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(picture);
        Prepare(g, Scale);
        using (var back = new SolidBrush(Color.FromArgb(225, 0, 0, 0))) g.FillRectangle(back, 0, 2, Wide, High - 4);
        Rule(g, -6);
        Rule(g, High - 10);

        object[] title = RitualStops.Shown(Stop) is { } from ? [("Highlight from ", Pale, 19f), (from, Gold, 21f)] : [("Highlight off", Pale, 19f)];
        float x = (Wide - title.Sum(p => Measure(g, p))) / 2;
        foreach (var piece in title) x = Piece(g, piece, x, 24, c => c, 255);

        bool bright = Held || Hover == "slider";
        float room = Wide - 2 * Edge, at = Edge + room * Stop / RitualStops.Last;
        using (var groove = new SolidBrush(Rgb(0x2b241a))) g.FillRectangle(groove, Edge, TrackAt - 2.5f, room, 5);
        using (var full = new LinearGradientBrush(new RectangleF(Edge - 1, TrackAt - 3, room + 2, 6), Rgb(0x5f4720), LineBright, 0f)) g.FillRectangle(full, at, TrackAt - 2.5f, Edge + room - at, 5);
        using (var tick = new SolidBrush(Rgb(0x75603a))) for (int i = 0; i <= RitualStops.Last; i++) g.FillRectangle(tick, Edge + room * i / RitualStops.Last - 0.75f, TrackAt + 6, 1.5f, 4);
        PointF[] Diamond(float r) => [new(at, TrackAt - r), new(at + r, TrackAt), new(at, TrackAt + r), new(at - r, TrackAt)];
        using (var dark = new SolidBrush(Rgb(0x120e08))) g.FillPolygon(dark, Diamond(13));
        using (var edge = new Pen(bright ? Gold : LineBright, 2)) g.DrawPolygon(edge, Diamond(11));
        using (var gold = new SolidBrush(bright ? Gold : LineBright)) g.FillPolygon(gold, Diamond(5.5f));
        return picture;
    }
}
