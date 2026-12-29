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
        using var names = Copy(now, RuneSpot.NamesIn(where, scale));
        return (where, board.Look(names, scale, FilterUpdater.NewestPrices));
    }

    protected override PriceTagsView NewTags(Size game, CurrencyPictures logos, string font, Prices prices) => new RuneTagsView(game, logos, font, prices);
    protected override void Fill(PriceTagsView view) => ((RuneTagsView)view).Rewards = board.Rewards;
    protected override PointF SliderAt(PointF corner, float scale) => new(corner.X / scale + RuneSpot.SliderTop.X, corner.Y / scale + RuneSpot.SliderTop.Y);
}

/// The price of all of a reward beside its line, and a bright frame around the ones that are worth it.
class RuneTagsView(Size game, CurrencyPictures logos, string font, Prices prices) : PriceTagsView(game, logos, font, prices)
{
    private const float Wide = 96, High = 32;

    public List<RuneReward> Rewards = [];

    public override Bitmap Draw(double time, out Point corner)
    {
        corner = Point.Empty;
        var picture = new Bitmap((int)MathF.Ceiling((RuneSpot.LineRight + Wide + 8) * Scale), (int)MathF.Ceiling((RuneSpot.Names.Bottom + 20) * Scale), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(picture);
        Prepare(g, Scale);
        foreach (var reward in Rewards)
        {
            bool good = reward.Whole >= From;
            DrawPrice(g, new(RuneSpot.LineRight + 6, reward.Middle - High / 2, Wide, High), reward.Whole, false, good);
            if (good) DrawFrame(g, new(RuneSpot.LineLeft - 1, reward.Middle - RuneSpot.LineHigh / 2 - 1, RuneSpot.LineRight - RuneSpot.LineLeft + 2, RuneSpot.LineHigh + 2));
        }
        return picture;
    }
}
