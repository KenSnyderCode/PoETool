namespace PoETool;

/// The prices on the favours of a ritual.
class RitualHelper(string home, string font, Settings settings, Lazy<CurrencyPictures> logos) : PriceOverlay(font, settings, logos)
{
    private RitualPictures? pictures;
    private RitualBoard? board;

    protected override (PointF? Corner, bool Changed) Look(Rectangle now)
    {
        var found = RitualSpot.Find(now.Size, part => Copy(now, part))?.Corner;
        // The tooltip of an item can hide the title.
        if (found is null && !IsOpen) return (null, false);
        pictures ??= new(Path.Combine(home, "data", "pictures.bin"));
        if (board is null || now != Game || found is { } moved && IsElsewhere(moved)) board = new(pictures);
        var where = found is { } f && (now != Game || IsElsewhere(f)) ? f : Corner;
        float scale = TooltipSpot.Scale(now.Height);
        var around = Rectangle.Intersect(RitualSpot.Around(where, scale), new(Point.Empty, now.Size));
        using var picture = Copy(now, around);
        bool changed = board.Look(RitualSpot.Pixels(picture), picture.Width, where.X - around.X, where.Y - around.Y, scale);
        return (found is null && !board.Shown.Any() ? null : where, changed);
    }

    protected override PriceTagsView NewTags(Size game, CurrencyPictures logos, string font, Prices prices) => new RitualTagsView(game, logos, font, prices);
    protected override void Fill(PriceTagsView view) => ((RitualTagsView)view).Items = [.. board!.Shown];
    protected override PointF SliderAt(PointF corner, float scale) => new(corner.X / scale + RitualSpot.Across * RitualSpot.Cell / 2, 1212);
}
