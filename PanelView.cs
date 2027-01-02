using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;

namespace PoETool;

/// An amount of a currency, by its short name on the trade site.
record Money(double Amount, string Currency)
{
    public string Shown => Amount.ToString(Amount >= 1000 ? "#,##0" : "0.##", CultureInfo.InvariantCulture);
}

/// What the currencies that prices are in are worth, in exalted. 0 when that is not known.
record Rates(double Chaos, double Divine, double Mirror)
{
    /// By their short names on the trade site, from cheap to dear.
    public IEnumerable<(string Currency, string Name, double Value)> All =>
        new[] { ("exalted", "Exalted Orb", 1), ("chaos", "Chaos Orb", Chaos), ("divine", "Divine Orb", Divine), ("mirror", "Mirror of Kalandra", Mirror) }.OrderBy(r => r.Item3);

    public static readonly string[] Names = ["exalted", "chaos", "divine", "mirror"];

    public static Rates From(Prices prices)
    {
        double Of(string name) => prices.Items.TryGetValue(name, out var price) ? price[0] : 0;
        return new(Of("Chaos Orb"), prices.Divine, Of("Mirror of Kalandra"));
    }
}

/// What PricePanel shows, as a picture that knows what is where: the parts that all of them share.
/// Sizes are for a game 1440 pixels high.
abstract class PanelView : IDisposable
{
    protected static readonly Color Gold = Rgb(0xffe37a), Line = Rgb(0xa87b32), LineBright = Rgb(0xe0b768), Quiet = Rgb(0x7f7a70), Hint = Rgb(0x8a8272),
        Pale = Rgb(0xa59f92), Problem = Rgb(0xff9a5a), Rising = Rgb(0x8fbf8f);

    protected record Spot(RectangleF Area, Action? Click = null, Action<int>? Wheel = null, int Offer = -1, string? Id = null);

    private readonly PrivateFontCollection fonts = new();
    private readonly Dictionary<float, Font> sizes = [];
    protected readonly CurrencyPictures Logos;
    protected readonly Size Game;
    protected readonly float Scale;
    protected readonly List<Spot> Spots = [];
    protected float PanelWidth;
    /// Where the panel itself is in the picture, in pixels.
    protected Point Origin;
    protected string? Hover;
    /// Which of the offers the mouse is on; -1 for none.
    protected int Offer = -1;

    /// Something looks different now.
    public event Action? Changed;
    public event Action? CloseWanted;
    /// A click on the pin.
    public event Action? PinWanted;
    public event Action<string>? OpenWanted;
    /// To the hideout of an offer: the page it is on, and its id there.
    public event Action<string, string>? TravelWanted;
    /// To the site's own page for signing in.
    public event Action? SignInWanted;

    protected PanelView(Size game, CurrencyPictures logos, string fontPath)
    {
        (Game, Logos, Scale) = (game, logos, TooltipSpot.Scale(game.Height));
        fonts.AddFontFile(fontPath);
    }

    protected void Change() => Changed?.Invoke();
    /// To what timeless jewels do.
    public event Action? JewelsWanted;
    protected void ShowJewels() => JewelsWanted?.Invoke();
    protected void Close() => CloseWanted?.Invoke();
    protected void Open(string link) => OpenWanted?.Invoke(link);
    protected void SignIn() => SignInWanted?.Invoke();
    protected void Travel(string page, string offer) => TravelWanted?.Invoke(page, offer);

    public abstract bool IsMoving { get; }
    /// Enter.
    public abstract Task Search();
    /// Everything as it is now. `corner` is where it goes in the game.
    public abstract Bitmap Draw(double time, out Point corner);

    /// Where the player dragged it to; null when it is still at the item. And where it is, in the game.
    private Point? dragged;
    private Rectangle placed;

    /// Where the panel goes: at `usual`, or where the player put it, but always all of it in the game.
    protected Point Placed(PointF usual, Size size)
    {
        placed = new(Inside(dragged ?? usual, size), size);
        return placed.Location;
    }

