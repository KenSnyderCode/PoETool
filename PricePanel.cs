using System.Diagnostics;

namespace PoETool;

/// The price check's window, over the game. It takes the keyboard and the mouse while it is open, so nothing
/// that is clicked or typed here reaches the game. Esc or a click beside it closes it.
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
        view.CloseWanted += () => BeginInvoke(Close);
        view.TravelWanted += (page, offer) => { TravelWanted?.Invoke(page, offer); BeginInvoke(Close); };
        view.SignInWanted += () => { SignInWanted?.Invoke(); BeginInvoke(Close); };
        view.OpenWanted += link => { CraftOfExile.OpenLink(link); BeginInvoke(Close); };
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST;
            return p;
        }
    }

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
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (wasActive && !closing) BeginInvoke(Close);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        view.Move(e.Location);
        Cursor = view.IsClickable(e.Location) ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e) => view.Move(new Point(-1, -1));

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) view.Click(e.Location);
    }

    protected override void OnMouseWheel(MouseEventArgs e) => view.Wheel(e.Location, Math.Sign(e.Delta));

    protected override bool ProcessCmdKey(ref Message m, Keys pressed)
    {
        if (view.IsTyping && (pressed & ~Keys.Shift) != (key & ~Keys.Alt))
        {
            if (pressed is Keys.Escape or Keys.Enter or Keys.Tab) view.FinishTyping(pressed != Keys.Escape);
            // The rest comes back as characters.
            else return false;
            return true;
        }
        if (pressed == Keys.Escape) Close();
        // Not when it is still held from opening this.
        else if ((pressed & ~Keys.Alt) == (key & ~Keys.Alt)) { if (!Hotkey.IsRepeat() || released) Close(); }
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
