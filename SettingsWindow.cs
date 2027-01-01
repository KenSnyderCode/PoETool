namespace PoETool;

/// The one window: what the program does, the hotkeys, the loot filter, updates, and a way to quit. Closing it leaves the program
/// running in the tray.
class SettingsWindow : DarkWindow
{
    /// The height of the part about travelling.
    private const int Travel = 150;
    /// Of the line about sounds.
    private const int Sound = 40;
    /// And of the lines about the stash, rituals and the currency exchange.
    private const int Stash = 84;
    /// And of the part about what is being tried out.
    private const int Trial = 138;

    /// Sizes at 96 dots per inch: the column with the settings, and what is beside it. That gets the rest of the window.
    private const int Column = 440, Beside = 466, BesideTop = 64, RightEdge = 14, BottomEdge = 22;

    /// The settings. They scroll when the window is too low for them.
    private readonly ScrollColumn column = new();
    protected override Control Body => column;

    /// The hotkeys, each with its button.
    private readonly List<(Hotkey Hotkey, Button Button)> rows = [];
    private readonly System.Windows.Forms.Label hint;
    private readonly FilterUpdater filter;
    private readonly Updater updater;
    private readonly System.Windows.Forms.Label version;
    private readonly Button update;
    private readonly LinkLabel news;
    /// For the sounds of drops, beside the rest as well.
    private readonly Button sounds;
    private readonly SoundsPanel soundsPanel;
    /// The versions and what changed in them, beside the rest once they are wanted.
    private readonly ChangesBox changes;
    private readonly System.Windows.Forms.Label changesTitle, soundsTitle;
    private readonly Button get;
    private readonly System.Windows.Forms.Label filterHint;
    /// The one that waits for new keys.
    private Hotkey? listening;

    public event Action? QuitPressed, IntroPressed, UpdatePressed;