    private Point Inside(PointF corner, Size size) =>
        new((int)Math.Clamp(corner.X, 0, Math.Max(0, Game.Width - size.Width)), (int)Math.Clamp(corner.Y, 0, Math.Max(0, Game.Height - size.Height)));

    public Point Corner => placed.Location;
    public Rectangle Place => placed;
    /// Stays open while the game goes on; it has a frame, and its pin is a cross.
    public bool IsPinned;
    /// The keyword on the item under a point of the picture, and where it is in the game.
    public virtual (string Id, RectangleF Area)? KeywordAt(Point inGame) => null;
    /// How far it is from the corner of the whole picture, which can have room for a card on the left, and has a frame when pinned.
    public Point Inset => Origin;

    /// Such as the game puts around a tooltip that is pinned.
    protected Bitmap Framed(Bitmap whole, ref Point corner)
    {
        if (!IsPinned) return whole;
        float gap = 2 * Scale, line = 3 * Scale;
        int room = (int)MathF.Ceiling(gap + line);
        var framed = new Bitmap(whole.Width + 2 * room, whole.Height + 2 * room, PixelFormat.Format32bppPArgb);
        using (whole)
        using (var g = Graphics.FromImage(framed))
        {
            var panel = new RectangleF(room + Origin.X, room + Origin.Y, placed.Width, placed.Height);
            var outside = RectangleF.Inflate(panel, gap + line, gap + line);
            using (var brush = new LinearGradientBrush(RectangleF.Inflate(outside, 1, 1), Rgb(0x7a6946), Rgb(0x4d4838), 90f)) g.FillRectangle(brush, outside);
            using (var black = new SolidBrush(Color.Black)) g.FillRectangle(black, RectangleF.Inflate(panel, gap, gap));
            g.CompositingMode = CompositingMode.SourceCopy;
            using (var clear = new SolidBrush(Color.Transparent)) g.FillRectangle(clear, Rectangle.Round(panel));
            g.CompositingMode = CompositingMode.SourceOver;
            g.DrawImage(whole, new Rectangle(room, room, whole.Width, whole.Height));
        }
        Origin.Offset(room, room);
        corner.Offset(-room, -room);
        return framed;
    }

    /// Gives back where it can go; the picture stays the same.
    public Point DragTo(Point corner)
    {
        dragged = Inside(corner, placed.Size);
        placed.Location = dragged.Value;
        return dragged.Value;
    }

    public void Move(Point at)
    {
        var over = At(at);
        int nowOffer = over?.Offer ?? -1;
        if (nowOffer == Offer && over?.Id == Hover) return;
        (Offer, Hover) = (nowOffer, over?.Id);
        Change();
    }

    /// Whether what is typed goes into a number now.
    public virtual bool IsTyping => false;
    public virtual void Type(char typed) { }
    public virtual void FinishTyping(bool keep = true) { }
    /// Tab: to the next number, if there is one right after it.
    public virtual void FinishAndNext() => FinishTyping();

    public bool IsClickable(Point at) => At(at)?.Click is not null;

    public void Click(Point at)
    {
        var on = At(at);
        FinishTyping();
        on?.Click?.Invoke();
        Change();
    }

    /// Whether dragging from here moves something inside of the panel, instead of all of it. Then `Pull` gets how far, for a game 1440 pixels high.
    public virtual bool Holds(Point at) => false;
    public virtual void Pull(float x, float y) { }
    public void Pull(Size by) => Pull(by.Width / Scale, by.Height / Scale);

    /// Where the mouse is in the panel, for a game 1440 pixels high.
    protected PointF Inside(Point at) => new((at.X - Origin.X) / Scale, (at.Y - Origin.Y) / Scale);
    protected PointF Pointer;

