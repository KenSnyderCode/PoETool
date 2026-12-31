using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace PoETool;

/// Sees whether the game's currency exchange is open, by the words at its top. It is always as far from the left as a shop is.
/// Sizes are for a game 1440 pixels high.
static class ExchangeSpot
{
    private const int Dot = 4, Across = 80, Down = 8, Top = 160;
    private const float Left = -159.5f;
    private const double Alike = 0.8;
    /// From its middle to its side, and where its top is.
    public const float Side = 521, WindowTop = 152;

    /// How bright each part of the words is.
    private static readonly double[] Words = (
        "11133111111111211111111111122221221211111111111111222211111111111111111111111111" +
        "13a65d3112111111111111111211211111211111113f791111111111111111111111111211111111" +
        "1c22244c22c3e7a12b8b218b93c2296586a6c42c311e115d1b59688b6289119416912b2875b3b971" +
        "2c22232b23a1e1c22a59327943bc275b23233b83222f9827c5b2223a748822ba27b91a492221a632" +
        "2f22332b32a1e9922a9c227a6385c76c33233883222e1424e4d2222a6488279d2748aa5822b4a752" +
        "2b92243c3391e1a61a47927944935e5b72443773332e23293c7a236a42681a1696527f2b52c3a541" +
        "22997a3377227427365265576463343267523562333c885535547526424636226651242267616651" +
        "22221222222222222222222222222222333223333322223332222222122222211112222211122121"
        ).Select(c => (double)Convert.ToInt32(c.ToString(), 16)).ToArray();

    /// `copy` gives a part of the game's picture.
    public static double Score(Size game, Func<Rectangle, Bitmap> copy)
    {
        float scale = TooltipSpot.Scale(game.Height);
        var part = new Rectangle((int)MathF.Round((StashSpot.ShopMiddle(game) + Left) * scale), (int)MathF.Round(Top * scale), (int)MathF.Ceiling(Across * Dot * scale), (int)MathF.Ceiling(Down * Dot * scale));
        if (part.X < 0 || part.Right > game.Width) return 0;
        using var picture = copy(part);
        return StashSpot.Likeness(StashSpot.Dots(RitualSpot.Pixels(picture), picture.Width, 0, 0, Across, Down, scale, Dot), Words);
    }

    public static bool IsOpen(Rectangle game) => Score(game.Size, part =>
    {
        var picture = new Bitmap(part.Width, part.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(picture);
        g.CopyFromScreen(game.X + part.X, game.Y + part.Y, 0, 0, part.Size);
        return picture;
    }) >= Alike;
}

/// Puts a button beside the open currency exchange that opens the prices. It looks at the screen once after the player presses
/// something, and not by itself.
class ExchangeHelper(string font, Settings settings, Func<string> keys, Action open) : IDisposable
{
    /// Time for the game to open or close the window after that.
    private const int Settle = 350;

    private readonly GlassWindow window = new(clickable: true);
    private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    private Rectangle game;
    private ExchangeButton? button;
    private long? lookAt;
    private bool held, away = true, looking, disposed;

    /// `area` is the game's, or null when it is not in front.
    public async void Follow(Rectangle? area)
    {
        if (area is not { } now || !settings.MarketButton) { away = true; window.Show(false); return; }
        bool down = Native.AnyHeld;
        // Coming back to the game takes a press as well.
        if (down && !held || away) lookAt = clock.ElapsedMilliseconds + (away ? 0 : Settle);
        (held, away) = (down, false);
        if (looking || lookAt is not { } at || clock.ElapsedMilliseconds < at) return;
        (looking, lookAt) = (true, null);
        try
        {
            bool isOpen = await Task.Run(() => ExchangeSpot.IsOpen(now));
            if (disposed) return;
            if (Native.GameArea() != now) isOpen = false;
            if (isOpen && (button is null || now != game))
            {
                window.Show(false);
                game = now;
                button = new(now.Size, font, keys);
                button.Pressed += open;
                window.Use(button, now.Location);
            }
            window.Show(isOpen);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or ArgumentException) { window.Show(false); } // No screen to look at, as when it is locked.
        finally { looking = false; }
    }

    public void Dispose()
    {
        disposed = true;
        window.Dispose();
    }
}

/// Made like the game's own "Show Stash" further down: a small chart in the same frame, brighter under the mouse, with its name above it.
class ExchangeButton : PanelView
{
    /// The left of that button, from the middle of the window, and how large it is.
    private const float Left = -601.5f, Top = 362, Side = 75;
    private const float NameHigh = 37, Gap = 8;

    private readonly PrivateFontCollection plain = new();
    private readonly Font written;
    private readonly Func<string> keys;

    public event Action? Pressed;

    public ExchangeButton(Size game, string fontPath, Func<string> keys) : base(game, null!, fontPath)
    {
        this.keys = keys;
        plain.AddFontFile(Path.Combine(Path.GetDirectoryName(fontPath)!, "Mate-Regular.ttf"));
        written = new Font(plain.Families[0], 27, GraphicsUnit.Pixel);
    }

    public override bool IsMoving => false;
    public override Task Search() => Task.CompletedTask;

