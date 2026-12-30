namespace PoETool;

/// The prices on the favours of a ritual.
class RitualHelper(string home, string font, Settings settings, Lazy<CurrencyPictures> logos) : PriceOverlay(font, settings, logos)
{
    private RitualPictures? pictures;
    private RitualBoard? board;
    private readonly DeferredList deferred = DeferredList.Load();
    private readonly GlassWindow list = new(clickable: true);
    private DeferredView? view;
    private (Rectangle Game, PointF Corner, Prices Prices) madeFor;

    protected override (PointF? Corner, bool Changed) Look(Rectangle now)
    {
        var found = RitualSpot.Find(now.Size, part => Copy(now, part))?.Corner;
        // The tooltip of an item can hide the title.
        if (found is null && !IsOpen) return (null, false);
        pictures ??= new(Path.Combine(home, "data", "pictures.bin"));
        if (board is null || !IsOpen || now != Game || found is { } moved && IsElsewhere(moved)) board = new(pictures);
        var where = found is { } f && (now != Game || IsElsewhere(f)) ? f : Corner;
        float scale = TooltipSpot.Scale(now.Height);
        var around = Rectangle.Intersect(RitualSpot.Around(where, scale), new(Point.Empty, now.Size));
        using var picture = Copy(now, around);
        bool changed = board.Look(RitualSpot.Pixels(picture), picture.Width, where.X - around.X, where.Y - around.Y, scale);
        return (found is null && !board.Shown.Any() ? null : where, changed);
    }

    protected override void Looked(Prices prices, CurrencyPictures logos)
    {
        bool changed = deferred.Update(board!.All, prices.League);
        if (board.Left is { } left && RitualPrice.Of(left, prices) is { } price && price.Most >= Math.Min(RitualStops.Exalted(settings.RitualFrom, prices.Divine), RitualStops.Exalted(RitualStops.Usual, prices.Divine)))
            changed |= deferred.Left(left, prices.League);
        if (view is null || madeFor != (Game, Corner, prices))
        {
            madeFor = (Game, Corner, prices);
            list.Show(false);
            view = new(Game.Size, logos, font, prices, deferred, Corner);
            list.Use(view, Game.Location);
        }
        else if (changed) list.Draw();
        list.Show(!view.IsEmpty);
    }

    protected override void Closed()
    {
        list.Show(false);
        deferred.Close();
    }

    public override void Dispose()
    {
        list.Dispose();
        base.Dispose();
    }

    protected override PriceTagsView NewTags(Size game, CurrencyPictures logos, string font, Prices prices) => new RitualTagsView(game, logos, font, prices);
    protected override void Fill(PriceTagsView view) => ((RitualTagsView)view).Items = [.. board!.Shown];
    protected override string? Note(PriceTagsView view) => ((RitualTagsView)view).AnyToCheck ? "Could be a cheaper one: hover it" : null;
    protected override PointF SliderAt(PointF corner, float scale) => new(corner.X / scale + RitualSpot.Across * RitualSpot.Cell / 2, 1212);
}