    public void Wheel(Point at, int steps)
    {
        Pointer = Inside(at);
        var on = At(at, s => s.Wheel is not null);
        if (on is not null) FinishTyping();
        on?.Wheel?.Invoke(steps);
        Change();
    }

    protected Spot? At(Point at, Func<Spot, bool>? which = null) =>
        Spots.LastOrDefault(s => s.Area.Contains((at.X - Origin.X) / Scale, (at.Y - Origin.Y) / Scale) && (which is null || which(s)));

    /// For tests: where something to click on is, as last drawn, and whether it is there.
    public PointF Middle(string id) => Spots.Last(s => s.Id == id).Area is var a ? new(a.X + a.Width / 2, a.Y + a.Height / 2) : default;
    public bool Has(string id) => Spots.Any(s => s.Id == id);

    // ---- Pieces of text with the currency's own picture behind a price.

    protected static float LogoSize(float size) => size * 1.25f;

    protected float Measure(Graphics g, object piece) => piece switch
    {
        (string text, Color _, float size) => Width(g, text, size),
        (Money m, Color _, float size) => Width(g, m.Shown, size) + (Logos[m.Currency] is null ? Width(g, " " + Logos.Name(m.Currency), size) : 4 + LogoSize(size)),
        _ => 0,
    };

    /// Draws one and gives back where the next goes.
    protected float Piece(Graphics g, object piece, float x, float middle, Func<Color, Color> dim, int opacity)
    {
        if (piece is (string text, Color ink, float size)) return Text(g, text, size, dim(ink), x, middle);
        if (piece is not (Money m, Color price, float high)) return x;
        x = Text(g, m.Shown, high, dim(price), x, middle);
        if (Logos[m.Currency] is not { } logo) return Text(g, " " + Logos.Name(m.Currency), high, dim(price), x, middle);
        float side = LogoSize(high);
        DrawPicture(g, logo, x + 4 + side / 2, middle, side, side, opacity);
        return x + 4 + side;
    }

    /// As large as fits in the room around its centre.
    protected static void DrawPicture(Graphics g, Bitmap picture, float centre, float middle, float roomWide, float roomHigh, int opacity)
    {
        float fit = Math.Min(roomWide / picture.Width, roomHigh / picture.Height), w = picture.Width * fit, h = picture.Height * fit;
        using var see = new ImageAttributes();
        see.SetColorMatrix(new ColorMatrix { Matrix33 = opacity / 255f });
        var corners = new PointF[] { new(centre - w / 2, middle - h / 2), new(centre + w / 2, middle - h / 2), new(centre - w / 2, middle + h / 2) };
        g.DrawImage(picture, corners, new RectangleF(0, 0, picture.Width, picture.Height), GraphicsUnit.Pixel, see);
    }

    /// Bows and staves are too tall for a row, so they lie on their side.
    protected static void DrawItem(Graphics g, Bitmap picture, float centre, float middle, float roomWide, float roomHigh, int opacity)
    {
        if (picture.Height < picture.Width * 1.7f) { DrawPicture(g, picture, centre, middle, roomWide, roomHigh, opacity); return; }
        var before = g.Save();
        g.TranslateTransform(centre, middle);
        g.RotateTransform(90);
        DrawPicture(g, picture, 0, 0, roomHigh, roomWide, opacity);
        g.Restore(before);
    }

    protected IEnumerable<string> Wrap(Graphics g, string text, float size, float room)
    {
        var line = "";
        foreach (var word in text.Split(' '))
        {
            var longer = line == "" ? word : line + " " + word;
            if (Width(g, longer, size) > room && line != "") { yield return line; line = word; } else line = longer;
        }
        yield return line;
    }

    // ---- Basics.

    protected static Color Rgb(int rgb) => Color.FromArgb(255, Color.FromArgb(rgb));

    protected static readonly StringFormat Tight = new(StringFormat.GenericTypographic) { FormatFlags = StringFormat.GenericTypographic.FormatFlags | StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap };

