using System.Diagnostics;

namespace PoETool;

/// Searches in the open stash or a shop with a click: buttons under the stash tab for waystones, and a list that opens when
/// the player clicks in the game's search box. Both fill in that box. The game keeps the keyboard, except while a number is typed.
class StashHelper : IDisposable
{
    /// How often it looks for the stash, in milliseconds: seldom while it is closed, so playing costs nothing.
    private const int Seldom = 300, Often = 80;
    /// How long after a search the box may still look empty.
    private const int Settle = 1200;
    /// For how long the mouse can slip off the list.
    private const int Slip = 400;
    /// The game's search box without its cross, all of it, and where the items are. For a game 1440 pixels high.
    private RectangleF Box => place == StashPlace.Shop ? new(ShopMiddle - 180, 1156, 318, 46) : new(547, 1174, 281, 40);
    private RectangleF WholeBox => place == StashPlace.Shop ? new(ShopMiddle - 190, 1150, 380, 58) : new(300, 1170, 570, 48);
    private RectangleF Items => place == StashPlace.Shop ? new(ShopMiddle - 460, 290, 920, 850) : new(0, 370, 885, 645);
    private float ShopMiddle => StashSpot.ShopMiddle(game.Size);

    private readonly Settings settings;
    private readonly string font;
    private readonly Action<string> say;
    private readonly PriceCheck prices;
    private readonly List<StashTerm> terms = StashSearch.Terms();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly System.Windows.Forms.Timer soon = new() { Interval = 350 };
    private readonly StashWindow bar = new(), list = new();
    private Rectangle game;
    private nint gameWindow;
    private long lookAt, searchedAt, leftAt;
    private StashPlace place;
    private bool open, maps, listWanted, visited, held, looking, sending, again, unsent, disposed;

    public StashHelper(Settings settings, string font, Action<string> say, PriceCheck prices)
    {
        this.prices = prices;
        (this.settings, this.font, this.say) = (settings, font, say);
        foreach (var term in terms) if (settings.StashNumbers.TryGetValue(term.Id, out int least)) term.Set(least);
        soon.Tick += (_, _) => { soon.Stop(); Send(); };
        foreach (var window in new[] { bar, list }) window.TypingEnded += () => { if (unsent) Send(); else Native.BringToFront(gameWindow); };
    }

    /// `area` is the game's, or null when it is not in front.
    public async void Follow(Rectangle? area)
    {
        // A number is typed, or the keyboard is on its way back to the game.
        if (sending || Native.IsInFront(bar.Handle) || Native.IsInFront(list.Handle)) return;
        if (area is not { } now || !settings.StashButtons) { Away(); return; }
        if (open) FollowMouse();
        if (looking || clock.ElapsedMilliseconds < lookAt) return;
        looking = true;
        try
        {
            var spot = await Task.Run(() => StashSpot.Look(now));
            if (disposed || sending || Native.IsInFront(bar.Handle) || Native.IsInFront(list.Handle)) return;
            // While that ran the game may have gone to the back.
            if (Native.GameArea() != now || !spot.Open) { Away(); return; }
            if (!open || now != game || spot.Place != place) Begin(now, spot.Place);
            // The tooltip of an item can lie over the tiers, so while the mouse is on the items the tab stays what it was.
            // And nobody changes the tab with the mouse on our own buttons.
            if (spot.IsMaps || !IsMouseIn(Items) && !bar.HasMouse && !list.HasMouse) maps = spot.IsMaps;
            // Cleared in the game itself.
            if (!spot.HasText && !soon.Enabled && clock.ElapsedMilliseconds > searchedAt + Settle && terms.Any(t => t.On))
            {
                foreach (var term in terms) term.On = false;
                Redraw();
            }
            bar.Show(maps && !spot.Covered);
            list.Show(listWanted);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or ArgumentException) { Away(); } // No screen to look at, as when it is locked.
        finally
        {
            looking = false;
            lookAt = clock.ElapsedMilliseconds + (open ? Often : Seldom);
        }
    }

    private void Begin(Rectangle now, StashPlace at)
    {
        Away();
        if (now.Size != game.Size || bar.View is null) bar.Use(Prepared(new StashBarView(terms, now.Size, font), bar));
        if (now.Size != game.Size || at != place || list.View is null) list.Use(Prepared(new StashListView(terms, now.Size, font, at == StashPlace.Shop), list));
        place = at;
        (game, gameWindow, open, held) = (now, Native.FrontWindow, true, Native.LeftHeld);
        (bar.Game, list.Game) = (now.Location, now.Location);
    }

