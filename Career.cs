using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace FortniteStats;

/// Stats officielles de fortnite-api.com : toutes les parties du compte, pas seulement celles dont on a le replay.
/// Il faut une clé API : celle intégrée à l'app, sinon une clé gratuite de https://dash.fortnite-api.com.
public static class Career
{
    public record Account(string Id, string Name);
    public record BattlePass(int Level, int Progress);
    public record Mode(long Score, double ScorePerMatch, long Wins, long Top3, long Top5, long Top6, long Top10, long Top12, long Top25,
        long Kills, long Deaths, long Matches, long MinutesPlayed, long PlayersOutlived, DateTime LastModified);
    public record Platform(Mode? Overall, Mode? Solo, Mode? Duo, Mode? Trio, Mode? Squad, Mode? Ltm);
    public record Stats(Platform? All, Platform? KeyboardMouse, Platform? Gamepad, Platform? Touch);
    public record Data(Account Account, BattlePass? BattlePass, Stats Stats);
    record Response(int Status, Data? Data, string? Error);

    /// Réglages gardés d'un lancement à l'autre, dans le dossier de l'app (propre au compte Windows).
    public class Settings
    {
        public string? ApiKey { get; set; }
        public string? Player { get; set; }
        public double? OverlayLeft { get; set; }      // null : à droite de l'écran
        public double? OverlayTop { get; set; }
        public double OverlayOpacity { get; set; } = 0.6;
        public bool OverlayCompact { get; set; }
        public bool OverlaySeen { get; set; }         // l'annonce de l'overlay a été fermée

        static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FortniteStats", "settings.json");

        public static Settings Load()
        {
            try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
            catch (Exception) { return new(); }
        }

        public void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
    }

    /// Une erreur à montrer telle quelle : clé refusée, compte introuvable ou privé, service injoignable.
    public class Problem(string message) : Exception(message);

    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    /// Clé intégrée à la compilation depuis apikey.txt ; null dans une app compilée sans.
    public static readonly string? BundledKey = ReadBundledKey();

    static string? ReadBundledKey()
    {
        using var stream = typeof(Career).Assembly.GetManifestResourceStream("apikey");
        return stream is null ? null : new StreamReader(stream).ReadToEnd().Trim();
    }

    /// season : la saison en cours ; sinon toute la carrière. Null : compte trouvé, mais aucune partie comptée sur la période.
    public static async Task<Data?> Fetch(string apiKey, string player, bool season)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        // La doc annonce l'en-tête Authorization, le client officiel envoie x-api-key : on envoie les deux.
        http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", apiKey.Trim());
        http.DefaultRequestHeaders.TryAddWithoutValidation("x-api-key", apiKey.Trim());
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"FortniteStats/{Updater.CurrentText}");
        var url = $"https://fortnite-api.com/v2/stats/br/v2?name={Uri.EscapeDataString(player.Trim())}&accountType=epic"
                  + $"&timeWindow={(season ? "season" : "lifetime")}&image=none";

        HttpResponseMessage response;
        try { response = await http.GetAsync(url); }
        catch (Exception) { throw new Problem("fortnite-api.com ne répond pas. Vérifie ta connexion, puis réessaie."); }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            Response? parsed = null;
            try { parsed = JsonSerializer.Deserialize<Response>(body, Json); } catch (JsonException) { }
            if (response.IsSuccessStatusCode && parsed?.Data is { } data) return data;
            // En début de saison : « the requested profile didnt play any match yet », avec le même code qu'un pseudo inconnu.
            if (response.StatusCode == HttpStatusCode.NotFound && parsed?.Error?.Contains("any match") == true) return null;
            throw new Problem(response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => BundledKey is null ? "Clé API refusée. Copie-la de nouveau depuis dash.fortnite-api.com."
                    : "fortnite-api.com refuse la clé de l'app. Vérifie qu'une mise à jour n'est pas disponible.",
                HttpStatusCode.Forbidden => $"Les statistiques de « {player.Trim()} » sont privées. Dans Fortnite, rends-les publiques dans les réglages de confidentialité du compte, puis réessaie.",
                HttpStatusCode.NotFound => $"Aucun compte Epic nommé « {player.Trim()} ». Vérifie le pseudo, majuscules comprises.",
                HttpStatusCode.TooManyRequests => "Trop de demandes d'un coup. Réessaie dans une minute.",
                _ => $"fortnite-api.com a répondu : {parsed?.Error ?? ((int)response.StatusCode).ToString()}.",
            });
        }
    }

    /// Le meilleur rang de classement que l'API donne pour chaque mode (le seuil dépend de la taille de l'équipe).
    public static (string Label, long Count) Top(string mode, Mode m) => mode switch
    {
        "Solo" => ("top 10", m.Top10),
        "Duo" => ("top 5", m.Top5),
        "Ensemble" => ("top 10", m.Top10),
        _ => ("top 3", m.Top3),
    };
}