    protected Font Sized(float size) => sizes.TryGetValue(size, out var font) ? font : sizes[size] = new Font(fonts.Families[0], size, GraphicsUnit.Pixel);

    protected float Width(Graphics g, string text, float size) => g.MeasureString(text, Sized(size), int.MaxValue, Tight).Width;

    /// Gives back where it ends.
    protected float Text(Graphics g, string text, float size, Color color, float x, float middle)
    {
        using var brush = new SolidBrush(color);
        var measured = g.MeasureString(text, Sized(size), int.MaxValue, Tight);
        g.DrawString(text, Sized(size), brush, x, middle - measured.Height / 2, Tight);
        return x + measured.Width;
    }

    protected void Centred(Graphics g, string text, float size, Color color, float middle) => Text(g, text, size, color, (PanelWidth - Width(g, text, size)) / 2, middle);

    protected float Rule(Graphics g, float y)
    {
        var area = new RectangleF(0, y + 7, PanelWidth, 2);
        using var brush = new LinearGradientBrush(area, Color.Black, Color.Black, 0f)
        {
            InterpolationColors = new ColorBlend { Colors = [Color.FromArgb(0, Line), Line, LineBright, Line, Color.FromArgb(0, Line)], Positions = [0, 0.3f, 0.5f, 0.7f, 1] },
        };
        g.FillRectangle(brush, area);
        return y + 16;
    }

    protected static void Glow(Graphics g, float x, float y, float w, float h, int strength)
    {
        var tint = Color.FromArgb(strength, 180, 138, 66);
        using var brush = new LinearGradientBrush(new RectangleF(x, y, w, h), Color.Black, Color.Black, 0f)
        {
            InterpolationColors = new ColorBlend { Colors = [Color.FromArgb(0, tint), tint, tint, Color.FromArgb(0, tint)], Positions = [0, 0.15f, 0.85f, 1] },
        };
        g.FillRectangle(brush, x, y, w, h);
    }

    protected static void DrawDiamond(Graphics g, float x, float y, float size, bool on)
    {
        PointF[] Shape(float r) => [new(x, y - r), new(x + r, y), new(x, y + r), new(x - r, y)];
        using var dark = new SolidBrush(Rgb(0x120e08));
        using var gold = new SolidBrush(Gold);
        using var edge = new Pen(on ? LineBright : Rgb(0x75603a), 1.5f);
        g.FillPolygon(dark, Shape(size + 1));
        g.DrawPolygon(edge, Shape(size));
        if (on) g.FillPolygon(gold, Shape(size / 2));
    }

    protected float DrawButton(Graphics g, float y, string text, Action? click = null, string id = "go")
    {
        float w = Width(g, text, 22) + 68, h = 36;
        var area = new RectangleF((PanelWidth - w) / 2, y + 2, w, h);
        bool over = Hover == id;
        using (var fill = new LinearGradientBrush(area, Rgb(over ? 0x6b5123 : 0x4a3818), Rgb(over ? 0x33250f : 0x221809), 90)) g.FillRectangle(fill, area);
        using (var inner = new Pen(Color.FromArgb(72, LineBright))) g.DrawRectangle(inner, area.X + 2, area.Y + 2, w - 4, h - 4);
        using (var border = new Pen(Line)) g.DrawRectangle(border, area);
        Text(g, text, 22, Rgb(0xffe9b8), area.X + 34, area.Y + h / 2);
        Spots.Add(new(area, click ?? (() => _ = Search()), Id: id));
        return y + h + 4;
    }

