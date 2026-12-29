using System.Diagnostics;
using System.Drawing.Imaging;

namespace PoETool;

/// The prices of the rewards for runeshape combinations.
class RuneHelper(string font, Settings settings, Lazy<CurrencyPictures> logos) : PriceOverlay(font, settings, logos)
{
    private readonly RuneBoard board = new();

    protected override (PointF? Corner, bool Changed) Look(Rectangle now)
    {
        if (RuneSpot.Find(now.Size, part => Copy(now, part))?.Corner is not { } found) return (null, false);
        var where = now != Game || IsElsewhere(found) ? found : Corner;
        float scale = TooltipSpot.Scale(now.Height);
        // Just opened: nothing of the page that was open before.
        if (!IsOpen) board.Clear();
        using var page = Copy(now, RuneSpot.PageIn(where, scale));
        return (where, board.Look(page, scale, FilterUpdater.NewestPrices));
    }

    protected override PriceTagsView NewTags(Size game, CurrencyPictures logos, string font, Prices prices) => new RuneTagsView(game, logos, font, prices);
    protected override void Fill(PriceTagsView view) 
    {
        var tags = (RuneTagsView)view;
        tags.Paper = board.Paper;
        tags.Rewards = board.Rewards;
    }
    protected override PointF SliderAt(PointF corner, float scale) => new(corner.X / scale + RuneSpot.SliderTop.X, corner.Y / scale + RuneSpot.SliderTop.Y);
}

/// The price of all of a reward in ink on its line, after the runes, and a bright frame around the ones that are worth it.
class RuneTagsView(Size game, CurrencyPictures logos, string font, Prices prices) : PriceTagsView(game, logos, font, prices)
{
    private static readonly Color Pencil = Rgb(0x6d6254);

    /// What the scraps beside the book are made of.
    public RunePaper? Paper;

    private List<RuneReward> rewards = [];
    private readonly Stopwatch shown = new();
    private Bitmap? whole;
    private int seed;

    /// Others than before appear bit by bit.
    public List<RuneReward> Rewards
    {
        get => rewards;
        set
        {
            if (value != rewards) { shown.Restart(); seed = Random.Shared.Next(100_000); }
            rewards = value;
            whole?.Dispose();
            whole = null;
        }
    }

    public override bool IsMoving => rewards.Count > 0 && shown.IsRunning && shown.Elapsed.TotalSeconds < RuneMagic.Lasts(rewards.Count);

    public override Bitmap Draw(double time, out Point corner)
    {
        corner = Point.Empty;
        whole ??= Whole();
        return IsMoving ? DrawAt(shown.Elapsed.TotalSeconds) : (Bitmap)whole.Clone();
    }

    /// As it looks this many seconds after the prices were found.
    public Bitmap DrawAt(double seconds) => RuneMagic.Appear(whole ??= Whole(), rewards, [.. rewards.Select(Rank)], Scale, seconds, seed);

    private RuneRank Rank(RuneReward reward) => RuneRank.Of(reward.Whole, Rates.Divine);

    private Bitmap Whole()
    {
        var picture = new Bitmap((int)MathF.Ceiling((RunePaper.Left + RunePaper.Wide + 8) * Scale), (int)MathF.Ceiling((RuneSpot.Names.Bottom + 20) * Scale), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(picture);
        Prepare(g, Scale);
        foreach (var reward in rewards)
        {
            if (!Write(g, reward, reward.Free, 0.78f))
            {
                // No room on the line, so on a scrap of the same paper that sticks out of the book.
                var scrap = new RectangleF(RunePaper.Left, (reward.Top + reward.Bottom - RunePaper.High) / 2, RunePaper.Wide, RunePaper.High);
                using (var torn = (Paper ?? RunePaper.Plain).Scrap(Scale, (int)reward.Middle)) g.DrawImage(torn, scrap.X, scrap.Y, torn.Width / Scale, torn.Height / Scale);
                Write(g, reward, scrap with { Width = scrap.Width - RunePaper.Shadow }, 0);
            }
            if (reward.Each is not null && reward.Whole >= From) DrawFrame(g, new(RuneSpot.LineLeft - 1, reward.Top - 1, RuneSpot.LineRight - RuneSpot.LineLeft + 2, reward.Bottom - reward.Top + 2), Rank(reward) is { Bold: > 0.6f } dear ? dear.Glow : Bright);
        }
        return picture;
    }

    /// False when it would have to be smaller than that.
    private bool Write(Graphics g, RuneReward reward, RectangleF paper, float smallest)
    {
        const float Before = 8;
        var rank = Rank(reward);
        var money = Worth(reward.Whole, Rates);
        object[] Pieces(float size) => reward.Each is null ? [("no price", Pencil, size * 0.72f)] : [(Short(money), rank.Ink, size), .. reward.Varies ? new object[] { ("+", rank.Ink, size) } : []];
        float wide = Pieces(rank.Size).Sum(p => Measure(g, p)), room = paper.Width - 2 * Before, fit = Math.Min(1, room / wide);
        if (fit < smallest) return false;
        float x = paper.X + (paper == reward.Free ? Before : (paper.Width - wide * fit) / 2), middle = paper.Y + paper.Height / 2;
        // Bolder by writing the number again beside itself.
        if (reward.Each is not null)
            for (float more = rank.Bold; more > 0; more -= 0.4f) Text(g, Short(money).Shown, rank.Size * fit, rank.Ink, x + more, middle);
        foreach (var piece in Pieces(rank.Size * fit)) x = Piece(g, piece, x, middle, c => c, 255);
        return true;
    }

    public override void Dispose() { whole?.Dispose(); base.Dispose(); }
}
