using System.Diagnostics;
using System.Drawing.Imaging;

namespace PoETool;

/// Shows what things in one of the game's windows are worth, with a slider for what gets a frame. It only looks at the screen and
/// at the prices that PoETool has anyway: nothing is sent to the game or asked from the trade site.
abstract class PriceOverlay(string font, Settings settings, Lazy<CurrencyPictures> logos) : IDisposable
{
    /// How often it looks, in milliseconds.
    private const int Seldom = 300, Often = 80;

    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly GlassWindow tags = new(clickable: false), slider = new(clickable: true);
    private PriceTagsView? tagsView;
    private PriceSliderView? sliderView;
    private Prices? prices;
    private long lookAt;
    private bool looking, disposed;

    /// Where the game was at the last look, and where the prices start in it, in pixels.
    protected Rectangle Game { get; private set; }
    protected PointF Corner { get; private set; }
    protected bool IsOpen { get; private set; }

    /// Where the prices start, or null when the window is not open; and whether other prices should be shown now. Runs on another thread.
    protected abstract (PointF? Corner, bool Changed) Look(Rectangle game);
    protected abstract PriceTagsView NewTags(Size game, CurrencyPictures logos, string font, Prices prices);
    /// Gives the view what was seen.
    protected abstract void Fill(PriceTagsView view);
    /// After every look while the window is open, and once it is closed.
    protected virtual void Looked(Prices prices, CurrencyPictures logos) { }
    protected virtual void Closed() { }
    /// What to say under the slider.
    protected virtual string? Note(PriceTagsView view) => null;
    /// The middle of the slider's top.
    protected abstract PointF SliderAt(PointF corner, float scale);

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
            if (tagsView is null || sliderView is null || now != Game || IsElsewhere(where)) { Prepare(now, where); changed = true; }
            if (!IsOpen)
            {
                IsOpen = changed = true;
                // Another of these windows may have moved it.
                sliderView!.Go(settings.RitualFrom);
                // The money's own pictures: the names have to do until they are here.
                _ = logos.Value.Load(Rates.Names).ContinueWith(_ => { if (!disposed) { DrawTags(); slider.Draw(); } }, TaskScheduler.FromCurrentSynchronizationContext());
            }
            if (changed) DrawTags();
            tags.Show(true);
            slider.Show(true);
            Looked(prices!, logos.Value);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or ArgumentException) { Away(); } // No screen to look at, as when it is locked.
        finally
        {
            looking = false;
            lookAt = clock.ElapsedMilliseconds + (IsOpen ? Often : Seldom);
        }
    }

    protected bool IsElsewhere(PointF where) => Math.Abs(where.X - Corner.X) > 6 || Math.Abs(where.Y - Corner.Y) > 6;

    private void Prepare(Rectangle now, PointF where)
    {
        tags.Show(false);
        slider.Show(false);
        (Game, Corner, prices) = (now, where, FilterUpdater.NewestPrices());
        tagsView = NewTags(now.Size, logos.Value, font, prices);
        tagsView.From = RitualStops.Exalted(settings.RitualFrom, prices.Divine);
        sliderView = new(now.Size, logos.Value, font, SliderAt(where, TooltipSpot.Scale(now.Height)), settings.RitualFrom);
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
        if (tagsView is null) return;
        Fill(tagsView);
        tags.Draw();
        if (sliderView is null || sliderView.Note == Note(tagsView)) return;
        sliderView.Note = Note(tagsView);
        slider.Draw();
    }

    private void Away()
    {
        if (!IsOpen) return;
        IsOpen = false;
        tags.Show(false);
        slider.Show(false);
        Closed();
        // The next one starts with new prices when these are of another day.
        if (prices is not null && DateTimeOffset.UtcNow - prices.Date > TimeSpan.FromHours(20)) tagsView = null;
    }

    protected static Bitmap Copy(Rectangle game, Rectangle part)
    {
        var picture = new Bitmap(part.Width, part.Height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(picture);
        g.CopyFromScreen(game.X + part.X, game.Y + part.Y, 0, 0, part.Size);
        return picture;
    }

    public virtual void Dispose()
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
    /// While what it shows moves.
    private readonly System.Windows.Forms.Timer frames = new() { Interval = 16 };

    /// The mouse let go of the slider, or turned its wheel.
    public Action? Released;

    public GlassWindow(bool clickable)
    {
        this.clickable = clickable;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Text = "PoETool prices";
        _ = Handle;
        frames.Tick += (_, _) => Draw();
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
        if (!show) { frames.Stop(); Native.ShowWindow(Handle, 0); return; }
        Draw();
        Native.ShowWindow(Handle, Native.SW_SHOWNOACTIVATE);
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOMOVE | Native.SWP_NOACTIVATE);
    }

    public void Draw()
    {
        if (!shown || IsDisposed) return;
        // Asked first, so that the last picture is the finished one.
        frames.Enabled = view!.IsMoving;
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
        if (e.Button != MouseButtons.Left) return;
        if (view is not PriceSliderView slider) { if (held) view?.Click(e.Location); return; }
        slider.Held = held;
        if (held) slider.Pull(e.X);
        Draw();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        view?.Move(e.Location);
        Cursor = view is PriceSliderView || view?.IsClickable(e.Location) == true ? Cursors.Hand : Cursors.Default;
        if (view is PriceSliderView { Held: true } slider) slider.Pull(e.X);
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
        if (disposing) { shown = false; frames.Dispose(); view?.Dispose(); view = null; }
        base.Dispose(disposing);
    }
}
