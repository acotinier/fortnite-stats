// Comptage des coffres, d'après la méthode de fortnite-chest-counter (github.com/Jose-AE/fortnite-chest-counter, AGPL-3.0).
//
// Ce que le replay enregistre :
// - bAlreadySearched passe à vrai quand un coffre est ouvert, puis à faux quand le jeu le remplit à nouveau.
// - SearchingPawn n'est envoyé que lorsqu'il change : il désigne celui qui ouvre, ou qui casse un coffre fermé.
// - Casser un coffre fermé fait tomber son butin et compte donc aussi. Déterrer un coffre enfoui se présente pareil.
// - Un bâtiment qui s'effondre casse ses coffres sans désigner personne : on l'attribue au membre de l'escouade
//   qui donnait des coups de pioche juste avant.
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text.RegularExpressions;
using FortniteReplayReader.Models.Events;
using FortniteReplayReader.Models.NetFieldExports;
using Unreal.Core;
using Unreal.Core.Contracts;
using Unreal.Core.Models;
using Unreal.Core.Models.Enums;

namespace FortniteStats;

/// cancel : arrête une lecture trop longue, vérifié à chaque morceau du replay et à chaque paquet.
public partial class ChestReader(ParseMode mode, CancellationToken cancel = default) : FortniteReplayReader.ReplayReader(null!, mode)
{
    public class Player { public int? Team; public FVector? Pos; }
    public class Loot { public double Time; public string Class = "", Group = ""; public bool Destroyed, InView, NoPawn; public Player? Opener; public double X, Y; }
    class Chest { public bool Searched, Destroyed; public Player? Pawn; public Loot? Pending; }
    enum Kind { None, Container, Pickaxe, Backpack }

    public readonly List<Loot> Events = [];
    readonly Dictionary<uint, Player> players = [];          // par acteur PlayerState
    readonly Dictionary<string, Chest> chests = [];          // par ChestKey : un coffre rechargé sous un autre id n'est pas recompté
    readonly Dictionary<uint, string> channelKey = [];
    readonly Dictionary<uint, uint> channelToActor = [], pawnToState = [], channelOwner = [];
    readonly Dictionary<string, Kind> kinds = [];
    readonly HashSet<uint> freshChannels = [];
    readonly List<(double Time, uint Pawn)> swings = [];
    readonly List<(double Time, uint Pawn, bool Tiger)> sprites = [];
    readonly Dictionary<uint, string> skins = [];            // corps du personnage porté, par acteur PlayerState
    uint recorder;
    double time;
    int opensSinceData;

    public Player? Me => recorder != 0 && players.TryGetValue(recorder, out var p) ? p : null;

    /// Le corps du personnage de celui qui enregistre, ex. « CP_Athena_Body_F_CardboardCrew_Holiday ».
    public string? MySkin => skins.GetValueOrDefault(recorder);

    public override void ReadReplayData(FArchive archive, int fallbackChunkSize)
    {
        cancel.ThrowIfCancellationRequested();
        base.ReadReplayData(archive, fallbackChunkSize);
    }

    protected override void OnChannelOpened(uint channelIndex, NetworkGUID? actor)
    {
        cancel.ThrowIfCancellationRequested();
        // Un paquet corrompu peut faire rouvrir un canal sans fin : lever une exception fait sauter ce paquet.
        if (++opensSinceData > 100_000) { opensSinceData = 0; throw new InvalidDataException("paquet corrompu"); }
        if (actor != null) channelToActor[channelIndex] = actor.Value; else channelToActor.Remove(channelIndex);
        channelKey.Remove(channelIndex);
        channelOwner.Remove(channelIndex);
        freshChannels.Add(channelIndex);
        base.OnChannelOpened(channelIndex, actor);
    }