    public SettingsWindow(List<(Hotkey Hotkey, string What)> hotkeys, Hotkey jewels, Settings settings, FilterUpdater filter, Updater updater, TradeBrowser browser, string fontPath) : base(fontPath)
    {
        this.filter = filter;
        this.updater = updater;
        FormBorderStyle = FormBorderStyle.Sizable;
        Controls.Add(column);
        // Room for hotkeys after the first.
        int more = 44 * (hotkeys.Count - 1);
        ClientSize = new Size(Column, 584 + more + Sound + Travel + Stash + Trial);
        AddTitle("PoETool", 24, 18, 392);
        AddText("Hold Alt over an item in Path of Exile 2 to see how rare each modifier is. Keeps running when you close this window.", 24, 60, 392, 44, Soft);
        AddLine(24, 114, 392);

        for (int i = 0; i < hotkeys.Count; i++) AddHotkey(hotkeys[i].Hotkey, hotkeys[i].What, 131 + 44 * i);
        hint = AddText("", 24, 174 + more, 392, 40, Dim);

        AddLine(24, 222 + more, 392);
        AddText("Live loot filters", 24, 239 + more, 216, 32, Soft).TextAlign = ContentAlignment.MiddleLeft;
        get = AddButton("", 246, 237 + more, 170, 36);
        get.Click += (_, _) => SwitchFilter();
        filterHint = AddText("", 24, 280 + more, 392, 42, Dim);
        var hide = AddCheck("Hide uniques && lineage under", 24, 324 + more, 212, settings.HideCheapUniques);
        var from = new NumericUpDown
        {
            Bounds = new Rectangle(238, 325 + more, 62, 26), Minimum = 2, Maximum = 9999, Value = Math.Clamp(settings.UniquesFrom, 2, 9999),
            BackColor = Raised, ForeColor = Gold, BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Right,
        };
        // The wheel is for scrolling, not for changing a number on the way.
        from.MouseWheel += (_, e) => ((HandledMouseEventArgs)e).Handled = true;
        column.Controls.Add(from);
        AddText("exalted", 306, 324 + more, 110, 28, Soft).TextAlign = ContentAlignment.MiddleLeft;
        hide.CheckedChanged += (_, _) => HideUniques();
        from.ValueChanged += (_, _) => HideUniques();
        void HideUniques()
        {
            filter.HideUniques(hide.Checked, (int)from.Value);
            ShowFilter();
        }
        AddText("Requires reload: type /reloaditemfilter in the game's chat.", 24, 354 + more, 392, 22, Dim);
        AddText("Drop sounds and highlights", 24, 383 + more, 216, 32, Soft).TextAlign = ContentAlignment.MiddleLeft;
        sounds = AddButton("Configure filter", 246, 381 + more, 170, 36);
        sounds.Click += (_, _) => Expand(beside == soundsPanel ? null : soundsPanel);
        more += Sound;
        AddLine(24, 388 + more, 392);

        var travel = AddCheck("One-click \"Go to hideout\" on offers", 24, 400 + more, 392, settings.TravelByClick);
        var about = AddText("", 24, 429 + more, 392, 60, Dim);
        var signIn = AddButton("Sign in", 24, 492 + more, 122, 34);
        var signOut = AddButton("Sign out", 159, 492 + more, 122, 34);
        void ShowTravel(string? text = null)
        {
            (signIn.Enabled, signOut.Enabled) = (travel.Checked, TradeBrowser.HasLogin);
            about.Text = text ?? "Uses your trade site login in PoETool's own browser window. The login stays on this PC and PoETool never reads it. GGG does not officially offer this to tools, so use it at your own risk.";
        }
        travel.CheckedChanged += (_, _) => { settings.TravelByClick = travel.Checked; settings.Save(); ShowTravel(); };
        signIn.Click += async (_, _) =>
        {
            var problem = await browser.SignIn();
            if (!IsDisposed) ShowTravel(problem ?? "Sign in on Path of Exile's own page, then close that window.");
        };
        signOut.Click += async (_, _) =>
        {
            signOut.Enabled = signIn.Enabled = false;
            // The price check offers it again when the site refuses a search.
            settings.SearchWithLogin = false;
            settings.Save();
            bool gone = await browser.SignOut();
            if (!IsDisposed) ShowTravel(gone ? "Signed out. The login is deleted from this PC." : "Some files are still in use. Quit PoETool, start it again and sign out once more.");
        };
        ShowTravel();
        more += Travel;
        AddLine(24, 388 + more, 392);

        var stash = AddCheck("Search list and buttons at the stash and in shops", 24, 400 + more, 392, settings.StashButtons);
        stash.CheckedChanged += (_, _) => { settings.StashButtons = stash.Checked; settings.Save(); };
        var ritual = AddCheck("Prices at rituals and on runeshape combinations", 24, 428 + more, 392, settings.RitualPrices);
        ritual.CheckedChanged += (_, _) => { settings.RitualPrices = ritual.Checked; settings.Save(); };
        var market = AddCheck("Button for currency prices at the currency exchange", 24, 456 + more, 392, settings.MarketButton);
        market.CheckedChanged += (_, _) => { settings.MarketButton = market.Checked; settings.Save(); };
        more += Stash;
        AddLine(24, 404 + more, 392);
        var trial = AddCheck("Experimental features", 24, 414 + more, 392, Experimental.Any && settings.Experiments);
        trial.Enabled = Experimental.Any;
        AddText(Experimental.Any ? Experimental.About : Experimental.Nothing, 24, 443 + more, 392, 42, Dim);
        AddHotkey(jewels, App.JewelLabel, 490 + more);
        var keys = rows[^1].Button;
        keys.Enabled = trial.Checked;
        trial.CheckedChanged += (_, _) => { settings.Experiments = keys.Enabled = trial.Checked; settings.Save(); if (!trial.Checked) Listen(null); };
        more += Trial;
        AddLine(24, 394 + more, 392);
        var startup = AddCheck("Start with Windows", 24, 400 + more, 392, Startup.IsOn);
        startup.CheckedChanged += (_, _) => Startup.Set(startup.Checked);
        var keep = AddCheck("Keep screenshots of the last 20 reads, for fixing misreads", 24, 428 + more, 392, settings.KeepReads);
        keep.CheckedChanged += (_, _) => { settings.KeepReads = keep.Checked; settings.Save(); };

        AddLine(24, 466 + more, 392);
        version = AddText("", 24, 474 + more, 228, 21, Dim);
        news = new LinkLabel
        {
            Bounds = new Rectangle(26, 495 + more, 226, 21), LinkColor = Gold, ActiveLinkColor = Soft, VisitedLinkColor = Gold, LinkBehavior = LinkBehavior.HoverUnderline,
        };
        column.Controls.Add(news);
        news.LinkClicked += (_, _) => Expand(beside == changes ? null : changes);
        changesTitle = AddTitle("What's new", 464, 18, 350);
        changes = new ChangesBox { BackColor = Back };
        soundsTitle = AddTitle("Configure filter", 464, 18, 350);
        soundsPanel = new SoundsPanel(filter, TitleFont);
        Controls.AddRange([changesTitle, changes, soundsTitle, soundsPanel]);
        (changesTitle.Visible, changes.Visible, soundsTitle.Visible, soundsPanel.Visible) = (false, false, false, false);
        update = AddButton("", 256, 477 + more, 160, 36);
        update.Click += (_, _) => { if (updater.Newer is null) CheckForUpdate(); else UpdatePressed?.Invoke(); };

        AddButton("Quit PoETool", 24, 526 + more, 122, 36).Click += (_, _) => QuitPressed?.Invoke();
        AddButton("How it works", 159, 526 + more, 122, 36).Click += (_, _) => IntroPressed?.Invoke();
        var close = AddButton("Close", 294, 526 + more, 122, 36);
        close.Click += (_, _) => Close();
        AcceptButton = null;
        ActiveControl = close;
        ResumeLayout();
        Listen(null);
        ShowFilter();
        ShowUpdate();
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        MinimumSize = Smallest();
        var screen = Screen.FromControl(this).WorkingArea;
        // Windows cuts a window that is made higher than the screen, so its height is only known for sure from what is in it.
        int high = column.Controls.Cast<Control>().Max(c => c.Bottom) + LogicalToDeviceUnits(BottomEdge) + Height - ClientSize.Height;
        Bounds = new(Left, Math.Max(screen.Top, screen.Top + (screen.Height - high) / 2), Width, Math.Min(high, screen.Height));
        // Not before everything has its place, or it is off by some.
        column.AutoScroll = true;
    }

