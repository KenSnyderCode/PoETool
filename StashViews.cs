using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace PoETool;

/// What the two panels at the stash share. A click on a term turns it on or off, a click on its number is for typing another.
/// They have no prices, so they need no pictures of currencies.
abstract class StashPanel(List<StashTerm> terms, Size game, string font) : PanelView(game, null!, font)
{
    protected readonly List<StashTerm> Terms = terms;
    protected StashTerm? Typing;
    protected string Typed = "";
    protected bool Fresh;

    /// Another search is wanted because of this term; null when all were turned off. True when it can wait for
    /// more of the same, as with the mouse wheel.
    public event Action<StashTerm?, bool>? SearchWanted;
    public event Action? TypingStarted;

    /// Where it goes in the game, in pixels.
    public abstract Rectangle Place { get; }
    protected abstract void Compose(Graphics g);

    protected Rectangle Scaled(float x, float y, float w, float h) => new((int)(x * Scale), (int)(y * Scale), (int)Math.Ceiling(w * Scale) + 1, (int)Math.Ceiling(h * Scale) + 1);

    public override Bitmap Draw(double time, out Point corner)
    {
        Spots.Clear();
        corner = Place.Location;
        var picture = new Bitmap(Place.Width, Place.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(picture);
        Prepare(g, Scale);
        Compose(g);
        return picture;
    }

    public override bool IsMoving => false;
    public override Task Search() => Task.CompletedTask;
    public override bool IsTyping => Typing is not null;

    public override void Type(char key)
    {
        if (Typing is null) return;
        if (key == '\b') Typed = Fresh || Typed == "" ? "" : Typed[..^1];
        else if (char.IsAsciiDigit(key)) Typed = Fresh ? key.ToString() : Typed.Length < 3 ? Typed + key : Typed;
        else return;
        Fresh = false;
        Change();
    }

    /// Who types a number wants to search for it; without one it is off.
    public override void FinishTyping(bool keep = true)
    {
        if (Typing is not { } term) return;
        Typing = null;
        if (keep)
        {
            term.On = int.TryParse(Typed, out int least) && least > 0;
            if (term.On) term.Set(least);
            SearchWanted?.Invoke(term, false);
        }
        Change();
    }

    protected void Clear()
    {
        foreach (var term in Terms) term.On = false;
        SearchWanted?.Invoke(null, false);
    }

    /// The places to click: all of it, and its number. While that is typed, a click only ends the typing.
    protected void AddSpots(StashTerm term, RectangleF area, RectangleF number)
    {
        bool mine = Typing == term;
        void Turn(int steps)
        {
            term.Set(term.Least + steps * (term.Unit == "%" || term.Least >= 50 && term.Id != "level" ? 5 : 1));
            if (term.On) SearchWanted?.Invoke(term, true);
        }
        Spots.Add(new(area, () => { if (mine) return; term.On = !term.On; SearchWanted?.Invoke(term, false); }, Turn, Id: term.Id));
        if (!term.HasNumber) return;
        Spots.Add(new(number, () =>
        {
            if (mine) return;
            (Typing, Typed, Fresh) = (term, term.Least.ToString(), true);
            TypingStarted?.Invoke();
        }, Turn, Id: NumberOf(term)));
    }

    protected static string NumberOf(StashTerm term) => term.Id + " number";

    /// The number, or what is typed instead of it. A line under it says that it can be changed.
    protected void DrawNumber(Graphics g, StashTerm term, float size, Color ink, float centre, float middle, float line)
    {
        bool mine = Typing == term, over = Hover == NumberOf(term);
        var text = mine ? Typed : term.Shown;
        float w = Width(g, text, size), x = centre - w / 2, half = size * 0.55f;
        if (mine && Fresh) using (var chosen = new SolidBrush(Rgb(0x7a5a20))) g.FillRectangle(chosen, x - 3, middle - half, w + 6, 2 * half);
        Text(g, text, size, mine ? Color.White : over ? Gold : ink, x, middle);
        if (mine) using (var caret = new Pen(Color.White, 1.5f)) g.DrawLine(caret, x + w + 3, middle - half + 2, x + w + 3, middle + half - 2);
        if (mine || over) Fading(g, new(centre - line / 2, middle + half + 2, line, 1.5f), LineBright, 0);
    }

    /// A line that is clearest in its middle.
    protected static void Fading(Graphics g, RectangleF area, Color color, float angle)
    {
        using var brush = new LinearGradientBrush(area, Color.Black, Color.Black, angle)
        {
            InterpolationColors = new ColorBlend { Colors = [Color.FromArgb(0, color), color, Color.FromArgb(0, color)], Positions = [0, 0.5f, 1] },
        };
        g.FillRectangle(brush, area);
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
}

/// The buttons in the empty strip under the tab for waystones. Like the game's own panels: black, between two gold
/// lines that fade out at the ends.
class StashBarView : StashPanel
{
    /// With the same middle as the stash.
    private const float Left = 40, Wide = 807, Top = 1026, High = 108;
    /// The middle of the upper line, and as far from the bottom the lower one.
    private const float LineAt = 10;

    private const float NameSize = 20;

    private readonly List<StashTerm> mine;

    public StashBarView(List<StashTerm> terms, Size game, string font) : base(terms, game, font)
    {
        mine = [.. terms.Where(StashSearch.IsOnBar).OrderBy(t => t.Id == "corrupted")];
        PanelWidth = Wide;
    }

    public override Rectangle Place => Scaled(Left, Top, Wide, High);

    protected override void Compose(Graphics g)
    {
        using (var back = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) g.FillRectangle(back, 0, LineAt, Wide, High - 2 * LineAt);
        // As wide as their names, with the same room around each.
        var names = mine.Select(t => Width(g, t.Name, NameSize)).ToList();
        float room = (Wide - names.Sum()) / mine.Count, x = 0;
        var diamonds = new List<float>();
        for (int i = 0; i < mine.Count; i++)
        {
            var area = new RectangleF(x, LineAt, names[i] + room, High - 2 * LineAt);
            if (i > 0) Fading(g, new(x - 0.5f, LineAt + 8, 1, High - 2 * LineAt - 16), Rgb(0x6b5630), 90);
            DrawTerm(g, mine[i], area);
            if (mine[i].On) diamonds.Add(x + area.Width / 2);
            x += area.Width;
        }
        Rule(g, LineAt - 8);
        Rule(g, High - LineAt - 8);
        foreach (float middle in diamonds) DrawDiamond(g, middle, LineAt, 8, true);
    }

    private void DrawTerm(Graphics g, StashTerm term, RectangleF area)
    {
        bool on = term.On, over = Hover == term.Id || Hover == NumberOf(term);
        if (on || over) Shine(g, area, on ? over ? 190 : 155 : 70);
        float centre = area.X + area.Width / 2;
        Text(g, term.Name, NameSize, on ? Rgb(0xffe9b8) : over ? Rgb(0xd8c79a) : Pale, centre - Width(g, term.Name, NameSize) / 2, area.Y + (term.HasNumber ? 26 : area.Height / 2));
        AddSpots(term, area, new(centre - 45, area.Y + 42, 90, 38));
        if (!term.HasNumber) return;
        DrawNumber(g, term, 27, on ? Gold : Rgb(0x8a8272), centre, area.Y + 60, 90);
        var note = term.Note(term.Least);
        if (note != "" && Typing != term && Hover != NumberOf(term)) Text(g, note, 13, on ? Rgb(0xd8c79a) : Hint, centre - Width(g, note, 13) / 2, area.Y + 79);
    }

    /// Light that falls from the middle of the upper line.
    private static void Shine(Graphics g, RectangleF area, int strength)
    {
        var tint = Color.FromArgb(200, 140, 55);
        using var shape = new GraphicsPath();
        shape.AddEllipse(area.X, area.Y - area.Height * 1.05f, area.Width, area.Height * 2.1f);
        using var light = new PathGradientBrush(shape) { CenterColor = Color.FromArgb(strength, tint), SurroundColors = [Color.FromArgb(0, tint)] };
        var before = g.Save();
        g.SetClip(area);
        g.FillPath(light, shape);
        g.Restore(before);
    }
}

/// The list that opens when the player clicks in the game's search box: what people search for. At the stash it is beside
/// the box; at a shop it is narrow, and fits between the shop and the inventory.
class StashListView : StashPanel
{
    private const float Arrow = 14, Row = 30, Heading = 36, Edge = 12, Foot = 34;
    /// From the middle of a shop to its side.
    private const float ShopSide = 466;

    private readonly bool shop;
    private readonly float high, left, wide, bottom, boxMiddle, column;

    /// Such as that a search is too long.
    public string Message = "";

    public StashListView(List<StashTerm> terms, Size game, string font, bool shop) : base(terms, game, font)
    {
        this.shop = shop;
        (left, wide, bottom, boxMiddle) = shop ? (StashSpot.ShopMiddle(game) + ShopSide, 362, 1262, 1178) : (890, 650, 1300, 1193);
        column = (wide - Arrow) / (shop ? 1 : 2);
        PanelWidth = wide;
        float gear = HighOf(StashGroup.Gear), others = HighOf(StashGroup.Items) + HighOf(StashGroup.Waystones);
        high = Edge + (shop ? gear + others : Math.Max(gear, others)) + Foot + 6;
        float HighOf(StashGroup group) => Heading + Row * terms.Count(t => t.Group == group);
    }

    public override Rectangle Place => Scaled(left, bottom - high, wide, high);

    protected override void Compose(Graphics g)
    {
        float tip = boxMiddle - (bottom - high);
        using (var back = new SolidBrush(Color.FromArgb(240, 0, 0, 0))) g.FillRectangle(back, Arrow, 0, wide - Arrow, high);
        using (var edge = new SolidBrush(Rgb(0x6b5630)))
        {
            g.FillRectangle(edge, Arrow, 0, wide - Arrow, 2);
            g.FillRectangle(edge, Arrow, high - 2, wide - Arrow, 2);
            g.FillPolygon(edge, [new PointF(0, tip), new(Arrow, tip - 12), new(Arrow, tip + 12)]);
        }
        float y = DrawGroup(g, "Gear", StashGroup.Gear, Arrow, Edge), second = shop ? Arrow : Arrow + column;
        y = DrawGroup(g, "Any item", StashGroup.Items, second, shop ? y : Edge);
        DrawGroup(g, "Waystones", StashGroup.Waystones, second, y);
        if (!shop) Fading(g, new(Arrow + column - 0.5f, Edge + 10, 1, high - Edge - Foot - 20), Rgb(0x6b5630), 90);

        float middle = high - Foot / 2 - 2;
        var clear = new RectangleF(wide - (shop ? 84 : 120), high - Foot, shop ? 74 : 110, Foot - 4);
        Fading(g, new(Arrow, high - Foot - 4, wide - Arrow, 1.5f), Line, 0);
        Text(g, Message != "" ? Message : shop ? "Items have to match all" : "Items have to match everything that is on", 17, Message != "" ? Problem : Hint, Arrow + 22, middle);
        bool any = Terms.Any(t => t.On);
        Text(g, "Clear", 19, any ? Hover == "clear" ? Gold : Pale : Rgb(0x4d483f), clear.X + (clear.Width - Width(g, "Clear", 19)) / 2, middle);
        if (any) Spots.Add(new(clear, Clear, Id: "clear"));
    }

    private float DrawGroup(Graphics g, string title, StashGroup group, float left, float y)
    {
        Text(g, title, 20, Rgb(0xd8c79a), left + (column - Width(g, title, 20)) / 2, y + 13);
        Fading(g, new(left + 20, y + 28, column - 40, 1.5f), LineBright, 0);
        y += Heading;
        foreach (var term in Terms.Where(t => t.Group == group))
        {
            var area = new RectangleF(left + 6, y, column - 12, Row);
            bool over = Hover == term.Id || Hover == NumberOf(term);
            if (term.On || over) Glow(g, area.X, area.Y, area.Width, area.Height, term.On ? 90 : 48);
            DrawDiamond(g, left + 26, y + Row / 2, 6, term.On);
            float end = Text(g, term.Name, 18, term.On ? Rgb(0xffe9b8) : over ? Rgb(0xd8c79a) : Pale, left + 42, y + Row / 2);
            var note = term.Note(term.Least);
            if (note != "") Text(g, note, 13, Hint, end + 8, y + Row / 2 + 2);
            float centre = left + column - 46;
            AddSpots(term, area, new(centre - 34, y, 68, Row));
            if (term.HasNumber) DrawNumber(g, term, 19, term.On ? Gold : Rgb(0x8a8272), centre, y + Row / 2, 60);
            y += Row;
        }
        return y;
    }
}
