using System.Text.Json;

namespace PoETool;

/// Keeps the "PoETool 0 Soft" to "PoETool 6 Uber Plus Strict" filters in the game's folder up to date: made from
/// NeverSink's standard filters and the newest prices. Only ever writes files that it made itself.
class FilterUpdater(Settings settings)
{
    /// NeverSink's name for each strictness, what follows "PoETool" in the game, and from how many divines a drop gets the best look and sound.
    public static readonly (string File, string Name, double Best)[] Levels =
    [
        ("0-SOFT", "0 Soft", 0.1), ("1-REGULAR", "1 Regular", 0.2), ("2-SEMI-STRICT", "2 Semi-Strict", 0.3), ("3-STRICT", "3 Strict", 0.5),
        ("4-VERY-STRICT", "4 Very Strict", 0.75), ("5-UBER-STRICT", "5 Uber Strict", 1), ("6-UBER-PLUS-STRICT", "6 Uber Plus Strict", 1),
    ];
    private const string Repository = "NeverSinkDev/NeverSink-Filter-for-PoE2";
    /// The shared price file, made once a day by a GitHub Action.
    private const string PricesUrl = "https://raw.githubusercontent.com/KenSnyderCode/PoETool/main/data/prices.json";
    /// The same file with a release, where GitHub counts how often it is fetched: that is how we know about how many use PoETool.
    /// Nothing about the player goes along. Once a day at most, so each copy counts once.
    private const string CountedUrl = "https://github.com/KenSnyderCode/PoETool/releases/download/prices/prices.json";
    private static readonly TimeSpan MaxPriceAge = TimeSpan.FromHours(20), VersionCheck = TimeSpan.FromHours(20), Retry = TimeSpan.FromMinutes(50);

    private static readonly string Shipped = Path.Combine(AppContext.BaseDirectory, "data"), Downloaded = Path.Combine(Installation.Home, "downloaded");
    public static string GameFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Path of Exile 2");

    private DateTime priceTry, versionTry;

    public bool IsOn => settings.LiveFilters;
    /// What to tell the player about the filters now.
    public string Status { get; private set; } = "";
    public bool Failed { get; private set; }

    public void TurnOn()
    {
        settings.LiveFilters = true;
        settings.Save();
        Write();
    }

    /// Hides uniques worth less than this many exalted, or not.
    public void HideUniques(bool on, int from)
    {
        (settings.HideCheapUniques, settings.UniquesFrom) = (on, from);
        settings.Save();
        if (IsOn) Write();
    }

    /// Another sound for a look; null for the filter's own.
    public void SetSound(string look, string? sound)
    {
        if (sound is null) settings.Sounds.Remove(look);
        else settings.Sounds[look] = sound;
        settings.Save();
        if (IsOn) Write();
    }

    /// All that can be chosen about how drops sound and look, to keep it for later or to put it back; new() is how the filters come.
    public record Choices(Dictionary<string, string> Sounds, bool LoudJackpots)
    {
        public Choices() : this([], false) { }
        public bool IsDefault => Sounds.Count == 0 && !LoudJackpots;
    }

    public Choices Chosen
    {
        get => new(new(settings.Sounds), settings.LoudJackpots);
        set
        {
            (settings.Sounds, settings.LoudJackpots) = (new(value.Sounds), value.LoudJackpots);
            settings.Save();
            if (IsOn) Write();
        }
    }

    public bool LoudJackpots
    {
        get => settings.LoudJackpots;
        set
        {
            settings.LoudJackpots = value;
            settings.Save();
            if (IsOn) Write();
        }
    }

    public string? SoundOf(string look) => settings.Sounds.GetValueOrDefault(look) is { } sound && Sounds.IsFile(sound) ? sound : null;

