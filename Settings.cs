using System.Text.Json;

namespace PoETool;

/// What the player chose. Kept in settings.json next to the program.
class Settings
{
    private static string FilePath => Path.Combine(Installation.Home, "settings.json");

    /// The Craft of Exile hotkey, such as "Ctrl+B"; empty when it is off.
    public string CraftHotkey { get; set; } = Hotkey.Name(Hotkey.CraftDefault);
    /// The one for the price check.
    public string PriceHotkey { get; set; } = Hotkey.Name(Hotkey.PriceDefault);
    /// The one for the prices of currencies.
    public string MarketHotkey { get; set; } = Hotkey.Name(Hotkey.MarketDefault);
    /// Whether the game's currency exchange has a button for them.
    public bool MarketButton { get; set; } = true;
    /// Which ones are on that list, null for the usual; what their changes are counted in, and how they are sorted.
    public List<string>? MarketItems { get; set; }
    public string MarketUnit { get; set; } = "exalted";
    public MarketOrder MarketOrder { get; set; }
    /// Whether to keep full screenshots of the last reads, to find out why something was misread.
    public bool KeepReads { get; set; }
    /// Whether to keep the PoETool loot filters in the game's folder up to date.
    public bool LiveFilters { get; set; }
    /// Whether those filters hide uniques and lineage gems worth less than UniquesFrom exalted, as each has to be sold on its own.
    public bool HideCheapUniques { get; set; }
    public int UniquesFrom { get; set; } = 10;

    /// The player's own sounds for drops, by the look of the drop: see Sounds. And whether bases that can be a very valuable unique
    /// look and sound like the best drops.
    public Dictionary<string, string> Sounds { get; set; } = [];
    public bool LoudJackpots { get; set; }

    /// Whether an offer has "Go to hideout", which takes a login in PoETool's own browser window.
    public bool TravelByClick { get; set; }
    /// Whether searches the trade site refuses without a login go through that window too. The price check offers it when that happens.
    public bool SearchWithLogin { get; set; }

    /// Whether the open stash has buttons and a list to search it with, and the least each of them asks for.
    public bool StashButtons { get; set; } = true;
    public Dictionary<string, int> StashNumbers { get; set; } = [];

    /// Whether the favours of a ritual and the rewards for runeshapes show their prices, and from which stop of the slider on they get a frame.
    public bool RitualPrices { get; set; } = true;
    public int RitualFrom { get; set; } = RitualStops.Usual;

    /// Whether what is still being tried out is there as well: see Experimental. Its hotkey, and what the player chose last for timeless
    /// jewels: the socket, what they want from each kind of jewel, and the notables they do not take.
    public bool Experiments { get; set; }
    public string JewelHotkey { get; set; } = Hotkey.Name(Hotkey.JewelDefault);
    public int JewelSocket { get; set; }
    public Dictionary<string, List<string>> JewelWanted { get; set; } = [];
    public List<int> JewelSkipped { get; set; } = [];

    /// The day the prices were last fetched from where GitHub counts it: see FilterUpdater.
    public string PricesCounted { get; set; } = "";

    /// The newest version the player has been told about, to say it once.
    public string ToldVersion { get; set; } = "";
    /// Whether the introduction has been shown.
    public bool SeenIntro { get; set; }

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (JsonException) { }
        // Versions before the settings file always kept them.
        return new() { KeepReads = Directory.Exists(Path.Combine(Installation.Home, "debug")) };
    }

    public void Save() => File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
}