    protected override void OnExportRead(uint channelIndex, INetFieldExportGroup? exportGroup)
    {
        switch (exportGroup)
        {
            case GameState gs:
                time = gs.ReplicatedWorldTimeSecondsDouble ?? gs.ReplicatedWorldTimeSeconds ?? time;
                if (gs.RecorderPlayerState?.Value is > 0) recorder = gs.RecorderPlayerState.Value;
                break;
            case FortPlayerState s when channelToActor.TryGetValue(channelIndex, out var id):
                if (!players.TryGetValue(id, out var p)) players[id] = p = new Player();
                p.Team = s.TeamIndex ?? p.Team;
                break;
            case PlayerPawn pawn when channelToActor.TryGetValue(channelIndex, out var pawnId):
                if (pawn.PlayerState is > 0) pawnToState[pawnId] = pawn.PlayerState.Value;
                if (pawn.ReplicatedMovement is { } mv && PlayerOfPawn(pawnId) is { } owner) owner.Pos = mv.Location;
                break;
        }
        base.OnExportRead(channelIndex, exportGroup);
    }

    // Toute classe qui réplique bAlreadySearched ou SearchingPawn est un conteneur fouillable :
    // chaque variante de coffre est couverte sans lister les blueprints.
    public override bool ReceiveProperties(FBitArchive archive, NetFieldExportGroup group, uint channelIndex,
        [NotNullWhen(true)] out INetFieldExportGroup? exportGroup, bool enablePropertyChecksum = true, bool netDeltaUpdate = false)
    {
        cancel.ThrowIfCancellationRequested();
        opensSinceData = 0;
        if (!netDeltaUpdate && group.PathName.EndsWith(".FortPlayerStateAthena") && channelToActor.TryGetValue(channelIndex, out var wearerId))
            PeekSkin(archive, group, wearerId, enablePropertyChecksum);
        var kind = netDeltaUpdate || Channels[channelIndex] is null ? Kind.None : KindOf(group);
        if (kind == Kind.None)
            return base.ReceiveProperties(archive, group, channelIndex, out exportGroup, enablePropertyChecksum, netDeltaUpdate);

        exportGroup = null!;   // propriétés lues ici : rien à transmettre à la bibliothèque
        if (enablePropertyChecksum) archive.ReadBit();
        bool? searched = null, destroyed = null; uint? pawn = null, owner = null, sprite = null;
        var swung = false;
        while (true)
        {
            if (archive.IsError) return false;
            var handle = archive.ReadIntPacked();
            if (handle == 0) break;
            handle--;
            if (!group.IsValidIndex(handle)) return false;
            var export = group.NetFieldExports[handle];
            var numBits = (int)archive.ReadIntPacked();
            if (numBits == 0) continue;
            var left = archive.GetBitsLeft();
            switch (export?.Name)
            {
                case "bAlreadySearched": searched = archive.ReadBit(); break;
                case "bDestroyed": destroyed = archive.ReadBit(); break;
                case "SearchingPawn": pawn = archive.ReadIntPacked(); break;
                case "Owner": owner = archive.ReadIntPacked(); break;
                case "ExtractableItemDefinition": sprite = archive.ReadIntPacked(); break;
                case "BlendingOutPawnMontage": swung = true; break;   // envoyé à la fin de chaque coup de pioche
            }
            var used = left - archive.GetBitsLeft();
            if (numBits > used) archive.SkipBits(numBits - used);
        }
        switch (kind)
        {
            case Kind.Container: OnContainer(channelIndex, group.PathName, searched, destroyed, pawn); break;
            case Kind.Pickaxe:
                var fresh = freshChannels.Remove(channelIndex);   // la première mise à jour rejoue l'état, pas un nouveau coup
                if (owner is > 0) channelOwner[channelIndex] = owner.Value;
                if (swung && !fresh && channelOwner.TryGetValue(channelIndex, out var swinger)) swings.Add((time, swinger));
                break;
            case Kind.Backpack:
                freshChannels.Remove(channelIndex);
                if (owner is > 0) channelOwner[channelIndex] = owner.Value;
                if (sprite is > 0 && channelOwner.TryGetValue(channelIndex, out var wearer))
                    sprites.Add((time, wearer, PathOf(sprite.Value)?.Contains("WhiteTiger") == true));
                break;
        }
        return true;
    }