    public override Bitmap Draw(double time, out Point corner)
    {
        bool over = Hover == "button";
        var name = "Currency Prices" + (keys() is { Length: > 0 } shown ? $" ({shown})" : "");
        float wide = Side, high = Side, x = StashSpot.ShopMiddle(Game) + Left, above = 0;
        using (var none = new Bitmap(1, 1))
        using (var g = Graphics.FromImage(none))
            if (over) (wide, above) = (g.MeasureString(name, written, int.MaxValue, Tight).Width + 20, NameHigh + Gap);
        // On a narrow screen the name starts at its edge.
        float from = Math.Max(0, x + Side / 2 - wide / 2), at = x - from;
        wide = Math.Max(wide, at + Side);
        var picture = new Bitmap((int)MathF.Ceiling(wide * Scale), (int)MathF.Ceiling((high + above) * Scale), PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(picture))
        {
            Prepare(g, Scale);
            if (over)
            {
                using (var back = new SolidBrush(Color.FromArgb(215, 0, 0, 0))) g.FillRectangle(back, 0, 0, wide, NameHigh);
                var size = g.MeasureString(name, written, int.MaxValue, Tight);
                g.DrawString(name, written, Brushes.White, (wide - size.Width) / 2, (NameHigh - size.Height) / 2, Tight);
            }
            DrawButton(g, at, above, over);
        }
        Spots.Clear();
        Spots.Add(new(new(at, above, Side, Side), () => Pressed?.Invoke(), Id: "button"));
        Origin = Point.Empty;
        corner = new((int)MathF.Round(from * Scale), (int)MathF.Round((Top - above) * Scale));
        return picture;
    }

    private static void DrawButton(Graphics g, float x, float y, bool over)
    {
        using (var rim = Round(x + 0.5f, y + 0.5f, Side - 1, 6))
        {
            using (var black = new SolidBrush(Rgb(0x080605))) g.FillPath(black, rim);
            using var edge = new Pen(Rgb(over ? 0x4a4238 : 0x332d27), 2.4f);
            g.DrawPath(edge, rim);
        }
        var inside = new RectangleF(x + 6, y + 6, Side - 12, Side - 12);
        using (var fill = new LinearGradientBrush(RectangleF.Inflate(inside, 0, 1), Color.Black, Color.Black, 90f)
            { InterpolationColors = new ColorBlend { Colors = over ? [Rgb(0x2a1103), Rgb(0x3a1c05), Rgb(0x6d2a0a)] : [Rgb(0x1c0a02), Rgb(0x291303), Rgb(0x4d1c08)], Positions = [0, 0.5f, 1] } })
            g.FillRectangle(fill, inside);
        using (var bar = new SolidBrush(Rgb(over ? 0x9a8150 : 0x745f39))) g.FillRectangle(bar, inside.X, inside.Y - 2, inside.Width, 4.5f);
        using (var bar = new SolidBrush(Rgb(over ? 0x9a4c0c : 0x783a08))) g.FillRectangle(bar, inside.X, inside.Bottom - 3, inside.Width, 4.5f);
        using (var sides = new Pen(Rgb(over ? 0x96857c : 0x7d6e67), 2))
        {
            g.DrawLine(sides, inside.X - 1.5f, inside.Y, inside.X - 1.5f, inside.Bottom);
            g.DrawLine(sides, inside.Right + 1.5f, inside.Y, inside.Right + 1.5f, inside.Bottom);
        }
        // The metal shines a little at the corners.
        using (var shine = new Pen(Color.FromArgb(over ? 230 : 190, 0xd8, 0xcc, 0xc6), 1.8f))
            foreach (var (sx, sy, dx, dy) in new[] { (inside.X - 1, inside.Y - 1, 1, 1), (inside.Right + 1, inside.Y - 1, -1, 1), (inside.X - 1, inside.Bottom + 1, 1, -1), (inside.Right + 1, inside.Bottom + 1, -1, -1) })
                g.DrawLines(shine, [new(sx + dx * 5, sy), new(sx, sy), new PointF(sx, sy + dy * 5)]);

        PointF At(float px, float py) => new(x + px, y + py);
        PointF[] axes = [At(18, 16), At(18, 57), At(59, 57)], line = [At(25, 47), At(34, 36), At(42, 42), At(56, 22)];
        PointF[] head = [At(60.5f, 16), At(58.5f, 29), At(48.5f, 21.5f)];
        // The same light around it.
        foreach (float wide in new[] { 17f, 15f, 13f, 11f, 9f, 7f })
            using (var glow = new Pen(Color.FromArgb(over ? 17 : 12, 255, 150, 30), wide) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLines(glow, axes);
                g.DrawLines(glow, line);
            }
        using var ink = new LinearGradientBrush(new RectangleF(x, y + 12, Side, Side - 24), Rgb(over ? 0xf0cd84 : 0xdca75c), Rgb(over ? 0xf3dfb4 : 0xdfbd8b), 90f);
        using (var thin = new Pen(ink, 3.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Miter }) g.DrawLines(thin, axes);
        using (var thick = new Pen(ink, 5) { StartCap = LineCap.Round, LineJoin = LineJoin.Round }) g.DrawLines(thick, line);
        g.FillPolygon(ink, head);
    }

    private static GraphicsPath Round(float x, float y, float side, float r)
    {
        var path = new GraphicsPath();
        path.AddArc(x, y, 2 * r, 2 * r, 180, 90);
        path.AddArc(x + side - 2 * r, y, 2 * r, 2 * r, 270, 90);
        path.AddArc(x + side - 2 * r, y + side - 2 * r, 2 * r, 2 * r, 0, 90);
        path.AddArc(x, y + side - 2 * r, 2 * r, 2 * r, 90, 90);
        path.CloseFigure();
        return path;
    }

    public override void Dispose()
    {
        written.Dispose();
        plain.Dispose();
        base.Dispose();
    }
}