    /// The filter as the game reads it, or null when there is none.
    public static string? Read(int level)
    {
        try { return File.ReadAllText(Path.Combine(GameFolder, $"PoETool {Levels[level].Name}.filter")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// Stops updating. The filters stay in the game's folder, as the game may be using one.
    public void TurnOff()
    {
        settings.LiveFilters = false;
        settings.Save();
        (Status, Failed) = ("", false);
    }

    /// Fetches newer prices and filters when it is time, then writes the filters. True when one changed.
    public async Task<bool> Update()
    {
        if (!IsOn && !settings.RitualPrices) return false;
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PoETool/1.0");
        if (DateTimeOffset.UtcNow - NewestPrices().Date > MaxPriceAge && DateTime.UtcNow - priceTry > Retry)
        {
            priceTry = DateTime.UtcNow;
            await Try(() => FetchPrices(http));
        }
        if (!IsOn) return false;
        if (DateTime.UtcNow - versionTry > VersionCheck)
        {
            versionTry = DateTime.UtcNow;
            await Try(() => FetchFilters(http));
        }
        return IsOn && Write();
    }

    /// Without internet, or with an answer that makes no sense, what is already here will do.
    private static async Task Try(Func<Task> fetch)
    {
        try { await fetch(); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or IOException or InvalidDataException or UnauthorizedAccessException or KeyNotFoundException) { }
    }

    private async Task FetchPrices(HttpClient http)
    {
        string? json = null;
        var today = DateTime.UtcNow.ToString("yyyy-MM-dd");
        if (settings.PricesCounted != today)
        {
            settings.PricesCounted = today;
            settings.Save();
            await Try(async () =>
            {
                var counted = await http.GetStringAsync(CountedUrl);
                Prices.Parse(counted);
                json = counted;
            });
        }
        if (json is null)
        {
            json = await http.GetStringAsync(PricesUrl);
            Prices.Parse(json);
        }
        Directory.CreateDirectory(Downloaded);
        File.WriteAllText(Path.Combine(Downloaded, "prices.json"), json);
    }

    /// Gets NeverSink's latest release when it is not the one here, as after a new league.
    private static async Task FetchFilters(HttpClient http)
    {
        using var release = JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{Repository}/releases/latest"));
        var version = release.RootElement.GetProperty("tag_name").GetString()!;
        if (version == File.ReadAllText(Path.Combine(FilterFolder, "version.txt")).Trim()) return;

        var texts = new List<(string File, string Text)>();
        foreach (var (file, _, best) in Levels)
        {
            var text = await http.GetStringAsync($"https://raw.githubusercontent.com/{Repository}/{Uri.EscapeDataString(version)}/{Uri.EscapeDataString($"NeverSink's filter 2 - {file}.filter")}");
            LootFilter.Build(text, version, NewestPrices(), best); // Throws when it can't be used.
            texts.Add((file, text));
        }
        var folder = Directory.CreateDirectory(Path.Combine(Downloaded, "filters")).FullName;
        foreach (var (file, text) in texts) File.WriteAllText(Path.Combine(folder, file + ".filter"), text);
        File.WriteAllText(Path.Combine(folder, "version.txt"), version);
    }

    private bool Write()
    {
        try
        {
            var prices = NewestPrices();
            var version = File.ReadAllText(Path.Combine(FilterFolder, "version.txt")).Trim();
            bool changed = false;
            Directory.CreateDirectory(GameFolder);
            var sounds = Sounds.Place(settings.Sounds, GameFolder);
            foreach (var (file, name, best) in Levels)
            {
                var target = Path.Combine(GameFolder, $"PoETool {name}.filter");
                var now = File.Exists(target) ? File.ReadAllText(target) : null;
                if (now is not null && !now.StartsWith(LootFilter.Mark))
                    throw new InvalidDataException($"\"PoETool {name}\" in the game's folder was not made by PoETool, so it was left alone. Rename it first.");
                var (text, _) = LootFilter.Build(File.ReadAllText(Path.Combine(FilterFolder, file + ".filter")), $"NeverSink's {file} {version}", prices, best,
                    settings.HideCheapUniques ? settings.UniquesFrom : 0, sounds, settings.LoudJackpots);
                if (now == text) continue;
                File.WriteAllText(target + ".new", text);
                File.Move(target + ".new", target, true);
                changed = true;
            }
            Status = $"{Levels.Length} filters ready, with prices of {prices.Date.LocalDateTime:MMM d}. " + (UsedInGame()
                ? "Changes load when you go through character select."
                : "In the game: Options, Game, Item Filter, pick a PoETool one.");
            Failed = false;
            return changed;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            (Status, Failed) = (e is InvalidDataException ? e.Message : "Could not update the filters. " + e.Message, true);
            return false;
        }
    }

    /// Whether one of these filters is the one picked in the game's options.
    private static bool UsedInGame() => InGame is not null;

    /// Which of the levels that is.
    public static int? LevelInGame => InGame is { } name && Array.FindIndex(Levels, l => name == $"PoETool {l.Name}.filter") is >= 0 and var level ? level : null;

    private static string? InGame
    {
        get
        {
            try
            {
                using var file = new FileStream(Path.Combine(GameFolder, "poe2_production_Config.ini"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var text = new StreamReader(file);
                while (text.ReadLine() is { } line)
                    if (line.StartsWith("item_filter=")) return line.StartsWith("item_filter=PoETool ") ? line["item_filter=".Length..].Trim() : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return null;
        }
    }

    private static string FilterFolder => new[] { Path.Combine(Downloaded, "filters"), Path.Combine(Shipped, "filters") }
        .First(f => File.Exists(Path.Combine(f, "version.txt")) || f.StartsWith(Shipped));

    public static Prices NewestPrices()
    {
        var shipped = Prices.Parse(File.ReadAllText(Path.Combine(Shipped, "prices.json")));
        var later = Path.Combine(Downloaded, "prices.json");
        try
        {
            if (File.Exists(later) && Prices.Parse(File.ReadAllText(later)) is var prices && prices.Date > shipped.Date) return prices with { Bases = prices.Bases ?? shipped.Bases };
        }
        catch (JsonException) { }
        return shipped;
    }
}