    // La bibliothèque ne lit pas les pièces du personnage : on les repère, puis on revient en arrière pour qu'elle lise le paquet.
    void PeekSkin(FBitArchive archive, NetFieldExportGroup group, uint actor, bool checksum)
    {
        archive.Mark();
        if (checksum) archive.ReadBit();
        while (!archive.IsError)
        {
            var handle = archive.ReadIntPacked();
            if (handle == 0 || !group.IsValidIndex(handle - 1)) break;
            var name = group.NetFieldExports[handle - 1]?.Name;
            var bits = (int)archive.ReadIntPacked();
            if (bits == 0) continue;
            if (bits < 0 || bits > archive.GetBitsLeft()) break;
            if (name == "SoftParts")
            {
                if (BodyOf(archive.ReadBytes(bits / 8).ToArray()) is { } body) skins[actor] = body;
                break;
            }
            archive.SkipBits(bits);
        }
        archive.Pop();
    }

    // Les chemins des pièces ne sont pas alignés sur les octets : on les cherche à chaque décalage de bits.
    // Les pièces « Placeholder » précèdent le chargement du vrai personnage.
    static string? BodyOf(byte[] raw)
    {
        string? body = null;
        var text = new char[Math.Max(0, raw.Length - 1)];
        for (var shift = 0; shift < 8; shift++)
        {
            for (var i = 0; i < text.Length; i++) text[i] = (char)(byte)((raw[i] >> shift) | (raw[i + 1] << (8 - shift)));
            foreach (System.Text.RegularExpressions.Match found in BodyPath().Matches(new string(text)))
                if (!found.Groups[1].Value.Contains("Placeholder")) body = found.Groups[1].Value;
        }
        return body;
    }

    [GeneratedRegex(@"/[A-Za-z0-9_/]+\.(CP_[A-Za-z0-9_]*Body[A-Za-z0-9_]*)")]
    private static partial Regex BodyPath();

    Kind KindOf(NetFieldExportGroup group)
    {
        var path = group.PathName;
        if (kinds.TryGetValue(path, out var kind)) return kind;
        kind = group.NetFieldExports.Any(e => e?.Name is "bAlreadySearched" or "SearchingPawn") ? Kind.Container
            : path.Contains("ExtractionBackpack") ? Kind.Backpack
            : path.Contains("Pickaxe") ? Kind.Pickaxe
            : Kind.None;
        return kinds[path] = kind;
    }

    // La liste des champs d'une classe arrive par morceaux : une réponse « pas un conteneur » peut devenir fausse.
    public override NetFieldExport? ReadNetFieldExport(FArchive archive)
    {
        var export = base.ReadNetFieldExport(archive);
        if (export?.Name is "bAlreadySearched" or "SearchingPawn") kinds.Clear();
        return export;
    }

    void OnContainer(uint channelIndex, string cls, bool? searched, bool? destroyed, uint? pawn)
    {
        var name = cls[(cls.LastIndexOf('.') + 1)..];
        var key = ChestKey(channelIndex, name);
        if (!chests.TryGetValue(key, out var chest)) chests[key] = chest = new Chest();
        var opened = freshChannels.Remove(channelIndex);
        Loot? made = null;
        // La première mise à jour porte l'état complet : sans pawn, l'ouvreur est inconnu.
        if (opened && pawn == null) chest.Pawn = null;
        // 0 = joueur hors de vue, donc « inconnu » et pas « personne ».
        if (pawn != null)
        {
            chest.Pawn = pawn > 0 ? PlayerOfPawn(pawn.Value) : null;
            if (chest.Pending != null && chest.Pawn != null) { chest.Pending.Opener = chest.Pawn; chest.Pending = null; }
        }
        if (searched == false) { chest.Searched = false; chest.Pending = null; }   // rempli à nouveau
        if (destroyed == false) chest.Destroyed = false;
        if (searched == true && !chest.Searched)
        {
            chest.Searched = true;
            made = new Loot { Time = time, Class = name, Opener = chest.Pawn };
        }
        if (destroyed == true && !chest.Destroyed)
        {
            chest.Destroyed = true;
            if (!chest.Searched && made == null) made = new Loot { Time = time, Class = name, Destroyed = true, Opener = pawn is > 0 ? chest.Pawn : null };
        }
        if (made == null) return;
        made.Group = GroupOf(key);
        made.NoPawn = pawn == null;
        made.InView = !opened;   // vu pendant l'action, et non découvert déjà fouillé
        var at = Channels[channelIndex]?.Actor?.Location ?? made.Opener?.Pos;
        (made.X, made.Y) = (at?.X ?? 0, at?.Y ?? 0);
        Events.Add(made);
        if (made.Opener == null && !made.Destroyed && made.InView) chest.Pending = made;
    }

