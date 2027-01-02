using System.Diagnostics;

namespace PoETool;

/// The price check's window, over the game. It takes the keyboard and the mouse while it is open, so nothing
/// that is clicked or typed here reaches the game. Esc or a click beside it closes it. It can be dragged by any part
/// that is not there to click on, such as the item's name.
/// With a click on its pin it stays, and the game gets the keyboard and the mouse back; another click closes it.
class PricePanel : Form
{
    private readonly PanelView view;
    private readonly Rectangle game;
    private readonly nint gameWindow;
    private readonly Keys key;
    private readonly Backdrop backdrop;
    private readonly System.Windows.Forms.Timer animation = new() { Interval = 30 };
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private bool wasActive, closing, giveBack, released;
    /// Which window had the keyboard before a number was typed in this one while it was pinned.
    private nint lender;
    /// While it is dragged: how far its corner is from the mouse.
    private Size? grip;
    /// Or, when it is something inside that is dragged, where the mouse was last.
    private Point? pulling;
    private readonly System.Windows.Forms.Timer pointing = new() { Interval = 30 };

    public event Action<string, string>? TravelWanted;
    public event Action? SignInWanted;

    /// `key` is the hotkey that opened it, which closes it as well.
    public PricePanel(PanelView view, Rectangle game, nint gameWindow, Keys key)
    {
        (this.view, this.game, this.gameWindow, this.key) = (view, game, gameWindow, key);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Text = "PoETool price check";
        backdrop = new Backdrop(game);
        backdrop.MouseDown += (_, _) => Close();
        animation.Tick += (_, _) => Draw();
        view.Changed += Draw;
        void Done() { if (!IsPinned) BeginInvoke(Close); }
        view.CloseWanted += () => BeginInvoke(Close);
        view.PinWanted += () => BeginInvoke(IsPinned ? Close : Pin);
        view.TravelWanted += (page, offer) => { TravelWanted?.Invoke(page, offer); Done(); };
        view.SignInWanted += () => { SignInWanted?.Invoke(); Done(); };
        view.OpenWanted += link => { CraftOfExile.OpenLink(link); Done(); };
    }

    /// Explains the underlined words when the mouse is on them.
    public void Explain(string fontPath, Keywords keywords)
    {
        popups = new(game, fontPath, keywords);
        pointing.Tick += (_, _) =>
        {
            var mouse = Cursor.Position;
            // Not when something else lies over it there.
            bool here = grip is null && Visible && Native.WindowAt(mouse) == Handle;
            var at = new Point(mouse.X - game.X, mouse.Y - game.Y);
            popups.Follow(at, here ? view.KeywordAt(at) : null);
        };
        pointing.Start();
    }
    private KeywordPopups? popups;

    public bool IsPinned => view.IsPinned;
    public event Action? Pinned;
    /// The keyboard went to one that is pinned, so this one stays until it comes back or goes elsewhere.
    public bool IsWaiting { get; private set; }

    private void Pin()
    {
        if (closing || IsPinned) return;
        view.IsPinned = true;
        // From now on clicks leave the keyboard with the game.
        UpdateStyles();
        backdrop.Dispose();
        Draw();
        Pinned?.Invoke();
        Native.BringToFront(gameWindow);
    }

    protected override bool ShowWithoutActivation => IsPinned;

    /// For a pinned one: only while the game is in front.
    public void Appear(bool show)
    {
        if (closing || show == Visible) return;
        Visible = show;
        if (!show) { popups?.Close(); return; }
        Draw();
        Raise();
    }

    public void StayOutOfPictures(bool stay) { if (IsHandleCreated && !closing) Native.HideFromPictures(Handle, stay); }

