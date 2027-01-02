using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PoETool;

/// An offer on the trade site. Items one seller has at the same price are one offer, `Times` times.
class Listing
{
    public required double Amount;
    /// The currency's short name on the site: "exalted", "divine".
    public required string Currency;
    public Money Price => new(Amount, Currency);
    public required string Seller;
    /// The site's id for it.
    public string Id = "";
    public required DateTimeOffset Since;
    public required TradeItem Item;
    /// The address of the item's own picture.
    public string? Icon;
    public int Times = 1;
    /// Null when the site sent something it can't be made from.
    public OfferCard? Card;
    /// What the site worked out itself, with the names it uses in searches: "ar", "pdps".
    public Dictionary<string, double> Worked = [];
    /// Room for more modifiers: before, after.
    public (int Prefix, int Suffix)? Empty;
    /// Desecrated modifiers that are still hidden: before, after.
    public (int Prefix, int Suffix) Unrevealed;
    /// How many modifiers it has, if known.
    public int? Rolled;

    /// What this item has of what a filter asks for. Null when it has none of it.
    public double? ValueFor(TradeFilter f)
    {
        if (TradePreset.Own.TryGetValue(f.Ids[0], out var name)) return Worked.TryGetValue(name, out var known) ? known : null;
        if (f.Kind == "count") return Rolled;
        if (f.Kind == "unrevealed") return (f.Ids[0].Contains("suffix") ? 0 : Unrevealed.Prefix) + (f.Ids[0].Contains("prefix") ? 0 : Unrevealed.Suffix);
        if (f.Kind == "empty") return Empty is not { } e ? null : f.Ids[0].Contains("prefix") ? e.Prefix : f.Ids[0].Contains("suffix") ? e.Suffix : e.Prefix + e.Suffix;
        double? Sum(Dictionary<string, double> counts)
        {
            var parts = Item.Mods.Where(m => f.Kind == "pseudo" || ItemMod.GoTogether(m.Kind, f.Kind)).SelectMany(m => m.Lines)
                .Where(l => counts.ContainsKey(l.Stat.Ref) && (f.Option is null || f.Option == l.Text.Value)).Select(l => (l.Roll?.Value ?? 1) * counts[l.Stat.Ref]).ToList();
            return parts.Count == 0 ? null : f.Negated ? -parts.Sum() : parts.Sum();
        }
        return f.EachOf is { } each ? each.Select(Sum).Min(v => v ?? 0) is var least && least > 0 ? least : null : Sum(f.Counts);
    }
}

/// The answer to a search: its cheapest offers, how many there are in all, and its page on the site.
record SearchResult(List<Listing> Offers, int Total, string Id);

/// Something went wrong that the player should read.
class TradeSiteException(string message) : Exception(message);

/// The search asks for more than the site allows without a login.
class TooComplexException(bool signedIn) : TradeSiteException(signedIn ? "This search is too big for the trade site, even with your login. Untick something."
    : "The trade site only takes small searches without a login. Untick something, or sign in for bigger ones.")
{
    /// Whether the site knew the player.
    public bool SignedIn => signedIn;
}

/// The player's login on the trade site, which only PoETool's browser window has. It sends a request along with it and
/// gives back the answer; the login itself is never seen here.
interface ITradeLogin
{
    /// Whether the player wants it used for searches.
    bool IsOn { get; }
    /// Whether they may have signed in before.
    bool Exists { get; }
    void TurnOn();
    Task<HttpResponseMessage> Send(HttpRequestMessage request, CancellationToken stop);
}

/// Searches the trade site the way Exiled Exchange 2 does. One search for each time the player asks, never by itself,
/// within the limits the site gives; nothing is kept beyond a few minutes in memory.
class TradeSite : IDisposable
{
    private const string Home = "https://www.pathofexile.com";
    private const int AtOnce = 10, Pages = 2;
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(5);

    private readonly HttpClient client;
    private readonly TradeData data;
    private readonly string? log;
    private readonly RateLimit searches = new(), fetches = new(), loginSearches = new(), loginFetches = new();
    /// Only for searches the site refuses without it, and only when the player turned that on.
    public ITradeLogin? Login { get; init; }
    private readonly Dictionary<string, (DateTime At, SearchResult Result)> recent = [];

