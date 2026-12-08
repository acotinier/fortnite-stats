using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FortniteStats;

/// Nom et image des tenues, d'après le corps du personnage noté dans le replay. Source : fortnite-api.com, sans clé.
/// La liste des tenues et chaque image sont téléchargées une fois, puis lues depuis le disque.
public static class Skins
{
    public record Skin(string Name, ImageSource Image);
    public record Outfit(string Id, string Name, string Icon);

    static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FortniteStats", "skins");
    static readonly string IndexPath = Path.Combine(Dir, "tenues.json");
    static readonly Dictionary<string, Skin> Loaded = [];   // par corps de personnage ; lu et écrit depuis l'interface

    // « CP_Athena_Body_F_CardboardCrew_Holiday » et « Character_CardboardCrew_Holiday » désignent la même tenue.
    static readonly HashSet<string> Noise = ["cp", "athena", "body", "commando", "med", "sml", "lrg", "character", "cid"];

    public static Skin? Get(string? body) => body is not null && Loaded.TryGetValue(body, out var skin) ? skin : null;

    static (string? Gender, string[] Words) Key(string name)
    {
        var words = name.ToLowerInvariant().Split('_', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !Noise.Contains(w) && !w.All(char.IsDigit)).ToList();
        return (words.FirstOrDefault(w => w is "f" or "m"), words.Where(w => w is not ("f" or "m")).ToArray());
    }

    static Outfit? Find(Dictionary<string, Outfit> index, string body)
    {
        var (gender, words) = Key(body);
        for (var n = words.Length; n > 0; n--)   // une variante inconnue (« _Shore ») retombe sur la tenue de base
        {
            var name = string.Join('_', words.Take(n));
            if (index.TryGetValue($"{gender}|{name}", out var outfit) || index.TryGetValue($"|{name}", out outfit)) return outfit;
        }
        return null;
    }

    /// Charge les images des corps demandés. Vrai si de nouvelles sont arrivées ; sans réseau, rien ne s'affiche.
    public static async Task<bool> Ensure(IEnumerable<string?> bodies)
    {
        var wanted = bodies.OfType<string>().Distinct().Where(b => !Loaded.ContainsKey(b)).ToList();
        if (wanted.Count == 0) return false;
        var added = false;
        try
        {
            using var http = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(30) };
            Directory.CreateDirectory(Dir);
            var index = await Task.Run(() => Index(http, refresh: false));
            // Une tenue inconnue peut être sortie depuis : la liste est reprise, au plus une fois par jour.
            if (wanted.Any(b => Find(index, b) is null) && DateTime.Now - File.GetLastWriteTime(IndexPath) > TimeSpan.FromDays(1))
                index = await Task.Run(() => Index(http, refresh: true));

            foreach (var body in wanted)
            {
                if (Find(index, body) is not { } outfit) continue;
                var file = Path.Combine(Dir, string.Concat(outfit.Id.Split(Path.GetInvalidFileNameChars())) + ".png");
                if (!File.Exists(file))
                {
                    await File.WriteAllBytesAsync(file + ".tmp", await http.GetByteArrayAsync(outfit.Icon));
                    File.Move(file + ".tmp", file, true);
                }
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = 256;
                image.UriSource = new Uri(file);
                image.EndInit();
                image.Freeze();
                Loaded[body] = new Skin(outfit.Name, image);
                added = true;
            }
        }
        catch (Exception) { }   // nouvel essai au prochain chargement
        return added;
    }

    static async Task<Dictionary<string, Outfit>> Index(HttpClient http, bool refresh)
    {
        List<Outfit>? outfits = null;
        if (!refresh && File.Exists(IndexPath))
        {
            try { outfits = JsonSerializer.Deserialize<List<Outfit>>(await File.ReadAllTextAsync(IndexPath)); }
            catch (JsonException) { }   // liste abîmée : reprise ci-dessous
        }
        if (outfits is null)
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync("https://fortnite-api.com/v2/cosmetics/br?language=fr"));
            outfits = doc.RootElement.GetProperty("data").EnumerateArray()
                .Where(c => c.GetProperty("type").GetProperty("value").GetString() == "outfit" && c.GetProperty("images").TryGetProperty("icon", out _))
                .Select(c => new Outfit(c.GetProperty("id").GetString()!, c.GetProperty("name").GetString() ?? "", c.GetProperty("images").GetProperty("icon").GetString()!))
                .ToList();
            await File.WriteAllTextAsync(IndexPath + ".tmp", JsonSerializer.Serialize(outfits));
            File.Move(IndexPath + ".tmp", IndexPath, true);
        }

        var index = new Dictionary<string, Outfit>();
        foreach (var outfit in outfits)
        {
            var (gender, words) = Key(outfit.Id);
            var name = string.Join('_', words);
            index.TryAdd($"{gender}|{name}", outfit);
            index.TryAdd($"|{name}", outfit);
        }
        return index;
    }
}
