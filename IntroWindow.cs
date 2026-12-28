namespace PoETool;

/// How PoETool works, in three steps. The first time it also sets everything up with one button.
class IntroWindow : DarkWindow
{
    private readonly CheckBox? filters, startup;

    /// The button was pressed the first time: whether to add the loot filters, and to start with Windows.
    public event Action<bool, bool>? Started;

    public IntroWindow(bool firstTime, string craftKeys, string fontPath) : base(fontPath)
    {
        SuspendLayout();
        const int x = 24, w = 392;
        ClientSize = new Size(440, 508);
        AddTitle(firstTime ? "Welcome to PoETool" : "How it works", 24, 18, 392);

        AddStep("Hold Alt over an item", "A number next to each modifier shows how rare that roll is. The lower, the rarer.", 70, 44);
        AddStep(craftKeys == "" ? "Open an item in Craft of Exile" : $"Press {craftKeys} over an item",
            craftKeys == "" ? "Pick keys for it in the PoETool window first." : "It opens in Craft of Exile, in your browser.", 152, 24);
        AddStep("Live loot filter", "You now have a live loot filter that updates every day when you log on. To use it, select a PoETool filter in the game: Options, Game, Item Filter.", 216, 66);
        AddText("The game has to be in English and in Windowed Fullscreen.", x, 318, w, 24, Dim);
        AddLine(x, 352, w);

        if (firstTime)
        {
            filters = AddCheck("Add the loot filters (yours are not touched)", x, 364, w, true);
            startup = AddCheck("Start with Windows, so prices are always ready", x, 394, w, true);
        }
        else AddText("PoETool runs next to the clock. Double-click its icon to open it.", x, 366, w, 44, Dim);

        var go = AddButton(firstTime ? "Get started" : "Close", x + w - 150, 444, 150, 40);
        go.ForeColor = Gold;
        go.Click += (_, _) =>
        {
            if (firstTime) Started?.Invoke(filters!.Checked, startup!.Checked);
            Close();
        };
        ActiveControl = go;
        ResumeLayout();

        void AddStep(string head, string text, int y, int h)
        {
            AddText(head, x, y, w, 24, Gold).Font = new Font("Segoe UI Semibold", 11);
            AddText(text, x, y + 25, w, h, Soft);
        }
    }
}