    public TradeSite(TradeData data, HttpMessageHandler? handler = null, string? log = null)
    {
        (this.data, this.log) = (data, log);
        client = new HttpClient(handler ?? new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("PoETool/" + (typeof(TradeSite).Assembly.GetName().Version?.ToString(2) ?? "1"));
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    }

    /// The search on the site itself, for the browser. With an id it is one that was made already.
    public static string Page(string league, JsonObject request, string? id) =>
        $"{Home}/trade2/search/poe2/{Uri.EscapeDataString(league)}" + (id is null ? "?q=" + Uri.EscapeDataString(request.ToJsonString()) : "/" + id);

    /// The same search with one seller's items only, all of them, so the offer is at the top with the site's own buttons:
    /// travelling to a hideout takes the player's login, which only the browser has.
    public static string SellerPage(string league, JsonObject request, string seller)
    {
        var filters = request["query"]!["filters"]!["trade_filters"]!["filters"]!.AsObject();
        filters.Remove("collapse");
        filters["account"] = new JsonObject { ["input"] = seller };
        // Asking for a seller is a big part of what the site takes. One seller's offers are few, so the rest can be less exact.
        for (int steps = 1; steps <= LeftOut.Length && TradePreset.Size(request) > TradePreset.Most; steps++) MakeSmaller(request, steps);
        var groups = request["query"]!["stats"]!.AsArray();
        while (TradePreset.Size(request) > TradePreset.Most && groups.LastOrDefault(g => g!["type"]!.GetValue<string>() == "weight") is { } sum) groups.Remove(sum);
        return Page(league, request, null);
    }

    /// `waiting` gets the seconds left while the site's limits make it wait, and 0 when it goes on. `soFar` gets
    /// the cheapest offers while the rest is still on its way.
    public async Task<SearchResult> Search(TradePreset preset, string league, Action<int> waiting, Action<SearchResult> soFar, CancellationToken stop)
    {
        var body = preset.Request().ToJsonString();
        foreach (var old in recent.Where(r => DateTime.UtcNow - r.Value.At > Fresh).Select(r => r.Key).ToList()) recent.Remove(old);
        if (recent.TryGetValue(league + body, out var had)) return had.Result;

        JsonNode found;
        if (DateTime.UtcNow > learnedUntil) (small, refused) = (0, int.MaxValue);
        Dictionary<string, string> left;
        bool cheap = false;
        // With the login nothing has to be left out. What is as big as one that was refused goes there right away.
        bool mayLogin = Login is { IsOn: true }, login = mayLogin && TradePreset.Size(preset.Request()) >= refused;
        while (true)
        {
            (var asked, left) = Fitted(preset, cheap, mayLogin ? 0 : small);
            var sent = asked.ToJsonString();
            try
            {
                found = await Ask(searches, () => new(HttpMethod.Post, $"{Home}/api/trade2/search/{Uri.EscapeDataString(league)}")
                    { Content = new StringContent(sent, Encoding.UTF8, "application/json") }, waiting, stop, login);
                break;
            }
            catch (TooComplexException)
            {
                int size = TradePreset.Size(asked);
                Log($"too complex{(login ? " with login" : "")}: {size}");
                if (login) throw;
                learnedUntil = DateTime.UtcNow.AddHours(1);
                refused = Math.Min(refused, size);
                if (mayLogin) login = true;
                else if (!cheap && !JsonNode.DeepEquals(preset.Request(), preset.Request(cheap: true))) cheap = true;
                else if (small == LeftOut.Length) throw;
                else small++;
            }
        }
        var id = found["id"]?.GetValue<string>() ?? throw new TradeSiteException("The trade site gave an answer PoETool does not understand.");
        var ids = found["result"]?.AsArray().Select(r => r!.GetValue<string>()).ToList() ?? [];
        var offers = new List<Listing>();
        SearchResult? result = null;
        foreach (var some in ids.Chunk(AtOnce).Take(Pages))
        {
            JsonNode answer;
            try { answer = await Ask(fetches, () => new(HttpMethod.Get, $"{Home}/api/trade2/fetch/{string.Join(',', some)}?query={id}"), waiting, stop, login); }
            // The cheapest ones are there already; that will do.
            catch (TradeSiteException) when (result is not null) { break; }
            foreach (var one in answer["result"]?.AsArray() ?? [])
                if (one is JsonObject o && Fits(o["item"], left) && Read(o, preset.Item, data) is { } listing) offers.Add(listing);
            Keep();
            soFar(result!);
        }
        if (result is null) Keep();
        return result!;

        void Keep()
        {
            result = new SearchResult(Together(offers), found["total"]?.GetValue<int>() ?? offers.Count, id);
            recent[league + body] = (DateTime.UtcNow, result);
        }
    }

    // ---- Searches the site finds too big.

    /// What a search can do without, as the offers say it themselves: first what hardly any offer is, then the rest.
    private static readonly (string Group, string Name)[][] LeftOut =
    [
        [("misc_filters", "sanctified"), ("misc_filters", "mirrored"), ("misc_filters", "twice_corrupted"), ("misc_filters", "fractured_item"), ("trade_filters", "collapse")],
        [("misc_filters", "corrupted"), ("type_filters", "rarity")],
    ];
    /// How much of that is left out, and how big the smallest refused search was. Kept for an hour, so that
    /// not every search is refused first.
    private int small, refused = int.MaxValue;
    private DateTime learnedUntil;

    /// Takes the first `steps` of those out of a search. Gives back what they asked for, to check it on the offers.
    private static Dictionary<string, string> MakeSmaller(JsonObject request, int steps)
    {
        var left = new Dictionary<string, string>();
        var filters = request["query"]!["filters"]!.AsObject();
        foreach (var (group, name) in LeftOut.Take(steps).SelectMany(s => s))
        {
            if (filters[group]?["filters"] is not JsonObject inner || inner[name] is not { } filter) continue;
            left[name] = filter["option"]!.GetValue<string>();
            inner.Remove(name);
            if (inner.Count == 0) filters.Remove(group);
        }
        return left;
    }

    /// The search with at least so many of those steps left out, and more when it would be too big even with a login.
    public static (JsonObject Request, Dictionary<string, string> Left) Fitted(TradePreset preset, bool cheap = false, int steps = 0)
    {
        while (true)
        {
            var request = preset.Request(cheap);
            var left = MakeSmaller(request, steps);
            if (TradePreset.Size(request) <= TradePreset.Most || cheap && steps >= LeftOut.Length) return (request, left);
            if (steps < LeftOut.Length) steps++; else cheap = true;
        }
    }

    /// Whether an offer is what the left out filters asked for.
    private static bool Fits(JsonNode? item, Dictionary<string, string> left)
    {
        bool Is(string flag) => item?[flag] is JsonValue v && v.TryGetValue(out bool yes) && yes;
        return left.All(l => l.Key switch
        {
            "sanctified" => Is("sanctified") == (l.Value == "true"),
            "mirrored" => Is("duplicated") == (l.Value == "true"),
            "twice_corrupted" => Is("doubleCorrupted") == (l.Value == "true"),
            "fractured_item" => Is("fractured") == (l.Value == "true"),
            "corrupted" => (Is("corrupted") || Is("doubleCorrupted")) == (l.Value == "true"),
            "rarity" => item?["rarity"]?.GetValue<string>().ToLowerInvariant() is not { } rarity || (l.Value == "nonunique" ? rarity != "unique" : rarity == l.Value),
            _ => true,
        });
    }

    private async Task<JsonNode> Ask(RateLimit limit, Func<HttpRequestMessage> request, Action<int> waiting, CancellationToken stop, bool login)
    {
        bool search = limit == searches;
        // The site counts these by themselves.
        if (login) limit = search ? loginSearches : loginFetches;
        for (bool waited = false; limit.Wait() is var left; waited = true)
        {
            if (left <= TimeSpan.Zero)
            {
                if (waited) waiting(0);
                break;
            }
            if (left > TimeSpan.FromMinutes(1)) throw new TradeSiteException($"The trade site asks to wait {Math.Ceiling(left.TotalMinutes)} minutes before the next search.");
            waiting((int)Math.Ceiling(left.TotalSeconds));
            await Task.Delay(left < TimeSpan.FromMilliseconds(250) ? left : TimeSpan.FromMilliseconds(250), stop);
        }
        limit.Sent();
        var clock = Stopwatch.StartNew();
        HttpResponseMessage response;
        string text;
        try
        {
            response = login ? await Login!.Send(request(), stop) : await client.SendAsync(request(), stop);
            text = await response.Content.ReadAsStringAsync(stop);
        }
        catch (HttpRequestException) { throw new TradeSiteException("The trade site could not be reached."); }
        catch (TaskCanceledException) when (!stop.IsCancellationRequested) { throw new TradeSiteException("The trade site took too long to answer."); }
        using (response)
        {
            limit.Learn(response.Headers);
            Log($"{(search ? "search" : "offers")}{(login ? " with login" : "")} {(int)response.StatusCode} {clock.ElapsedMilliseconds} ms, {RateLimit.Shown(response.Headers)}, next in {limit.Wait().TotalSeconds:0} s");
            JsonNode? json = null;
            try { json = JsonNode.Parse(text); } catch (JsonException) { }
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                throw new TradeSiteException($"Too many searches for now. The trade site asks to wait {Math.Ceiling(limit.Wait().TotalSeconds)} seconds.");
            var problem = json?["error"]?["message"]?.GetValue<string>();
            // It has limits for an account only when it knows whose the request is.
            bool known = login && response.Headers.TryGetValues("x-rate-limit-rules", out var rules) && string.Join(",", rules).Contains("account", StringComparison.OrdinalIgnoreCase);
            if (search && problem?.Contains("too complex", StringComparison.OrdinalIgnoreCase) == true) throw new TooComplexException(known);
            if (login && !known && response.StatusCode == HttpStatusCode.Unauthorized) throw new TooComplexException(false);
            if (problem is not null) throw new TradeSiteException("The trade site says: " + problem);
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized) throw new TradeSiteException("The trade site does not accept searches from PoETool. \"Open trade site\" still works.");
            if (!response.IsSuccessStatusCode || json is null) throw new TradeSiteException($"The trade site has a problem right now (error {(int)response.StatusCode}).");
            return json;
        }
    }