    /// The pin in the corner that ends at `right`. On an item's tooltip the game has drawn one there already.
    protected void DrawPin(Graphics g, float right, float top, bool drawn)
    {
        const float Side = 24;
        var area = new RectangleF(right - Side - 1, top, Side, Side);
        bool over = Hover == "pin";
        Spots.Add(new(new(right - 36, top, 36, 34), () => PinWanted?.Invoke(), Id: "pin"));
        if (drawn && !over && !IsPinned) return;
        if (IsPinned)
        {
            // As in the game it is a cross then.
            using (var dark = new SolidBrush(Rgb(0x1c1608))) g.FillRectangle(dark, right - 20, top, 20, 20);
            using var cross = new Pen(over ? Color.White : Rgb(0xe8cf4a), 2.6f);
            float x = right - 9, y = top + 10, half = 6;
            g.DrawLine(cross, x - half, y - half, x + half, y + half);
            g.DrawLine(cross, x - half, y + half, x + half, y - half);
            return;
        }
        if (over)
        {
            using (var fill = new LinearGradientBrush(area, Rgb(0x4a3818), Rgb(0x221809), 90)) g.FillRectangle(fill, area);
            using var border = new Pen(Line);
            g.DrawRectangle(border, area);
        }
        var before = g.Save();
        g.TranslateTransform(area.X + Side / 2, area.Y + Side / 2);
        g.RotateTransform(45);
        using (var ink = new SolidBrush(over ? Gold : Rgb(0xb0935a)))
        {
            g.FillRectangle(ink, -4.5f, -9, 9, 3);
            g.FillRectangle(ink, -2.5f, -6, 5, 5);
            g.FillRectangle(ink, -6, -1, 12, 2.5f);
            g.FillPolygon(ink, new PointF[] { new(-1.2f, 1.5f), new(1.2f, 1.5f), new(0, 9) });
        }
        g.Restore(before);
    }

    protected static void Prepare(Graphics g, float scale)
    {
        g.ResetTransform();
        g.ScaleTransform(scale, scale);
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
    }

    /// Dots that go up and down while something is on its way.
    protected void DrawDots(Graphics g, float y, double time)
    {
        for (int i = 0; i < 3; i++)
        {
            float wave = MathF.Pow((float)(0.5 + 0.5 * Math.Sin(time * 2 * Math.PI / 0.9 - i * 0.95)), 2), r = 4.5f * (0.85f + 0.3f * wave), x = PanelWidth / 2 + (i - 1) * 19, at = y + 19 - 3 * wave;
            using var glow = new SolidBrush(Color.FromArgb((int)(60 * wave), 255, 205, 120));
            using var dot = new SolidBrush(Color.FromArgb((int)(80 + 175 * wave), 236, 208, 150));
            g.FillEllipse(glow, x - 2.2f * r, at - 2.2f * r, 4.4f * r, 4.4f * r);
            g.FillEllipse(dot, x - r, at - r, 2 * r, 2 * r);
        }
    }

    protected float DrawEnd(Graphics g, float y, Action open)
    {
        y = Rule(g, y);
        Centred(g, "Open trade site", 18, Hover == "site" ? Gold : Hint, y + 11);
        Spots.Add(new(new(PanelWidth / 2 - 90, y - 3, 180, 28), open, Id: "site"));
        return DrawBottom(g, y + 31);
    }

    protected float DrawBottom(Graphics g, float y)
    {
        using (var edge = new SolidBrush(Rgb(0x6b5630))) g.FillRectangle(edge, 0, y, PanelWidth, 2);
        return y + 2;
    }

    /// A price in exalted, in the dearest currency it is at least one of.
    protected static Money Worth(double exalted, Rates rates) =>
        rates.All.Where(r => r.Value > 0 && (exalted >= r.Value || r.Currency == "exalted")).Select(r => new Money(Neat(exalted / r.Value), r.Currency)).Last();

    protected static double Neat(double amount) => amount >= 100 ? Math.Round(amount) : amount >= 10 ? Math.Round(amount, 1) : Math.Round(amount, 2);

    public virtual void Dispose()
    {
        foreach (var font in sizes.Values) font.Dispose();
        fonts.Dispose();
    }
}
