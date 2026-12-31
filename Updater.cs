using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace PoETool;

/// Looks once a day whether GitHub has a newer release of PoETool. It is only downloaded when the player asks for it,
/// and then sets itself up like the first one did, see Installation.
class Updater
{
    private const string Latest = "https://api.github.com/repos/KenSnyderCode/PoETool/releases/latest", Asset = "PoETool.zip";
    private const string ChangesPage = "https://raw.githubusercontent.com/KenSnyderCode/PoETool/";
    private static readonly TimeSpan Often = TimeSpan.FromHours(20);
    private static readonly string Folder = Path.Combine(Installation.Home, "update");

    public static readonly Version Current = Short(typeof(Updater).Assembly.GetName().Version!);

    private DateTime lastTry;
    private string link = "", hash = "";

    /// Null when this is the newest.
    public Version? Newer { get; private set; }
    public bool Busy { get; private set; }
    /// What changed up to the newer version; null when there is none, or when that could not be read.
    public List<Changes.Entry>? NewerChanges { get; private set; }

    /// Only for a copy that was set up the normal way: one built from the code is updated by building it.
    public async Task CheckDaily()
    {
        if (!Installation.IsInstalled || DateTime.UtcNow - lastTry < Often) return;
        lastTry = DateTime.UtcNow;
        if (!Busy && Directory.Exists(Folder)) Directory.Delete(Folder, true); // What is left of the last update.
        await Check();
    }

    public async Task Check()
    {
        using var http = Client(TimeSpan.FromSeconds(30));
        using var release = JsonDocument.Parse(await http.GetStringAsync(Latest));
        if (!Version.TryParse(release.RootElement.GetProperty("tag_name").GetString()!.TrimStart('v'), out var version) || Short(version) <= Current) return;
        var file = release.RootElement.GetProperty("assets").EnumerateArray().First(a => a.GetProperty("name").GetString() == Asset);
        link = file.GetProperty("browser_download_url").GetString()!;
        hash = file.GetProperty("digest").GetString()!;
        try { NewerChanges = Changes.Read(await http.GetStringAsync($"{ChangesPage}{release.RootElement.GetProperty("tag_name").GetString()}/CHANGELOG.md")); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { } // The update works without.
        Newer = Short(version);
    }

    /// The path of the new program. Throws when the file is not exactly the one in the release.
    public async Task<string> Download()
    {
        Busy = true;
        try
        {
            using var http = Client(TimeSpan.FromMinutes(15));
            var zip = await http.GetByteArrayAsync(link);
            if (!hash.Equals("sha256:" + Convert.ToHexString(SHA256.HashData(zip)), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The download was damaged. Try again later.");
            return await Task.Run(() =>
            {
                Directory.CreateDirectory(Folder);
                using var files = new ZipArchive(new MemoryStream(zip));
                var program = files.Entries.Single(e => e.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
                // Its own name, as setting up closes everything called PoETool.
                var path = Path.Combine(Folder, "PoETool update.exe");
                program.ExtractToFile(path, true);
                return path;
            });
        }
        finally { Busy = false; }
    }

    public static void Start(string program) =>
        Process.Start(new ProcessStartInfo(program) { WorkingDirectory = Path.GetTempPath() })?.Dispose();

    private static HttpClient Client(TimeSpan timeout)
    {
        var http = new HttpClient { Timeout = timeout };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PoETool/1.0");
        return http;
    }

    private static Version Short(Version version) => new(version.Major, version.Minor, Math.Max(version.Build, 0));
}
