using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using FortniteReplayReader;
using FortniteReplayReader.Models;
using Unreal.Core.Models.Enums;

namespace FortniteStats;

/// Kind : knock, elim (moi sur un adversaire) ; knocked, died, revived, rebooted (ce qui m'arrive).
public record Event(double T, string Kind, string? Other, bool OtherBot, string? Weapon, string? Rarity, double? Meters, double X, double Y);
public record Mate(string Name, int? Level, int Kills, bool Bot);
public record Zone(double X, double Y, double R);
public record Spot(double X, double Y, bool Broken, double T = 0);   // T : secondes depuis le début du replay

public class Match
{
    public int Version { get; set; }           // version du lecteur qui a produit ces données
    public string? Build { get; set; }         // version du jeu, ex. « ++Fortnite+Release-38.10 »
    public string File { get; set; } = "";
    public long Size { get; set; }
    public long Modified { get; set; }
    public DateTime Date { get; set; }          // heure locale, telle qu'écrite par le jeu
    public int DurationMs { get; set; }
    public bool Complete { get; set; }          // la partie contient ses statistiques de fin
    public string? Playlist { get; set; }
    public string? Name { get; set; }
    public int? Level { get; set; }
    public int? Placement { get; set; }
    public int? Players { get; set; }
    public int Kills { get; set; }
    public int TeamKills { get; set; }
    public int Assists { get; set; }
    public double Accuracy { get; set; }
    public long WeaponDamage { get; set; }
    public long DamageToPlayers { get; set; }
    public long Revives { get; set; }
    public long DamageTaken { get; set; }
    public long StructureDamage { get; set; }
    public long MaterialsGathered { get; set; }
    public long MaterialsUsed { get; set; }
    public double DistanceKm { get; set; }
    public double? DeathT { get; set; }         // secondes depuis le début du replay
    public List<Mate> Team { get; set; } = [];
    public List<Event> Events { get; set; } = [];
    public List<Zone> Zones { get; set; } = [];
    public float[] Path { get; set; } = [];     // x0, y0, x1, y1… en unités du jeu (1 m = 100)
    public int ChestsOpened { get; set; }
    public int ChestsBroken { get; set; }
    public int TeamChests { get; set; }         // ouverts ou cassés par les coéquipiers
    public List<Spot> Chests { get; set; } = [];
    public string? Skin { get; set; }           // corps du personnage porté, ex. « CP_Athena_Body_F_… »

    public int MyChests => ChestsOpened + ChestsBroken;

    /// Saison du jeu, tirée de la version : « ++Fortnite+Release-44.00 » donne 44 (0 si inconnue).
    [JsonIgnore] public int Season => int.TryParse(Build?.Split('-')[^1].Split('.')[0], out var s) ? s : 0;
}

public static class ReplayParser
{
    public const int Version = 5;   // à augmenter quand Parse extrait de nouvelles données : l'historique sera relu