    /// What it shows beside the settings.
    private Control? beside;

    public void ShowChanges(bool show) => Expand(show ? changes : null);
    public void ShowSounds(bool show) => Expand(show ? soundsPanel : null);

    /// Makes the window wider for the list of changes or the sounds, or as it was for null.
    private void Expand(Control? part)
    {
        beside = part;
        (changesTitle.Visible, changes.Visible) = (part == changes, part == changes);
        (soundsTitle.Visible, soundsPanel.Visible) = (part == soundsPanel, part == soundsPanel);
        news.Text = part == changes ? "Hide what's new" : "What's new";
        sounds.Text = part == soundsPanel ? "Hide" : "Configure filter";
        var screen = Screen.FromControl(this).WorkingArea;
        MinimumSize = Smallest();
        int wide = part is null ? Column : Beside + (part == changes ? 360 : 590) + RightEdge;
        Width = Math.Max(MinimumSize.Width, Math.Min(LogicalToDeviceUnits(wide) + Width - ClientSize.Width, screen.Width));
        if (!Hidden && part is not null && Right > screen.Right) Left = Math.Max(screen.Left, screen.Right - Width);
        Arrange();
        if (part == changes) FillChanges();
        if (part == soundsPanel) soundsPanel.Fill();
    }

    /// The smallest useful size: what is beside the settings can be narrower than it starts.
    private Size Smallest() => new Size(LogicalToDeviceUnits(beside is null ? Column : Beside + (beside == changes ? 240 : 500) + RightEdge), LogicalToDeviceUnits(320)) + (Size - ClientSize);

    private void Arrange()
    {
        int At(int size) => LogicalToDeviceUnits(size);
        column.Bounds = new(0, 0, beside is null ? ClientSize.Width : At(Column), ClientSize.Height);
        changesTitle.Bounds = soundsTitle.Bounds = new(At(Beside - 2), At(18), At(350), At(38));
        changes.Bounds = soundsPanel.Bounds = new(At(Beside), At(BesideTop), Math.Max(1, ClientSize.Width - At(Beside + RightEdge)), Math.Max(1, ClientSize.Height - At(BesideTop + BottomEdge)));
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (soundsPanel is not null) Arrange();
    }

