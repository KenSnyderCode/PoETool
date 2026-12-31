namespace PoETool;

/// The one window: what the program does, the hotkeys, the loot filter, updates, and a way to quit. Closing it leaves the program
/// running in the tray.
class SettingsWindow : DarkWindow
{
    /// The height of the part about travelling.
    private const int Travel = 178;
    /// Of the line about sounds.
    private const int Sound = 40;
    /// And of the lines about the stash, rituals and the currency exchange.
    private const int Stash = 84;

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

    public SettingsWindow(List<(Hotkey Hotkey, string What)> hotkeys, Settings settings, FilterUpdater filter, Updater updater, TradeBrowser browser, string fontPath) : base(fontPath)
    {
        this.filter = filter;
        this.updater = updater;
        SuspendLayout();
        // Room for hotkeys after the first.
        int more = 44 * (hotkeys.Count - 1);
        ClientSize = new Size(440, 584 + more + Sound + Travel + Stash);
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
        Controls.Add(from);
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
        var bigger = AddCheck("Use my login for searches the site refuses", 24, 428 + more, 392, settings.SearchWithLogin);
        var about = AddText("", 24, 457 + more, 392, 60, Dim);
        var signIn = AddButton("Sign in", 24, 520 + more, 122, 34);
        var signOut = AddButton("Sign out", 159, 520 + more, 122, 34);
        void ShowTravel(string? text = null)
        {
            (signIn.Enabled, signOut.Enabled) = (travel.Checked || bigger.Checked, TradeBrowser.HasLogin);
            about.Text = text ?? "Uses your trade site login in PoETool's own browser window. The login stays on this PC and PoETool never reads it. GGG does not officially offer this to tools, so use it at your own risk.";
        }
        travel.CheckedChanged += (_, _) => { settings.TravelByClick = travel.Checked; settings.Save(); ShowTravel(); };
        bigger.CheckedChanged += (_, _) => { settings.SearchWithLogin = bigger.Checked; settings.Save(); ShowTravel(); };
        signIn.Click += async (_, _) =>
        {
            var problem = await browser.SignIn();
            if (!IsDisposed) ShowTravel(problem ?? "Sign in on Path of Exile's own page, then close that window.");
        };
        signOut.Click += async (_, _) =>
        {
            signOut.Enabled = signIn.Enabled = false;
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
        Controls.Add(news);
        news.LinkClicked += (_, _) => Expand(beside == changes ? null : changes);
        changesTitle = AddTitle("What's new", 464, 18, 350);
        changes = new ChangesBox { Bounds = new Rectangle(466, 64, 360, 584 + more - 64 - 22), BackColor = Back };
        Controls.Add(changes);
        soundsTitle = AddTitle("Configure filter", 464, 18, 350);
        soundsPanel = new SoundsPanel(filter, TitleFont) { Bounds = new Rectangle(466, 64, 590, changes.Height) };
        soundsPanel.Arrange(590, changes.Height);
        Controls.Add(soundsPanel);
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

    /// On a small or much enlarged screen it scrolls.
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var screen = Screen.FromControl(this).WorkingArea;
        if (Height <= screen.Height) return;
        AutoScroll = true;
        Bounds = new(Left, screen.Top, Width + SystemInformation.VerticalScrollBarWidth, screen.Height);
    }

    /// How much wider the window is now.
    private int extra;
    /// What it shows there.
    private Control? beside;

    public void ShowChanges(bool show) => Expand(show ? changes : null);
    public void ShowSounds(bool show) => Expand(show ? soundsPanel : null);

    /// Makes the window wider for the list of changes or the sounds, or as it was for null.
    private void Expand(Control? part)
    {
        int room = part is null ? 0 : part.Right + LogicalToDeviceUnits(14) - LogicalToDeviceUnits(440);
        if (part == changes) FillChanges();
        if (part == soundsPanel) soundsPanel.Fill();
        ClientSize = new(ClientSize.Width - extra + room, ClientSize.Height);
        (extra, beside) = (room, part);
        (changesTitle.Visible, changes.Visible) = (part == changes, part == changes);
        (soundsTitle.Visible, soundsPanel.Visible) = (part == soundsPanel, part == soundsPanel);
        news.Text = part == changes ? "Hide what's new" : "What's new";
        sounds.Text = part == soundsPanel ? "Hide" : "Configure filter";
        var screen = Screen.FromControl(this).WorkingArea;
        if (!Hidden && part is not null && Right > screen.Right) Left = Math.Max(screen.Left, screen.Right - Width);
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
}
