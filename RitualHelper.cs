using System.Diagnostics;
using System.Drawing.Imaging;

namespace PoETool;

/// Shows what the favours of a ritual are worth, on the items themselves. It only looks at the screen and at the prices that
/// PoETool has anyway: nothing is sent to the game or asked from the trade site.
class RitualHelper(string home, string font, Settings settings) : IDisposable
{
    /// How often it looks, in milliseconds.
    private const int Seldom = 300, Often = 80;

    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly GlassWindow tags = new(clickable: false), slider = new(clickable: true);
    private RitualPictures? pictures;
    private CurrencyPictures? logos;
    private RitualBoard? board;
    private RitualTagsView? tagsView;
    private RitualSliderView? sliderView;
    private Prices? prices;
    private Rectangle game;
    private PointF corner;
    private long lookAt;
    private bool open, looking, disposed;

    /// `area` is the game's, or null when it is not in front.
    public async void Follow(Rectangle? area)
    {
        if (area is not { } now || !settings.RitualPrices) { Away(); return; }
        if (looking || clock.ElapsedMilliseconds < lookAt) return;
        looking = true;
        try
        {
            var (at, changed) = await Task.Run(() => Look(now));
            if (disposed) return;
            // While that ran the game may have gone to the back.
            if (Native.GameArea() != now || at is not { } where) { Away(); return; }
            if (tagsView is null || sliderView is null || now != game || IsElsewhere(where)) { Prepare(now, where); changed = true; }
            if (!open)
            {
                open = changed = true;
                // The money's own pictures: the names have to do until they are here.
                _ = logos!.Load(Rates.Names).ContinueWith(_ => { if (!disposed) { DrawTags(); slider.Draw(); } }, TaskScheduler.FromCurrentSynchronizationContext());
            }
            if (changed) DrawTags();
            tags.Show(true);
            slider.Show(true);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or ArgumentException) { Away(); } // No screen to look at, as when it is locked.
        finally
        {
            looking = false;
            lookAt = clock.ElapsedMilliseconds + (open ? Often : Seldom);
        }
    }

    private bool IsElsewhere(PointF where) => Math.Abs(where.X - corner.X) > 6 || Math.Abs(where.Y - corner.Y) > 6;

    /// Where the grid is, or null when no ritual is open; and whether other prices should be shown now.
    private (PointF? Corner, bool Changed) Look(Rectangle now)
    {
        var found = RitualSpot.Find(now.Size, part => Copy(now, part))?.Corner;
        // The tooltip of an item can hide the title.
        if (found is null && !open) return (null, false);
        if (pictures is null)
        {
            pictures = new(Path.Combine(home, "data", "pictures.bin"));
            logos = new(TradeData.Load(Path.Combine(home, "data", "trade.json")).Currencies, Path.Combine(Installation.Home, "currency"));
        }
        if (board is null || now != game || found is { } moved && IsElsewhere(moved)) board = new(pictures);
        var where = found is { } f && (now != game || IsElsewhere(f)) ? f : corner;
        float scale = TooltipSpot.Scale(now.Height);
        var around = Rectangle.Intersect(RitualSpot.Around(where, scale), new(Point.Empty, now.Size));
        using var picture = Copy(now, around);
        bool changed = board.Look(RitualSpot.Pixels(picture), picture.Width, where.X - around.X, where.Y - around.Y, scale);
        return (found is null && !board.Shown.Any() ? null : where, changed);
    }

    private void Prepare(Rectangle now, PointF where)
    {
        tags.Show(false);
        slider.Show(false);
        (game, corner, prices) = (now, where, FilterUpdater.NewestPrices());
        float scale = TooltipSpot.Scale(now.Height);
        tagsView = new(now.Size, logos!, font, prices) { From = RitualStops.Exalted(settings.RitualFrom, prices.Divine) };
        sliderView = new(now.Size, logos!, font, where.X / scale + RitualSpot.Across * RitualSpot.Cell / 2, settings.RitualFrom);
        sliderView.Moved += stop =>
        {
            settings.RitualFrom = stop;
            tagsView.From = RitualStops.Exalted(stop, prices.Divine);
            DrawTags();
        };
        tags.Use(tagsView, Point.Round(new PointF(now.X + where.X, now.Y + where.Y)));
        slider.Use(sliderView, now.Location);
        slider.Released = settings.Save;
    }

    private void DrawTags()
    {
        if (tagsView is null || board is null) return;
        tagsView.Items = [.. board.Shown];
        tags.Draw();
    }

    private void Away()
    {
        if (!open) return;
        open = false;
        tags.Show(false);
        slider.Show(false);
        // Another day, or after a reroll of the prices, the next one starts with new ones.
        if (prices is not null && DateTimeOffset.UtcNow - prices.Date > TimeSpan.FromHours(20)) tagsView = null;
    }

    private static Bitmap Copy(Rectangle game, Rectangle part)
    {
        var picture = new Bitmap(part.Width, part.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(picture);
        g.CopyFromScreen(game.X + part.X, game.Y + part.Y, 0, 0, part.Size);
        return picture;
    }

    public void Dispose()
    {
        disposed = true;
        tags.Dispose();
        slider.Dispose();
    }
}

/// Shows a picture over the game without ever taking the keyboard from it.
class GlassWindow : Form
{
    private readonly bool clickable;
    private bool shown;
    private PanelView? view;
    private Point origin;

    /// The mouse let go of the slider, or turned its wheel.
    public Action? Released;

    public GlassWindow(bool clickable)
    {
        this.clickable = clickable;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Text = "PoETool ritual";
        _ = Handle;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST | (clickable ? 0 : Native.WS_EX_TRANSPARENT);
            return p;
        }
    }

    /// `from`: what the view's corner counts from, on the screen.
    public void Use(PanelView next, Point from)
    {
        view?.Dispose();
        (view, origin) = (next, from);
        view.Changed += Draw;
    }

    public void Show(bool show)
    {
        if (show == shown || view is null) return;
        shown = show;
        if (!show) { Native.ShowWindow(Handle, 0); return; }
        Draw();
        Native.ShowWindow(Handle, Native.SW_SHOWNOACTIVATE);
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOMOVE | Native.SWP_NOACTIVATE);
    }

    public void Draw()
    {
        if (!shown || IsDisposed) return;
        using var picture = view!.Draw(0, out var corner);
        Native.SetLayeredPicture(Handle, picture, new Point(origin.X + corner.X, origin.Y + corner.Y));
    }

    protected override void OnMouseDown(MouseEventArgs e) => Hold(e, true);

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        Hold(e, false);
        Released?.Invoke();
    }

    private void Hold(MouseEventArgs e, bool held)
    {
        if (e.Button != MouseButtons.Left || view is not RitualSliderView slider) return;
        slider.Held = held;
        if (held) slider.Pull(e.X);
        Draw();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        view?.Move(e.Location);
        Cursor = Cursors.Hand;
        if (view is RitualSliderView { Held: true } slider) slider.Pull(e.X);
    }

    protected override void OnMouseLeave(EventArgs e) => view?.Move(new Point(-1, -1));

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        view?.Wheel(e.Location, Math.Sign(e.Delta));
        Released?.Invoke();
    }

    /// Clicks must not take the keyboard from the game.
    protected override void WndProc(ref Message m)
    {
        const int MouseActivate = 0x21, NoActivate = 3;
        if (m.Msg == MouseActivate) { m.Result = NoActivate; return; }
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { shown = false; view?.Dispose(); view = null; }
        base.Dispose(disposing);
    }
}