    public static Match Parse(FileInfo file, CancellationToken cancel = default)
    {
        var reader = new ChestReader(ParseMode.Full, cancel);
        var r = reader.ReadReplay(file.FullName);
        // La bibliothèque saute les paquets qui lèvent une exception : une lecture annulée peut « finir » à moitié vide.
        cancel.ThrowIfCancellationRequested();
        var m = new Match
        {
            Version = Version, Build = r.Header?.Branch,
            File = file.Name, Size = file.Length, Modified = file.LastWriteTimeUtc.Ticks,
            Date = r.Info.Timestamp, DurationMs = (int)r.Info.LengthInMs,
            Playlist = r.GameData?.CurrentPlaylist,
        };
        var players = r.PlayerData?.ToList() ?? [];
        var me = players.FirstOrDefault(p => p.IsReplayOwner);
        if (me is null || r.Stats is null || r.TeamStats is null) return m;   // replay coupé ou trop court

        var s = r.Stats;
        m.Complete = true;
        m.Name = me.PlayerName;
        m.Level = me.Level;
        m.Placement = (int)r.TeamStats.Position;
        m.Players = (int)r.TeamStats.TotalPlayers;
        m.Kills = (int)s.Eliminations;
        m.TeamKills = (int?)me.TeamKills ?? m.Kills;
        m.Assists = (int)s.Assists;
        m.Accuracy = s.Accuracy;
        m.WeaponDamage = s.WeaponDamage;
        m.DamageToPlayers = s.DamageToPlayers;
        m.Revives = s.Revives;
        m.DamageTaken = s.DamageTaken;
        m.StructureDamage = s.DamageToStructures;
        m.MaterialsGathered = s.MaterialsGathered;
        m.MaterialsUsed = s.MaterialsUsed;
        m.DistanceKm = s.TotalTraveled / 100_000.0;

        // Les positions donnent l'écart entre l'horloge du serveur et celle du replay.
        var moves = (me.Locations ?? []).Where(l => l.ReplicatedMovement?.Location is not null && l.LastUpdateTime is not null).ToList();
        var offsets = moves.Where(l => l.ReplicatedWorldTimeSecondsDouble > 0)
            .Select(l => l.ReplicatedWorldTimeSecondsDouble!.Value - l.LastUpdateTime!.Value).Order().ToList();
        var offset = offsets.Count > 0 ? offsets[offsets.Count / 2] : 0;
        if (m.Placement != 1 && me.DeathTimeDouble > 0) m.DeathT = me.DeathTimeDouble - offset;

        // L'île d'attente d'avant le bus est loin hors de la carte : ses positions déformeraient le cadrage.
        // ponytail: bornes de l'île des saisons 43 et 44, à revoir si la carte s'agrandit.
        m.Path = Simplify(moves.OrderBy(l => l.LastUpdateTime).Select(l => l.ReplicatedMovement!.Value.Location!)
            .Where(p => p.X is > -150_000 and < 165_000 && p.Y is > -165_000 and < 165_000));
        m.Zones = (r.MapData?.SafeZones ?? [])
            .Where(z => z.NextCenter is not null && z.NextRadius > 0)
            .Select(z => new Zone(z.NextCenter!.X, z.NextCenter.Y, z.NextRadius)).ToList();
        reader.CreditCollapses();
        m.Skin = reader.MySkin;
        if (reader.Me is { } recorder)
        {
            var loot = reader.Events.Where(e => e.Opener != null && e.Class.Contains("Chest", StringComparison.OrdinalIgnoreCase)).ToList();
            var mine = loot.Where(e => e.Opener == recorder).ToList();
            m.ChestsOpened = mine.Count(e => !e.Destroyed);
            m.ChestsBroken = mine.Count(e => e.Destroyed);
            m.TeamChests = loot.Count(e => e.Opener != recorder && recorder.Team != null && e.Opener!.Team == recorder.Team);
            m.Chests = mine.Where(e => e.X != 0 || e.Y != 0).Select(e => new Spot(e.X, e.Y, e.Destroyed, e.Time - offset)).OrderBy(c => c.T).ToList();
        }

        m.Team = players.Where(p => p.TeamIndex == me.TeamIndex && p.Id != me.Id)
            .Select(p => new Mate(Name(p), p.Level, (int)(p.Kills ?? 0), p.IsBot)).ToList();

        var byId = players.Where(p => p.Id is not null).GroupBy(p => p.Id!.Value).ToDictionary(g => g.Key, g => g.First());
        foreach (var k in (r.KillFeed ?? []).OrderBy(k => k.ReplicatedWorldTimeSecondsDouble))
        {
            bool mine = k.FinisherOrDowner == me.Id && k.PlayerId != me.Id, onMe = k.PlayerId == me.Id;
            if (!mine && !onMe) continue;
            var other = byId.GetValueOrDefault((mine ? k.PlayerId : k.FinisherOrDowner) ?? -1);
            if (other?.Id == me.Id) other = null;
            var last = m.Events.LastOrDefault(e => e.Kind is "knocked" or "died" or "revived" or "rebooted");
            var kind = mine ? (k.IsDowned ? "knock" : "elim")
                : k.IsRevived ? (last?.Kind == "died" ? "rebooted" : "revived")
                : k.IsDowned ? "knocked" : "died";
            var (weapon, rarity) = kind is "revived" or "rebooted" ? (null, null) : Weapon(k.DeathTags);
            m.Events.Add(new Event((k.ReplicatedWorldTimeSecondsDouble ?? 0) - offset, kind,
                other is null ? null : Name(other), other?.IsBot ?? false, weapon, rarity,
                k.Distance > 0 ? k.Distance / 100 : null, k.DeathLocation?.X ?? 0, k.DeathLocation?.Y ?? 0));
        }
        return m;
    }

    static string Name(PlayerData p) => string.IsNullOrWhiteSpace(p.PlayerName) ? "Joueur anonyme" : p.PlayerName;