    public void Raise() => Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOMOVE | Native.SWP_NOACTIVATE);

    /// The keyboard goes to a pinned one for as long as a number is typed there.
    private void LendKeyboard()
    {
        if (!IsPinned) return;
        bool mine = Native.IsInFront(Handle);
        if (view.IsTyping && !mine) { lender = Native.FrontWindow; Native.BringToFront(Handle); }
        else if (!view.IsTyping && mine) Native.BringToFront(lender != 0 && Native.IsWindowVisible(lender) ? lender : gameWindow);
    }

    protected override void WndProc(ref Message m)
    {
        const int MouseActivate = 0x21, NoActivate = 3;
        if (m.Msg == MouseActivate && IsPinned) { m.Result = NoActivate; return; }
        // Letting go of Alt would open the window's own menu, which it does not have.
        const int SystemCommand = 0x112, KeyMenu = 0xF100;
        if (m.Msg == SystemCommand && ((int)m.WParam & 0xFFF0) == KeyMenu) return;
        base.WndProc(ref m);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST | (view?.IsPinned == true ? Native.WS_EX_NOACTIVATE : 0);
            return p;
        }
    }

    /// For tests.
    public int PanelLeft => view.Inset.X;

    public void Open()
    {
        backdrop.Show();
        Draw();
        Show();
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOMOVE);
        Native.BringToFront(Handle);
    }

    private void Draw()
    {
        if (closing || IsDisposed) return;
        using var picture = view.Draw(clock.Elapsed.TotalSeconds, out var corner);
        Native.SetLayeredPicture(Handle, picture, new Point(game.X + corner.X, game.Y + corner.Y));
        animation.Enabled = view.IsMoving;
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        wasActive = true;
        IsWaiting = false;
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (closing) return;
        if (IsPinned) { view.FinishTyping(false); return; }
        if (wasActive) BeginInvoke(() =>
        {
            if (IsPinned) return;
            if (Application.OpenForms.OfType<PricePanel>().Any(p => p.IsPinned && Native.IsInFront(p.Handle))) IsWaiting = true;
            else Close();
        });
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (grip is { } from)
        {
            var corner = view.DragTo(Native.MessageMouse + from);
            Native.SetWindowPos(Handle, 0, game.X + corner.X - view.Inset.X, game.Y + corner.Y - view.Inset.Y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOZORDER);
            return;
        }
        if (pulling is { } last)
        {
            view.Pull(new Size(e.X - last.X, e.Y - last.Y));
            pulling = e.Location;
            return;
        }
        view.Move(e.Location);
        Cursor = view.IsClickable(e.Location) ? Cursors.Hand : Cursors.SizeAll;
    }

    protected override void OnMouseLeave(EventArgs e) => view.Move(new Point(-1, -1));

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        bool grabbed = !view.IsClickable(e.Location);
        // Drawing takes a moment, and the mouse may be further by then.
        var from = new Size(view.Corner) - new Size(Native.MessageMouse);
        if (IsPinned) Raise();
        view.Click(e.Location);
        LendKeyboard();
        if (!grabbed) return;
        popups?.Close();
        if (view.Holds(e.Location)) { pulling = e.Location; return; }
        // Without the card of an offer beside it.
        view.Move(new Point(-1, -1));
        grip = from;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) LetGo();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        LetGo();
    }

    private void LetGo()
    {
        pulling = null;
        if (grip is null) return;
        grip = null;
        // An offer's card may have to go on the other side now.
        Draw();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (grip is null && pulling is null) view.Wheel(e.Location, Math.Sign(e.Delta));
    }

    protected override bool ProcessCmdKey(ref Message m, Keys pressed)
    {
        if (view.IsTyping && !Hotkey.Is(pressed & ~Keys.Shift, key))
        {
            if (pressed is Keys.Tab) view.FinishAndNext();
            else if (pressed is Keys.Escape or Keys.Enter) view.FinishTyping(pressed != Keys.Escape);
            // The rest comes back as characters.
            else return false;
            LendKeyboard();
            return true;
        }
        if (IsPinned) return true;
        if (pressed == Keys.Escape) Close();
        // Not when it is still held from opening this.
        else if (Hotkey.Is(pressed, key)) { if (!Hotkey.IsRepeat() || released) Close(); }
        else if (pressed == Keys.Enter) _ = view.Search();
        return true;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        released |= e.KeyCode == (key & Keys.KeyCode);
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        if (view.IsTyping) view.Type(e.KeyChar);
        e.Handled = true;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        closing = true;
        animation.Dispose();
        pointing.Dispose();
        popups?.Dispose();
        // Back to the game, unless the player went somewhere else.
        giveBack = Native.IsInFront(Handle);
        if (giveBack)
        {
            Native.BringToFront(gameWindow);
            // That takes a moment, and if this window went before, Windows would pick any other one.
            for (int i = 0; i < 40 && !Native.IsInFront(gameWindow); i++) Thread.Sleep(5);
        }
        backdrop.Dispose();
        view.Dispose();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        if (!giveBack) return;
        // Once more when it is really gone.
        var last = new System.Windows.Forms.Timer { Interval = 40 };
        last.Tick += (_, _) => { last.Dispose(); if (!Native.IsInFront(gameWindow)) Native.BringToFront(gameWindow); };
        last.Start();
    }

    /// Covers the game with something that can't be seen but catches the clicks.
    private class Backdrop : Form
    {
        public Backdrop(Rectangle area)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Bounds = area;
            BackColor = Color.Black;
            Opacity = 0.01;
            TopMost = true;
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
                return p;
            }
        }
    }
}