    private StashPanel Prepared(StashPanel view, StashWindow window)
    {
        view.SearchWanted += Search;
        view.TypingStarted += () => Native.BringToFront(window.Handle);
        return view;
    }

    private void Away()
    {
        if (!open) return;
        open = listWanted = maps = false;
        soon.Stop();
        bar.Show(false);
        list.Show(false);
    }

    /// The list opens with a click in the search box. It goes when the player clicks anywhere else, or was on it and goes back
    /// to the items. On the way to it the mouse may cross them, as in a shop.
    private void FollowMouse()
    {
        bool down = Native.LeftHeld, pressed = down && !held;
        held = down;
        bool before = listWanted;
        if (pressed && IsMouseIn(Box)) { (listWanted, visited) = (true, false); Tell(""); }
        else if (list.HasMouse) (visited, leftAt) = (true, clock.ElapsedMilliseconds);
        else if (visited && IsMouseIn(Items) && clock.ElapsedMilliseconds > leftAt + Slip || pressed && !IsMouseIn(WholeBox) && !list.HasMouse && !bar.HasMouse) listWanted = false;
        if (listWanted != before) list.Show(listWanted);
    }

    private bool IsMouseIn(RectangleF area)
    {
        float scale = TooltipSpot.Scale(game.Height);
        var mouse = Cursor.Position;
        return area.Contains((mouse.X - game.X) / scale, (mouse.Y - game.Y) / scale);
    }

    private void Tell(string message)
    {
        if (list.View is StashListView view) view.Message = message;
    }

    private void Redraw()
    {
        bar.Draw();
        list.Draw();
    }

    private void Search(StashTerm? because, bool wait)
    {
        Tell("");
        if (because is { On: true })
        {
            foreach (var other in terms) if (other.Id == because.Opposite) other.On = false;
            if (StashSearch.Text(terms).Length > StashSearch.Longest)
            {
                because.On = false;
                Tell("Too long for the game's search");
                listWanted = true;
                list.Show(true);
                // What it had been before is still in the game's box.
                wait = false;
            }
        }
        Redraw();
        soon.Stop();
        if (wait) soon.Start(); else Send();
    }

    /// Puts the search in the game's box, once for each click.
    private async void Send()
    {
        // The newest one follows when the one before is in.
        if (sending) { again = true; return; }
        sending = unsent = true;
        try
        {
            do
            {
                again = false;
                foreach (var term in terms) if (term.HasNumber) settings.StashNumbers[term.Id] = term.Least;
                settings.Save();
                // After typing a number the keyboard has to go back to the game first.
                if (Native.IsInFront(bar.Handle) || Native.IsInFront(list.Handle)) Native.BringToFront(gameWindow);
                for (int i = 0; i < 40 && !Native.IsInFront(gameWindow); i++) await Task.Delay(10);
                if (!Native.IsInFront(gameWindow) || !open) return;
                string held = Native.HeldKeys;
                var before = Native.GameArea();
                // A pinned price check can lie over the search box.
                using var away = prices.StayOutOfPictures();
                if (prices.AnyPinned) await Task.Delay(40);
                bool arrived = await GameSearch.Fill(StashSearch.Text(terms), game);
                Note(held, before, arrived);
                if (!arrived)
                {
                    Tell("That didn't reach the search box. Is the chat open?");
                    listWanted = true;
                    list.Show(true);
                    list.Draw();
                }
                unsent = false;
                searchedAt = clock.ElapsedMilliseconds;
            }
            while (again);
        }
        catch (Exception e) { say(e.Message); }
        finally { sending = false; }
    }

    /// Whether the game's window stayed as it was, to find out what goes wrong on other computers; not what was searched.
    private static async void Note(string held, Rectangle? before, bool arrived)
    {
        await Task.Delay(700);
        var after = Native.GameArea();
        string result = after == before ? "window unchanged" : after is null ? $"the game left the front, {Native.FrontProgram} came" : $"window became {after}";
        try { File.AppendAllText(Path.Combine(Installation.Home, "search-log.txt"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} PoETool {Updater.Current}, window {before}, held: {held}, {result}{(arrived ? "" : ", the text did not reach the search box")}{Environment.NewLine}"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        disposed = true;
        soon.Dispose();
        bar.Dispose();
        list.Dispose();
    }
}

/// Shows one of the stash panels over the game, without taking the keyboard from it.
class StashWindow : Form
{
    private bool shown;

    public StashPanel? View { get; private set; }
    /// Where the game is on the screen.
    public Point Game;
    /// Esc while typing.
    public event Action? TypingEnded;

    public StashWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Text = "PoETool stash search";
        _ = Handle;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST;
            return p;
        }
    }