    // Un point tous les 10 m suffit pour dessiner le trajet.
    static float[] Simplify(IEnumerable<Unreal.Core.Models.FVector> points)
    {
        var path = new List<float>();
        double lx = double.NaN, ly = double.NaN;
        foreach (var p in points)
        {
            if (!double.IsNaN(lx) && (p.X - lx) * (p.X - lx) + (p.Y - ly) * (p.Y - ly) < 1000 * 1000) continue;
            path.Add((float)p.X); path.Add((float)p.Y);
            (lx, ly) = (p.X, p.Y);
        }
        return [.. path];
    }

    static readonly Dictionary<string, string> Items = new(StringComparer.OrdinalIgnoreCase)
    {
        ["harmlessthrift.slingshot"] = "Lance-pierre",
        ["DrumShotgun"] = "Fusil à pompe à tambour",
        ["pump_shotgun"] = "Fusil à pompe",
        ["DoubleBarrelShotgun"] = "Fusil à double canon",
        ["assault_rifle"] = "Fusil d'assaut",
        ["heavy_assault_rifle"] = "Fusil d'assaut lourd",
        ["InfantryRifle"] = "Fusil d'infanterie",
        ["TacticalSMG"] = "Mitraillette tactique",
        ["smg"] = "Mitraillette",
        ["pistol"] = "Pistolet",
        ["FlintKnockPistol"] = "Pistolet à silex",
        ["rocket_launcher"] = "Lance-roquettes",
    };

    static readonly Dictionary<string, string> Families = new(StringComparer.OrdinalIgnoreCase)
    {
        ["shotgun"] = "Fusil à pompe", ["rifle"] = "Fusil d'assaut", ["smg"] = "Mitraillette",
        ["pistol"] = "Pistolet", ["bow"] = "Arc", ["sniper"] = "Fusil de précision",
        ["rocket_launcher"] = "Lance-roquettes",
    };

    // Les tags qui suivent « Gameplay.Damage » décrivent la source des dégâts ; ceux d'avant, la victime.
    public static (string?, string?) Weapon(IEnumerable<string>? all)
    {
        var tags = (all ?? []).Where(t => t is not null).ToList();
        var dmg = tags.Skip(Math.Max(0, tags.FindIndex(t => t.StartsWith("Gameplay.Damage")))).ToList();
        var rarity = dmg.FirstOrDefault(t => t.StartsWith("Rarity."))?[7..];
        if (dmg.Contains("Gameplay.Damage.OutsideSafeZone")) return ("Tempête", null);
        if (dmg.Any(t => t.StartsWith("Weapon.Melee.BloomingPledge"))) return ("Arme de mêlée", rarity);
        if (dmg.Any(t => t is "Weapon.Melee" or "phoebe.weapon.melee")) return ("Pioche", null);
        var item = dmg.FirstOrDefault(t => t.StartsWith("phoebe.items."))?[13..];
        if (item is not null && Items.TryGetValue(item, out var name)) return (name, rarity);
        var family = dmg.FirstOrDefault(t => t.StartsWith("phoebe.weapon.ranged."))?[21..];
        if (family is not null) return (Families.GetValueOrDefault(family, family.Replace('_', ' ')), rarity);
        if (dmg.Contains("Gameplay.Damage.DBNOBleedOut")) return ("Hémorragie", null);
        return (null, null);
    }
}

public static class Library
{
    public record Step(int Done, int Total, Match? Last);

    public static readonly string ReplayDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FortniteGame", "Saved", "Demos");

    static readonly string CachePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FortniteStats", "history.json");

    // Replays dont la lecture ne finissait pas : ignorés jusqu'à la prochaine version du lecteur.
    static readonly string SkipPath = Path.Combine(Path.GetDirectoryName(CachePath)!, "ignored.json");
    static string SkipKey(FileInfo f) => $"{f.Name}|{f.Length}|{f.LastWriteTimeUtc.Ticks}|{ReplayParser.Version}";

    // Environ 1 s pour 24 Mo sur un PC récent : une très large marge pour un PC lent.
    static TimeSpan Timeout(FileInfo f) => TimeSpan.FromSeconds(60 + 2 * f.Length / 1_000_000.0);