    /// Effondrement : 3 coffres fermés ou plus cassés dans une même zone, à moins de 10 s d'intervalle, sans auteur.
    public void CreditCollapses()
    {
        if (Me is not { } me) return;
        var orphans = Events.Where(e => e.Destroyed && e.Opener == null && e.NoPawn && e.InView && e.Group != "").OrderBy(e => e.Time);
        foreach (var group in orphans.GroupBy(e => e.Group))
        {
            var run = new List<Loot>();
            foreach (var e in group.Append(null))
            {
                if (e != null && (run.Count == 0 || e.Time - run[^1].Time <= 10)) { run.Add(e); continue; }
                if (run.Count >= 3) { var who = CollapseCause(run[0].Time, me); foreach (var x in run) x.Opener = who; }
                run.Clear();
                if (e != null) run.Add(e);
            }
        }
    }

    // Le membre de l'escouade qui donnait des coups de pioche dans les 6 s avant ; à défaut, celui qui porte le Tigre blanc.
    // ponytail: les bâtiments n'enregistrent pas qui les frappe, un ennemi au Tigre blanc peut être compté pour l'escouade.
    Player? CollapseCause(double start, Player me)
    {
        bool Squad(Player p) => p == me || (me.Team != null && p.Team == me.Team);
        var tigers = sprites.Where(s => s.Time <= start).GroupBy(s => PlayerOfPawn(s.Pawn))
            .Where(g => g.Key != null && Squad(g.Key) && g.Last().Tiger).Select(g => g.Key!).ToList();
        var swingers = swings.Where(a => a.Time <= start && a.Time >= start - 6).Select(a => PlayerOfPawn(a.Pawn)).OfType<Player>().ToList();
        var squad = swingers.Where(Squad).ToList();
        if (squad.Count > 0) return squad.LastOrDefault(tigers.Contains) ?? squad[^1];
        if (swingers.Count > 0) return null;
        return tigers.Contains(me) ? me : tigers.Count == 1 ? tigers[0] : null;
    }

    // Le chemin d'un coffre de la carte finit par « _UAID_<id>_<zone>_<n> » ; la zone regroupe les coffres d'un même endroit.
    static string GroupOf(string key)
    {
        var parts = key.Split('_');
        var i = Array.IndexOf(parts, "UAID");
        return i >= 0 && parts.Length - i == 4 ? parts[i + 2] : "";
    }

    // Un coffre rechargé après un aller-retour change d'id : on le nomme par son chemin, ou par sa classe et sa position X/Y.
    string ChestKey(uint channelIndex, string name)
    {
        if (channelKey.TryGetValue(channelIndex, out var key)) return key;
        if (!channelToActor.TryGetValue(channelIndex, out var id)) return $"channel {channelIndex}";
        key = PathOf(id) ?? (Channels[channelIndex]?.Actor?.Location is { } at ? $"{name} @{Math.Round(at.X / 100)},{Math.Round(at.Y / 100)}" : $"actor {id}");
        return channelKey[channelIndex] = key;
    }

    // La bibliothèque garde les chemins d'acteurs privés : lecture par réflexion, null si une mise à jour les renomme.
    static readonly System.Reflection.FieldInfo? GuidCache = typeof(FortniteReplayReader.ReplayReader).BaseType?
        .GetField("_netGuidCache", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
    string? PathOf(uint id) => GuidCache?.GetValue(this) is { } cache
        && cache.GetType().GetProperty("NetGuidToPathName")?.GetValue(cache) is Dictionary<uint, string> paths
        && paths.TryGetValue(id, out var path) ? path : null;

    Player? PlayerOfPawn(uint pawnId) => pawnToState.TryGetValue(pawnId, out var s) && players.TryGetValue(s, out var p) ? p : null;

    // La mise en page du fil des éliminations change selon les versions ; les coffres n'en dépendent pas.
    public override PlayerElimination ParseElimination(FArchive archive, EventInfo info)
    {
        try { return base.ParseElimination(archive, info); }
        catch { return new PlayerElimination { Info = info }; }
    }
}