    public bool HasMouse => shown && View is not null && new Rectangle(Game.X + View.Place.X, Game.Y + View.Place.Y, View.Place.Width, View.Place.Height).Contains(Cursor.Position);

    public void Use(StashPanel view)
    {
        View?.Dispose();
        View = view;
        view.Changed += Draw;
    }

    public void Show(bool show)
    {
        if (show == shown || View is null) return;
        shown = show;
        if (!show)
        {
            View.FinishTyping(false);
            View.Move(new Point(-1, -1));
            Native.ShowWindow(Handle, 0);
            return;
        }
        Draw();
        Native.ShowWindow(Handle, Native.SW_SHOWNOACTIVATE);
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOMOVE | Native.SWP_NOACTIVATE);
    }

    public void Draw()
    {
        if (!shown || IsDisposed) return;
        using var picture = View!.Draw(0, out var corner);
        Native.SetLayeredPicture(Handle, picture, new Point(Game.X + corner.X, Game.Y + corner.Y));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        View?.Move(e.Location);
        Cursor = View?.IsClickable(e.Location) == true ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e) => View?.Move(new Point(-1, -1));

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) View?.Click(e.Location);
    }

    protected override void OnMouseWheel(MouseEventArgs e) => View?.Wheel(e.Location, Math.Sign(e.Delta));

    protected override bool ProcessCmdKey(ref Message m, Keys pressed)
    {
        if (View?.IsTyping != true) return true;
        if (pressed is not (Keys.Escape or Keys.Enter or Keys.Tab)) return false; // It comes back as a character.
        View.FinishTyping(pressed != Keys.Escape);
        if (pressed == Keys.Escape) TypingEnded?.Invoke();
        return true;
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        View?.Type(e.KeyChar);
        e.Handled = true;
    }

    /// A click in the game or another window ends the typing, and leaves things as they were.
    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        View?.FinishTyping(false);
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
        if (disposing) { shown = false; View?.Dispose(); View = null; }
        base.Dispose(disposing);
    }
}

/// Fills in the game's search box with its own keys, as a player would: Ctrl+F, paste, Enter.
static class GameSearch
{
    /// How long the game gets to show what was typed, in milliseconds.
    private const int Patience = 600;

    /// False when it did not get there, as when the player is typing in the chat.
    public static async Task<bool> Fill(string text, Rectangle game)
    {
        // When something covers the box there is no telling, so then it goes on.
        async Task<bool> BoxHas(bool wanted)
        {
            for (var clock = Stopwatch.StartNew(); ; await Task.Delay(25))
            {
                var spot = await Task.Run(() => StashSpot.Look(game));
                if (!spot.Open || spot.HasText == wanted) return true;
                if (clock.ElapsedMilliseconds > Patience) return false;
            }
        }
        bool had = await Task.Run(() => StashSpot.Look(game).HasText);
        if (text == "") return await Native.PressSearch(paste: false, had, BoxHas);
        var before = Kept();
        await Retry(() => Clipboard.SetText(text));
        bool arrived = await Native.PressSearch(paste: true, had, BoxHas);
        // What was on the clipboard comes back once the game has read ours.
        await Task.Delay(120);
        if (before is not null) await Retry(() => Clipboard.SetDataObject(before, true));
        return arrived;
    }

    /// Null when it was empty or something that can't be put back.
    private static DataObject? Kept()
    {
        try
        {
            if (Clipboard.ContainsText()) return new DataObject(DataFormats.UnicodeText, Clipboard.GetText());
            if (Clipboard.ContainsFileDropList()) { var files = new DataObject(); files.SetFileDropList(Clipboard.GetFileDropList()); return files; }
            if (Clipboard.GetImage() is { } image) return new DataObject(DataFormats.Bitmap, image);
        }
        catch (System.Runtime.InteropServices.ExternalException) { }
        return null;
    }

    /// Another program can have the clipboard open for a moment.
    private static async Task Retry(Action action)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { action(); return; }
            catch (System.Runtime.InteropServices.ExternalException) when (attempt < 10) { }
            await Task.Delay(20);
        }
    }
}