    /// Charge l'historique, analyse les replays nouveaux ou modifiés, sauvegarde.
    /// Les parties restent dans l'historique même quand Fortnite efface le fichier.
    /// skipLive : pendant que le jeu tourne, un fichier modifié à l'instant est sans doute la partie en cours.
    /// Stuck : les replays abandonnés parce que leur lecture ne finissait pas.
    public static (List<Match> Matches, int Added, int Failed, int Read, List<string> Stuck) Refresh(IProgress<Step>? progress = null, bool skipLive = false)
    {
        var history = Load();
        var skip = LoadSkip();
        // Une partie lue par une version plus ancienne est relue tant que son fichier existe ; sinon elle est gardée telle quelle.
        var known = history.Values.Where(m => m.Version == ReplayParser.Version).Select(m => (m.File, m.Size, m.Modified)).ToHashSet();
        var files = Directory.Exists(ReplayDir) ? new DirectoryInfo(ReplayDir).GetFiles("*.replay") : [];
        var todo = files.Where(f => !known.Contains((f.Name, f.Length, f.LastWriteTimeUtc.Ticks)) && !skip.Contains(SkipKey(f))
            && !(skipLive && DateTime.UtcNow - f.LastWriteTimeUtc < TimeSpan.FromSeconds(90))).ToList();

        var parsed = new ConcurrentBag<Match>();
        var stuck = new ConcurrentBag<FileInfo>();
        int done = 0, failed = 0;
        progress?.Report(new(0, todo.Count, null));
        Parallel.ForEach(todo, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, f =>
        {
            Match? m = null;
            // Chaque replay sur son propre thread, avec un délai : un fichier qui fait boucler la bibliothèque ne bloque pas l'app.
            var limit = Timeout(f);
            var cancel = new CancellationTokenSource(limit);
            Thread? worker = null;
            var parse = Task.Factory.StartNew(() => { worker = Thread.CurrentThread; return ReplayParser.Parse(f, cancel.Token); },
                CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            try
            {
                if (parse.Wait(limit + TimeSpan.FromSeconds(10))) parsed.Add(m = parse.Result);
                else
                {
                    // ponytail: un thread qui ignore l'annulation tourne jusqu'à la fermeture de l'app, au ralenti.
                    stuck.Add(f);
                    if (worker is not null) worker.Priority = ThreadPriority.Lowest;
                }
            }
            catch (AggregateException e) when (e.InnerException is OperationCanceledException) { stuck.Add(f); }
            catch (Exception) { Interlocked.Increment(ref failed); }   // fichier en cours d'écriture : nouvel essai au prochain démarrage
            progress?.Report(new(Interlocked.Increment(ref done), todo.Count, m));
        });

        if (!stuck.IsEmpty)
        {
            skip.UnionWith(stuck.Select(SkipKey));
            Directory.CreateDirectory(Path.GetDirectoryName(SkipPath)!);
            System.IO.File.WriteAllText(SkipPath, JsonSerializer.Serialize(skip.Where(k => k.EndsWith($"|{ReplayParser.Version}"))));
        }

        // Avant qu'une nouvelle version du lecteur ne réécrive d'anciennes parties : une copie de l'historique, gardée.
        if (!parsed.IsEmpty && history.Values.Any(m => m.Version < ReplayParser.Version))
        {
            var backup = CachePath.Replace(".json", $"-avant-v{ReplayParser.Version}.json");
            if (System.IO.File.Exists(CachePath) && !System.IO.File.Exists(backup)) System.IO.File.Copy(CachePath, backup);
        }

        var added = 0;
        foreach (var m in parsed)
        {
            if (!history.TryGetValue(m.Date.Ticks, out var old)) added++;
            else if (old.Complete && !m.Complete) continue;   // une relecture ratée n'efface jamais une partie complète
            history[m.Date.Ticks] = m;      // clé = date de la partie : un fichier renommé n'est pas doublé
        }

        var list = history.Values.OrderByDescending(m => m.Date).ToList();
        if (parsed.Count > 0)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
            System.IO.File.WriteAllText(CachePath + ".tmp", JsonSerializer.Serialize(list));
            System.IO.File.Move(CachePath + ".tmp", CachePath, true);
        }
        return (list, added, failed, parsed.Count, stuck.Select(f => f.Name).Order().ToList());
    }

    static HashSet<string> LoadSkip()
    {
        try { return JsonSerializer.Deserialize<HashSet<string>>(System.IO.File.ReadAllText(SkipPath)) ?? []; }
        catch (Exception) { return []; }
    }

    static Dictionary<long, Match> Load()
    {
        if (!System.IO.File.Exists(CachePath)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<Match>>(System.IO.File.ReadAllText(CachePath))!
                .GroupBy(m => m.Date.Ticks).ToDictionary(g => g.Key, g => g.First());
        }
        catch (JsonException)
        {
            // Historique illisible : on le met de côté au lieu de l'écraser.
            System.IO.File.Move(CachePath, CachePath + ".corrompu", true);
            return [];
        }
    }
}