    /// How fast the site answers and what it allows; not what was searched for or found.
    private void Log(string line)
    {
        if (log is null) return;
        try
        {
            if (File.Exists(log) && new FileInfo(log).Length > 100_000) File.Delete(log);
            File.AppendAllText(log, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // ---- Reading the offers.

    private static readonly (string Part, string Kind)[] Parts = [("enchantMods", "enchant"), ("runeMods", "rune"), ("implicitMods", "implicit"), ("fracturedMods", "fractured"),
        ("explicitMods", "explicit"), ("desecratedMods", "desecrated"), ("craftedMods", "crafted")];

    /// Null when it was sold in the meantime or has no price.
    public static Listing? Read(JsonObject answer, TradeItem like, TradeData data)
    {
        if (answer["gone"]?.GetValue<bool>() == true || answer["listing"] is not JsonObject offer || answer["item"] is not JsonObject item || offer["price"] is not JsonObject price) return null;
        var mods = new List<(string, string)>();
        foreach (var (part, kind) in Parts)
            foreach (var mod in item[part]?.AsArray() ?? [])
            {
                if (mod is JsonValue) mods.Add((kind, mod.GetValue<string>()));
                // The newer form says of each what it is.
                else if (mod?["description"]?.GetValue<string>() is { } text)
                    mods.Add((new[] { "fractured", "desecrated", "crafted" }.FirstOrDefault(k => mod["flags"]?[k]?.GetValue<bool>() == true) ?? kind, text));
            }
        var read = TradeItem.Listed(like, mods, data);
        read.ItemLevel = item["ilvl"]?.GetValue<int>() ?? 0;
        read.Rarity = item["rarity"]?.GetValue<string>() ?? like.Rarity;
        foreach (var property in item["properties"]?.AsArray() ?? [])
            if (property?["values"] is JsonArray { Count: > 0 } values)
                read.ReadProperty(TradeItem.Plain(property["name"]?.GetValue<string>() ?? "") + ": " + string.Join(", ", values.Select(v => v?[0]?.GetValue<string>())));

        var extended = item["extended"] as JsonObject;
        var worked = new Dictionary<string, double>();
        void Set(string name, double shown)
        {
            double value = extended?[name] is JsonValue v && v.TryGetValue(out double better) ? better : shown;
            if (value > 0) worked[name] = value;
        }
        foreach (var (name, shown) in new[] { ("ar", read.Armour), ("ev", read.Evasion), ("es", read.EnergyShield), ("ward", read.Ward), ("block", read.Block), ("aps", read.AttacksPerSecond),
            ("crit", read.Crit), ("spirit", read.Spirit), ("reload_time", read.Reload), ("pdps", read.Physical * read.AttacksPerSecond), ("edps", read.Elemental * read.AttacksPerSecond) }) Set(name, shown);
        Set("dps", worked.GetValueOrDefault("pdps") + worked.GetValueOrDefault("edps"));

        foreach (var (id, number) in read.MapBonuses) if (number > 0) worked[TradePreset.Own[id]] = number;

        var tiers = Tiers(item, extended);
        OfferCard? card = null;
        // Only for looking at, so the price is still good without it.
        try { card = OfferCard.Read(item, offer); }
        catch (Exception e) when (e is InvalidOperationException or FormatException or ArgumentException) { }

        return new()
        {
            Id = answer["id"]?.GetValue<string>() ?? "", Card = card, Amount = price["amount"]?.GetValue<double>() ?? 0, Currency = price["currency"]?.GetValue<string>() ?? "",
            Seller = offer["account"]?["name"]?.GetValue<string>() ?? "",
            Since = DateTimeOffset.TryParse(offer["indexed"]?.GetValue<string>(), CultureInfo.InvariantCulture, out var since) ? since : DateTimeOffset.UtcNow,
            Icon = item["icon"]?.GetValue<string>(), Item = read, Worked = worked, Empty = Room(tiers, read, like), Unrevealed = Hidden(item), Rolled = tiers?.Count,
        };
    }

    /// Null when the site does not say.
    private static List<string>? Tiers(JsonObject item, JsonObject? extended)
    {
        // Its tiers are "P3" for the third prefix tier and "S1" for the best suffix. The older form has them in `extended`.
        var tiers = (extended?["mods"] as JsonObject)?.Where(p => p.Key is "explicit" or "fractured" or "desecrated" or "crafted").SelectMany(p => p.Value?.AsArray() ?? []).Select(m => m?["tier"]?.GetValue<string>()).ToList()
            ?? Parts.Where(p => p.Kind is not ("enchant" or "rune" or "implicit")).SelectMany(p => item[p.Part]?.AsArray() ?? []).Where(m => m is JsonObject)
                .SelectMany(m => m!["mods"]?.AsArray() ?? []).DistinctBy(m => (m?["name"]?.GetValue<string>(), m?["tier"]?.GetValue<string>())).Select(m => m?["tier"]?.GetValue<string>()).ToList();
        return tiers.Count == 0 || tiers.Any(string.IsNullOrEmpty) ? null : tiers.OfType<string>().ToList();
    }

    private static (int, int) Hidden(JsonObject item)
    {
        var sides = (item["veiledMods"] as JsonArray ?? []).Select(m => (m is JsonValue ? m : m?["description"])?.GetValue<string>() ?? "").ToList();
        int before = sides.Count(s => s.StartsWith("Prefix"));
        return (before, sides.Count - before);
    }

    private static (int, int)? Room(List<string>? tiers, TradeItem read, TradeItem like)
    {
        if (tiers is null) return null;
        int each = read.Rarity == "Magic" ? 1 : like.Category == "Jewel" || like.IsTablet ? 2 : 3;
        return (Math.Max(0, each - tiers.Count(t => t[0] == 'P')), Math.Max(0, each - tiers.Count(t => t[0] == 'S')));
    }

    private static List<Listing> Together(List<Listing> offers)
    {
        var list = new List<Listing>();
        foreach (var o in offers) o.Times = 1;
        foreach (var o in offers)
            if (list.FirstOrDefault(l => l.Seller == o.Seller && l.Seller != "" && l.Amount == o.Amount && l.Currency == o.Currency) is { } same) same.Times++;
            else list.Add(o);
        return list;
    }

    public void Dispose() => client.Dispose();
}

/// Keeps to the limits the trade site sends along with each answer: at most so many requests in so many seconds.
class RateLimit
{
    /// `Others` are requests the site counts that are not ours: the browser and other programs on this connection.
    private record Rule(int Most, TimeSpan Within, List<DateTime> Others);

    /// Until the site has said what it allows.
    private List<Rule> rules = [new(1, TimeSpan.FromSeconds(5), [])];
    private readonly List<DateTime> sent = [];
    private DateTime blockedUntil;

    /// Our clock and the site's are not the same.
    private static readonly TimeSpan Spare = TimeSpan.FromSeconds(1);

    public Func<DateTime> Now = () => DateTime.UtcNow;

    /// How long to wait before the next request.
    public TimeSpan Wait()
    {
        var now = Now();
        var free = blockedUntil;
        foreach (var (most, within, others) in rules)
        {
            var counted = sent.Concat(others).Where(s => now - s < within + Spare).Order().ToList();
            if (counted.Count >= most && counted[counted.Count - most] + within + Spare is var then && then > free) free = then;
        }
        return free > now ? free - now : TimeSpan.Zero;
    }

    public void Sent()
    {
        sent.Add(Now());
        if (sent.Count > 500) sent.RemoveRange(0, 100);
    }

    public void Learn(System.Net.Http.Headers.HttpResponseHeaders headers)
    {
        string? Get(string name) => headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;
        var now = Now();
        if (headers.RetryAfter?.Delta is { } after) blockedUntil = now + after + Spare;
        if (Get("x-rate-limit-rules") is not { } names) return;
        var learned = new List<Rule>();
        foreach (var name in names.Split(',', StringSplitOptions.TrimEntries))
        {
            // "5:10:60,15:60:300" is at most 5 in 10 seconds or else wait 60, and so on; the state is "1:10:0,1:60:0".
            var limits = Numbers(Get("x-rate-limit-" + name));
            var state = Numbers(Get($"x-rate-limit-{name}-state"));
            for (int i = 0; i < limits.Count; i++)
            {
                var within = TimeSpan.FromSeconds(limits[i][1]);
                int most = Math.Max(1, limits[i][0]);
                var others = rules.Find(r => r.Most == most && r.Within == within && !learned.Contains(r))?.Others ?? [];
                learned.Add(new(most, within, others));
                if (i >= state.Count) continue;
                // Each limit has a count of its own, and the site knows best, also when it is less than we thought.
                others.RemoveAll(s => now - s >= within + Spare);
                int extra = Math.Max(0, state[i][0] - sent.Count(s => now - s < within + Spare));
                if (others.Count > extra) others.RemoveRange(extra, others.Count - extra);
                while (others.Count < extra) others.Add(now);
                if (state[i][2] > 0 && now + TimeSpan.FromSeconds(state[i][2]) + Spare is var until && until > blockedUntil) blockedUntil = until;
            }
        }
        if (learned.Count > 0) rules = learned;
    }

    /// For the log: "Ip 5:10:60,15:60:300 used 1:10:0,1:60:0".
    public static string Shown(System.Net.Http.Headers.HttpResponseHeaders headers)
    {
        string Get(string name) => headers.TryGetValues(name, out var values) ? string.Join(",", values) : "?";
        return string.Join("; ", Get("x-rate-limit-rules").Split(',', StringSplitOptions.TrimEntries).Select(r => $"{r} {Get("x-rate-limit-" + r)} used {Get($"x-rate-limit-{r}-state")}"));
    }

    private static List<int[]> Numbers(string? text) => (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(t => t.Split(':').Select(n => int.TryParse(n, out int v) ? v : 0).ToArray()).Where(t => t.Length == 3).ToList();
}

/// The game's own pictures of the currencies, from the address the trade site has for them. Each is fetched once and kept.
class CurrencyPictures(Dictionary<string, string[]> currencies, string folder)
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly ConcurrentDictionary<string, Bitmap?> pictures = new();

    /// Null while there is none; the name has to do then.
    public Bitmap? this[string currency] => pictures.GetValueOrDefault(currency);

    public string Name(string currency) => currencies.TryGetValue(currency, out var known) ? known[0] : currency;

    public async Task Load(IEnumerable<string> wanted)
    {
        await Task.WhenAll(wanted.Distinct().Where(c => !pictures.ContainsKey(c)).Select(async currency =>
        {
            if (!currencies.TryGetValue(currency, out var known)) return;
            var path = Path.Combine(folder, currency + ".png");
            try
            {
                var bytes = File.Exists(path) ? await File.ReadAllBytesAsync(path) : null;
                if (bytes is null)
                {
                    bytes = await Client.GetByteArrayAsync(known[1]);
                    Directory.CreateDirectory(folder);
                    await File.WriteAllBytesAsync(path, bytes);
                }
                using var image = Image.FromStream(new MemoryStream(bytes));
                pictures[currency] = new Bitmap(image);
            }
            // No picture then. The next search tries again.
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or ArgumentException or UnauthorizedAccessException) { }
        }));
    }
}

/// The game's own pictures of the items on offer, from the address that comes with each offer. Kept in memory
/// until PoETool closes, so each is fetched once.
static class ItemPictures
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly ConcurrentDictionary<string, Bitmap> Pictures = new();

    /// Null while there is none.
    public static Bitmap? Get(string? address) => address is null ? null : Pictures.GetValueOrDefault(address);

    public static Task Load(IEnumerable<string?> addresses) =>
        Task.WhenAll(addresses.OfType<string>().Distinct().Where(a => !Pictures.ContainsKey(a) && a.StartsWith("https://web.poecdn.com/")).Select(async address =>
        {
            try
            {
                using var image = Image.FromStream(new MemoryStream(await Client.GetByteArrayAsync(address)));
                Pictures[address] = new Bitmap(image);
            }
            // The offer is shown without one then. The next search tries again.
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or ArgumentException) { }
        }));
}
