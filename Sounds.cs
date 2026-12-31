using System.Text;
using System.Text.RegularExpressions;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Playback;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace PoETool;

/// The player's own sounds for drops. PoETool keeps a copy of each, and puts another beside the filters, where the game looks for it.
/// The game gets nothing but MP3s, which NeverSink's own filters use as well.
static partial class Sounds
{
    /// The one look for all of the best drops, whatever they are.
    public const string Best = "best";

    /// A way that filters show drops, by its colours and beam: NeverSink uses the same few in every strictness, and an item changes
    /// from one to another with its price. `Name` and `Note` are for those where no item says it better.
    public record Look(string Id, string Group, string[] Keys, string Name = "", string Note = "");

    /// Each key is the colour of the text, that of what is behind it, and the beam.
    public static readonly Look[] Looks =
    [
        new(Best, "Currency and other valuables", ["255 0 0|255 255 255|Red"]),
        new("currency a", "Currency and other valuables", ["255 255 255|245 105 90|Red"]),
        new("currency b", "Currency and other valuables", ["0 0 0|245 105 90|Yellow"]),
        new("currency c", "Currency and other valuables", ["0 0 0|245 139 87|White"]),
        new("currency d", "Currency and other valuables", ["0 0 0|240 180 100|White"]),
        new("tablets a", "Tablets, fragments and splinters", ["255 255 255|220 0 255|Red"]),
        new("tablets b", "Tablets, fragments and splinters", ["0 0 0|220 0 255|Purple"]),
        new("tablets c", "Tablets, fragments and splinters", ["0 0 0|180 75 225|Purple", "0 0 0|180 75 225|Purple Temp"]),
        new("uniques a", "Uniques", ["255 255 255|188 96 37|Red"], "Unique", "worth a lot"),
        new("uniques b", "Uniques", ["0 0 0|188 96 37|Blue"], "Unique", "could be worth a lot"),
        new("uniques c", "Uniques", ["188 96 37|53 13 13|Brown"], "Unique", "all others"),
        new("waystones a", "Waystones", ["145 30 220|235 220 245|Red"], "Waystone", "the best ones"),
        new("waystones b", "Waystones", ["145 30 220|200 200 200|Yellow"], "Waystone", "good ones"),
        new("waystones c", "Waystones", ["0 0 0|235 235 235|Yellow", "0 0 0|200 200 200|Yellow Temp"], "Waystone", "all others"),
        new("gear a", "Gear and gems", ["0 240 190|0 75 30|Blue", "0 240 190||Blue"], "Special gear", "high tiers and rare bases"),
        new("gear b", "Gear and gems", ["125 255 89|0 50 0|Red"], "Base for chancing", "could become a valuable unique"),
        new("gems", "Gear and gems", ["20 240 240|6 0 60|Cyan", "20 240 240||Cyan"], "Uncut gem"),
    ];
    public const string Files = "*.mp3;*.wav;*.ogg;*.m4a;*.wma;*.flac";
    private const string Ours = "PoETool sound ";
    private const long Largest = 5_000_000;

    private static string Folder => Path.Combine(Installation.Home, "sounds");

    public static bool IsFile(string? sound) => sound is not null && FileName().IsMatch(sound);
    public static string PathOf(string sound) => Path.Combine(Folder, sound);
    public static string Name(string sound) => sound[Ours.Length..^4];

    /// Takes over a file of the player's, and gives back what it is called here.
    public static async Task<string> Add(string path)
    {
        Directory.CreateDirectory(Folder);
        var made = Path.Combine(Folder, "new.tmp.mp3");
        if (IsMp3(path)) File.Copy(path, made, true);
        else await Convert(path, made);
        try
        {
            if (new FileInfo(made).Length > Largest) throw new InvalidDataException("That sound is too long. Pick one under 5 MB.");
            var bytes = await File.ReadAllBytesAsync(made);
            var name = new string([.. Path.GetFileNameWithoutExtension(path).Normalize(NormalizationForm.FormD).Where(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '-' or '_')]).Trim();
            name = name.Length == 0 ? "custom" : name[..Math.Min(name.Length, 40)].Trim();
            for (int n = 1; ; n++)
            {
                var file = $"{Ours}{name}{(n == 1 ? "" : " " + n)}.mp3";
                if (!File.Exists(PathOf(file))) { File.Move(made, PathOf(file)); return file; }
                if (bytes.AsSpan().SequenceEqual(File.ReadAllBytes(PathOf(file)))) return file;
            }
        }
        finally { File.Delete(made); }
    }

    private static bool IsMp3(string path)
    {
        if (!path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)) return false;
        using var file = File.OpenRead(path);
        var head = new byte[3];
        return file.Read(head) == 3 && (head is [(byte)'I', (byte)'D', (byte)'3'] || head[0] == 0xFF && (head[1] & 0xE0) == 0xE0);
    }

    private static async Task Convert(string from, string to)
    {
        const string Unreadable = "Windows can't read that sound. Try an MP3 or WAV file.";
        try
        {
            var target = await (await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(to)!)).CreateFileAsync(Path.GetFileName(to), CreationCollisionOption.ReplaceExisting);
            var job = await new MediaTranscoder().PrepareFileTranscodeAsync(await StorageFile.GetFileFromPathAsync(Path.GetFullPath(from)), target, MediaEncodingProfile.CreateMp3(AudioEncodingQuality.High));
            if (!job.CanTranscode) throw new InvalidDataException(Unreadable);
            await job.TranscodeAsync();
        }
        catch (Exception e) when (e is not (InvalidDataException or IOException or UnauthorizedAccessException)) { throw new InvalidDataException(Unreadable, e); }
    }

    /// Puts those that are chosen beside the filters. Gives back only the choices that can be used: a filter that names a file
    /// that is not there would not load.
    public static Dictionary<string, string> Place(Dictionary<string, string> chosen, string game)
    {
        var good = new Dictionary<string, string>();
        foreach (var (look, sound) in chosen)
        {
            if (!IsFile(sound) || !Looks.Any(l => l.Id == look)) continue;
            var (own, there) = (new FileInfo(PathOf(sound)), new FileInfo(Path.Combine(game, sound)));
            if (own.Exists && (!there.Exists || there.Length != own.Length)) own.CopyTo(there.FullName, true);
            if (own.Exists || there.Exists) good[look] = sound;
        }
        return good;
    }

    private static MediaPlayer? player;

    public static void Play(string sound)
    {
        player ??= new MediaPlayer { Volume = 0.6 };
        player.Source = MediaSource.CreateFromUri(new Uri(PathOf(sound)));
        player.Play();
    }

    public static void Stop() => player?.Pause();

    [GeneratedRegex(@"^PoETool sound [A-Za-z0-9 _-]+\.mp3$")] private static partial Regex FileName();
}