    /// Dragged to a screen with another scale, or the scale was changed.
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        MinimumSize = Size.Empty;
        base.OnDpiChanged(e);
        MinimumSize = Smallest();
        Arrange();
        if (beside == changes) FillChanges();
        if (beside == soundsPanel) soundsPanel.Fill();
    }

    private void FillChanges() => changes.Show([.. (updater.NewerChanges ?? Changes.Own()).Where(c => c.Version <= (updater.Newer ?? Updater.Current))], Updater.Current, Gold, Soft, Dim);

    /// `result` is what a check found when there is nothing newer.
    public void ShowUpdate(string result = "")
    {
        (version.Text, version.ForeColor) = updater.Newer is { } newer ? ($"{newer} is ready (you have {Updater.Current})", Soft) : ($"Version {Updater.Current}{result}", Dim);
        news.Text = beside == changes ? "Hide what's new" : "What's new";
        if (beside == changes) FillChanges();
        update.ForeColor = updater.Newer is null ? Soft : Gold;
        (update.Text, update.Enabled) = updater.Busy ? ("Updating…", false) : (updater.Newer is null ? "Check for updates" : "Update", true);
    }

    private async void CheckForUpdate()
    {
        (update.Text, update.Enabled) = ("Checking…", false);
        var result = ", the newest";
        try { await updater.Check(); }
        catch (Exception) { result = ", could not check now"; } // No internet, or GitHub is busy.
        if (!IsDisposed) ShowUpdate(result);
    }

    public void ShowFilter()
    {
        get.Text = filter.IsOn ? "Stop updating" : "Get live filters";
        (filterHint.Text, filterHint.ForeColor) = filter.Status != ""
            ? (filter.Status, filter.Failed ? Warning : Dim)
            : ("Adds 7 filters to the game, Soft to Uber Plus Strict, sorted by market prices. Your own filters are not touched.", Dim);
        if (beside == soundsPanel) soundsPanel.Fill();
    }

    private async void SwitchFilter()
    {
        if (filter.IsOn) filter.TurnOff();
        else
        {
            filter.TurnOn();
            ShowFilter();
            await filter.Update(); // A newer version, if there is one, can take a moment.
            if (IsDisposed) return;
        }
        ShowFilter();
    }

    private void AddHotkey(Hotkey hotkey, string what, int y)
    {
        AddText(what, 24, y + 2, 210, 32, Soft).TextAlign = ContentAlignment.MiddleLeft;
        var button = AddButton("", 246, y, 170, 36);
        button.ForeColor = Gold;
        button.Click += (_, _) => Listen(listening == hotkey ? null : hotkey);
        rows.Add((hotkey, button));
    }

    /// The hotkey could not be registered when the game came to the front.
    public void ShowTaken(Hotkey hotkey) => Hint($"{Hotkey.Name(hotkey.Keys)} is used by another program. Click it to pick other keys.", Warning);

    private void Listen(Hotkey? to)
    {
        listening = to;
        foreach (var (hotkey, button) in rows)
        {
            button.Text = hotkey == to ? "Press keys…" : hotkey.Keys == Keys.None ? "Off" : Hotkey.Name(hotkey.Keys).Replace("+", " + ");
            button.BackColor = hotkey == to ? Color.FromArgb(62, 52, 36) : Raised;
        }
        Hint(to is not null ? "Ctrl, Shift or Alt with another key, or an F key.\nEsc to cancel, Delete to turn it off." : "Works while the game is in front. Click the keys to change them.", Dim);
    }

    private void Hint(string text, Color color) => (hint.Text, hint.ForeColor) = (text, color);

    protected override bool ProcessCmdKey(ref Message m, Keys pressed)
    {
        if (listening is not { } hotkey)
        {
            if (pressed != Keys.Escape) return base.ProcessCmdKey(ref m, pressed);
            Close();
            return true;
        }
        var key = pressed & Keys.KeyCode;
        if (pressed == Keys.Escape) Listen(null);
        else if (pressed == Keys.Delete) Choose(hotkey, Keys.None);
        else if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu) { } // Waiting for the rest.
        else if (Hotkey.IsForSearch(pressed)) Hint($"{Hotkey.Name(pressed)} is needed for the game's search box. Try something else.", Warning);
        else if (!Hotkey.IsUsable(pressed)) Hint($"{Hotkey.Name(pressed)} can't be used. Try Ctrl, Shift or Alt with another key, or an F key.", Warning);
        else if (pressed != hotkey.Keys && !Hotkey.IsFree(pressed)) Hint($"{Hotkey.Name(pressed)} is used by another program. Try something else.", Warning);
        else if (rows.Any(r => r.Hotkey != hotkey && r.Hotkey.Keys == pressed)) Hint($"{Hotkey.Name(pressed)} already does something else here.", Warning);
        else Choose(hotkey, pressed);
        return true;
    }

    private void Choose(Hotkey hotkey, Keys chosen)
    {
        hotkey.Change(chosen);
        Listen(null);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (listening is not null) Listen(null);
    }

    /// With a dark scroll bar. It would scroll to the button that has the keyboard whenever the window changes its size, which is
    /// only wanted on the way through the buttons with Tab.
    private class ScrollColumn : Panel
    {
        protected override Point ScrollToControl(Control active) => GetKeyState((int)Keys.Tab) < 0 ? base.ScrollToControl(active) : DisplayRectangle.Location;

        [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetKeyState(int key);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            _ = SetWindowTheme(Handle, "DarkMode_Explorer", null);
        }

        [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int SetWindowTheme(nint window, string name, string? list);
    }
}
