using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace FortniteStats;

public record Figure(string Label, string Value, string Note = "", Brush? NoteBrush = null);
public record OverviewItem;
public record MatchItem(Match Match, string Day, string PlaceText, Brush PlaceBrush, string Mode, string Sub, double Opacity);
public record BarRow(string Name, string Value, GridLength Bar, GridLength Rest, Brush Brush, string? Tip = null);
public record Cell(string Text, Brush Back, Brush Fore);
public record TableRow(Match Match, string When, string Mode, Cell[] Cells, string Score, GridLength Bar, GridLength Rest, Brush BarBrush);
public record SessionRow(Match Match, string Name, GridLength Opened, GridLength Broken, GridLength Team, GridLength Rest, string Mine, string TeamText, string Tip);
public record Line(string Time, Brush Fill, Brush Stroke, string Action, string Who, string Tag, string Detail);

/// Réglages gardés d'un lancement à l'autre.
public class Settings
{
    public bool ChestMode { get; set; }
    public int ChestGoal { get; set; } = 50;   // objectif de coffres par jour

    static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FortniteStats", "settings.json");

    public static Settings Load()
    {
        try { return System.Text.Json.JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception) { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, System.Text.Json.JsonSerializer.Serialize(this));
        }
        catch (Exception) { }   // réglage perdu au pire, pas de quoi gêner l'app
    }
}

/// Mise en forme des valeurs, en français.
public static class Format
{
    public static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    public static string Clock(double seconds) => $"{(int)Math.Max(0, seconds) / 60}:{(int)Math.Max(0, seconds) % 60:00}";
    public static string N(double v) => v.ToString("N0", Fr);
    public static string D(double v, int decimals = 1) => v.ToString("N" + decimals, Fr);
    public static string Plural(int n, string one, string many) => $"{n} {(n > 1 ? many : one)}";
    public static string Cap(string s) => s.Length == 0 ? s : char.ToUpper(s[0], Fr) + s[1..];
    public static string Day(DateTime d) => Cap(d.ToString("dddd d MMMM", Fr));
    public static string Place(Match m) => m.Placement == 1 ? "Victoire royale" : $"{m.Placement}e sur {m.Players}";

    public static string Mode(string? playlist)
    {
        if (string.IsNullOrEmpty(playlist)) return "Mode inconnu";
        var p = playlist.Replace("Playlist_", "");
        var size = p.EndsWith("Solo") ? "Solo" : p.EndsWith("Duo") ? "Duo" : p.EndsWith("Trio") ? "Trio" : p.EndsWith("Squad") ? "Escouade" : p;
        return p.Contains("NoBuild") ? size + " zéro construction" : size;
    }

    static readonly Dictionary<string, string> Rarities = new()
    {
        ["Common"] = "commune", ["Uncommon"] = "inhabituelle", ["Rare"] = "rare", ["VeryRare"] = "épique",
        ["SuperRare"] = "légendaire", ["Legendary"] = "légendaire", ["Mythic"] = "mythique",
    };
    public static string? Weapon(Event e) => e.Weapon is null ? null
        : e.Rarity is not null && Rarities.TryGetValue(e.Rarity, out var r) ? $"{e.Weapon} ({r})" : e.Weapon;
}

public partial class MainWindow : Window
{
    Brush Res(string key) => (Brush)FindResource(key);
    List<Match> _matches = [];
    List<Match> _complete = [];
    List<MatchItem> _items = [];
    Dictionary<Match, (double[] Notes, double Score)> _rates = [];
    readonly Settings _settings = Settings.Load();
    bool Chests => _settings.ChestMode;

    // Chance d'obtenir le jeton de la boutique, reprise de fortnite-chest-counter : 1 sur 137 500 par coffre.
    const double TokenOdds = 137_500;

    public MainWindow()
    {
        InitializeComponent();
        ChestSwitch.IsChecked = Chests;
        Form.MatchClicked += Open;
        SourceInitialized += (_, _) => DarkTitleBar();
        Loaded += async (_, _) => await Start();
    }

    async Task Start()
    {
        _ = MapView.EnsureIsland().ContinueWith(_ => Dispatcher.Invoke(() => { Map.InvalidateVisual(); ChestMap.InvalidateVisual(); }));
        Status.Text = "Lecture de l'historique…";
        try
        {
            var progress = new Progress<Library.Step>(ShowProgress);
            var (matches, added, failed) = await Task.Run(() => Library.Refresh(progress));
            if (Environment.GetCommandLineArgs().Contains("--anonymize")) Anonymize(matches);
            _matches = matches;
            Populate();
            Status.Text = matches.Count == 0
                ? $"Aucun replay dans {Library.ReplayDir}. Active l'enregistrement des replays dans les réglages de Fortnite, joue une partie, puis relance l'app."
                : $"{Format.Plural(matches.Count, "partie enregistrée", "parties enregistrées")}, {Format.Plural(added, "nouvelle", "nouvelles")}."
                  + (failed > 0 ? $" {Format.Plural(failed, "replay illisible", "replays illisibles")} pour l'instant, nouvel essai au prochain lancement." : "");
        }
        catch (Exception e)
        {
            Status.Text = "Lecture impossible : " + e.Message;
        }
        HideLoading();
        await Screenshot();
    }

    void ShowProgress(Library.Step s)
    {
        if (s.Total == 0) return;
        Loading.Visibility = Visibility.Visible;
        LoadingTitle.Text = s.Total == 1 ? "Lecture du nouveau replay" : $"Lecture de {s.Total} nouveaux replays";
        LoadingBar.Maximum = s.Total;
        LoadingBar.Value = s.Done;
        LoadingCount.Text = $"{s.Done} sur {s.Total}";
        if (s.Last is { } m)
            LoadingMatch.Text = m.Complete ? $"{Format.Day(m.Date)} à {m.Date:HH:mm}, {Format.Mode(m.Playlist)}, {Format.Place(m).ToLower(Format.Fr)}"
                : $"{Format.Day(m.Date)} à {m.Date:HH:mm}, replay incomplet";
    }

    // Un seul mouvement dans l'app : l'écran de chargement s'efface quand tout est prêt.
    void HideLoading()
    {
        if (Loading.Visibility != Visibility.Visible) return;
        if (!SystemParameters.ClientAreaAnimation) { Loading.Visibility = Visibility.Collapsed; return; }
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(350)) { BeginTime = TimeSpan.FromMilliseconds(250) };
        fade.Completed += (_, _) => Loading.Visibility = Visibility.Collapsed;
        Loading.BeginAnimation(OpacityProperty, fade);
    }

    void OnChestMode(object sender, RoutedEventArgs e)
    {
        _settings.ChestMode = ChestSwitch.IsChecked == true;
        _settings.Save();
        Populate();
    }

    /// Remplit la liste et la vue courante ; rappelé quand on change de mode, en gardant la partie ouverte.
    void Populate()
    {
        var selected = (Nav.SelectedItem as MatchItem)?.Match;
        _complete = _matches.Where(m => m.Complete).ToList();
        _rates = Perf.Rate(_complete, Chests);
        if (_complete.FirstOrDefault() is { Name: not null } latest)
        {
            PlayerName.Text = latest.Name;
            PlayerLevel.Text = latest.Level is int l ? $"Niveau {l}" : "";
        }
        var total = _complete.Sum(m => m.MyChests);
        ChestSwitchSub.Text = Chests ? $"{Format.N(total)} coffres au compteur" : "Désactivé";

        // En mode coffres, chaque jour affiche son total et chaque partie son nombre de coffres.
        var dayChests = _complete.GroupBy(m => m.Date.Date).ToDictionary(g => g.Key, g => g.Sum(m => m.MyChests));
        _items = _matches.Select(m => new MatchItem(m,
            Day: Format.Day(m.Date) + (Chests && dayChests.TryGetValue(m.Date.Date, out var c) ? $"  ·  {Format.Plural(c, "coffre", "coffres")}" : ""),
            PlaceText: m.Placement is int p ? $"#{p}" : "—",
            PlaceBrush: m.Placement == 1 ? Res("Gold") : m.Placement <= 10 ? Res("Fg") : Res("Muted"),
            Mode: Format.Mode(m.Playlist),
            Sub: !m.Complete ? $"{m.Date:HH:mm}  ·  replay incomplet"
                : Chests ? $"{m.Date:HH:mm}  ·  {Format.Plural(m.MyChests, "coffre", "coffres")}"
                : $"{m.Date:HH:mm}  ·  {Format.Plural(m.Kills, "élim", "élims")}  ·  {Format.N(m.DamageToPlayers)} dégâts",
            Opacity: m.Complete ? 1 : 0.55)).ToList();
        var view = new ListCollectionView(new List<object> { new OverviewItem() }.Concat(_items).ToList());
        view.GroupDescriptions.Add(new PropertyGroupDescription(null, new DayGroup()));
        Nav.ItemsSource = view;

        ShowOverview(_complete);
        if (selected is not null && _items.FirstOrDefault(i => i.Match == selected) is { } again) Nav.SelectedItem = again;
        else Nav.SelectedIndex = 0;
    }

    /// Écart à ta moyenne, en vert quand c'est mieux, en rose quand c'est moins bien.
    (string, Brush) Versus(double v, double avg, Func<double, string> fmt, bool lowerIsBetter = false)
    {
        var diff = v - avg;
        if (Math.Abs(diff) <= Math.Max(Math.Abs(avg) * 0.05, 1e-9)) return ("dans ta moyenne", Res("Faint"));
        var better = diff > 0 ^ lowerIsBetter;
        return ($"{(diff > 0 ? "+" : "−")}{fmt(Math.Abs(diff))} vs ta moyenne", better ? Res("Loot") : Res("Hurt"));
    }

    Figure Fig(string label, string value, double v, double avg, Func<double, string> fmt, bool lowerIsBetter = false)
    {
        var (note, brush) = Versus(v, avg, fmt, lowerIsBetter);
        return new(label, value, note, brush);
    }

    // Tendance : moyenne des 10 dernières parties comparée à tout l'historique.
    Figure Trend(List<Match> all, string label, Func<Match, double> f, Func<double, string> fmt, bool lowerIsBetter = false)
    {
        var avg = all.Count > 0 ? all.Average(f) : 0;
        if (all.Count < 15) return new(label, fmt(avg));
        var recent = all.Take(10).Average(f);
        var (note, brush) = Versus(recent, avg, fmt, lowerIsBetter);
        return new(label, fmt(avg), note == "dans ta moyenne" ? "stable récemment" : (recent > avg ? "▲ " : "▼ ") + fmt(recent) + " récemment", brush);
    }

    void ShowOverview(List<Match> all)
    {
        ChestHero.Visibility = Chests ? Visibility.Visible : Visibility.Collapsed;
        if (Chests) ShowChestCounter(all);

        var shown = Math.Min(all.Count, FormChart.MaxMatches);
        FormCaption.Text = all.Count == 0 ? "Aucune partie complète pour l'instant."
            : (Chests ? "La courbe compte tes coffres" : "La courbe suit ta note sur 100, qui mélange place, éliminations, assistances, dégâts et coffres")
              + $", sur {(shown < all.Count ? $"tes {shown} dernières parties" : $"tes {all.Count} parties")}. Survole un point pour ses chiffres, clique pour ouvrir la partie.";
        Form.Set(all, Chests);
        LegendDot.Fill = Chests ? Res("Loot") : Res("Fg");
        LegendDotText.Text = Chests ? "Coffres d'une partie" : "Note d'une partie";
        ShowRecent(all);

        var deaths = all.Count(m => m.Placement != 1);
        var wins = all.Count(m => m.Placement == 1);
        Results.ItemsSource = new Figure[]
        {
            new("parties", $"{all.Count}"),
            new("victoires", $"{wins}", all.Count > 0 ? $"{(double)wins / all.Count:P0} des parties" : ""),
            new("top 10", $"{all.Count(m => m.Placement <= 10)}", all.Count > 0 ? $"{(double)all.Count(m => m.Placement <= 10) / all.Count:P0} des parties" : ""),
            Trend(all, "place moyenne", m => m.Placement!.Value, v => Format.D(v), lowerIsBetter: true),
        };
        Combat.ItemsSource = new Figure[]
        {
            new("éliminations", Format.N(all.Sum(m => m.Kills))),
            Trend(all, "élims par partie", m => m.Kills, v => Format.D(v)),
            new("élims par mort", Format.D(all.Sum(m => m.Kills) / (double)Math.Max(1, deaths), 2)),
            Trend(all, "assists par partie", m => m.Assists, v => Format.D(v)),
            Trend(all, "dégâts par partie", m => m.DamageToPlayers, Format.N),
            Trend(all, "précision", m => m.Accuracy, v => v.ToString("P0", Format.Fr)),
        };
        Loot.ItemsSource = new Figure[]
        {
            new("coffres", Format.N(all.Sum(m => m.MyChests))),
            Trend(all, "coffres par partie", m => m.MyChests, v => Format.D(v)),
            new("km parcourus", Format.N(all.Sum(m => m.DistanceKm))),
            Trend(all, "km par partie", m => m.DistanceKm, v => Format.D(v)),
        };
        TrendNote.Text = all.Count >= 15 ? "Les flèches comparent tes 10 dernières parties à l'ensemble de ton historique." : "";

        // Pour chaque adversaire d'une partie, l'arme du premier coup qui l'a fait tomber.
        var downs = all.SelectMany(m => m.Events.Where(e => e.Kind is "knock" or "elim" && e.Weapon is not null)
                .GroupBy(e => e.Other ?? "").SelectMany(g => g.Key is "" or "Joueur anonyme" ? g : g.Take(1)))
            .GroupBy(e => e.Weapon!).Select(g => (Name: g.Key, Count: g.Count())).OrderByDescending(g => g.Count).Take(8).ToList();
        Weapons.ItemsSource = Bars(downs.Select(d => (d.Name, (double)d.Count, $"{d.Count}", (string?)null)), Res("Storm"));

        var records = new List<Figure>();
        void Record(string label, Match? m, string value) { if (m is not null) records.Add(new(label, $"{value}, {m.Date.ToString("d MMM", Format.Fr)}")); }
        var best = all.MaxBy(m => _rates[m].Score);
        if (best is not null) Record("Meilleure note", best, $"{_rates[best].Score:0}/100");
        var kills = all.MaxBy(m => m.Kills);
        Record("Plus d'éliminations", kills, $"{kills?.Kills}");
        var damage = all.MaxBy(m => m.DamageToPlayers);
        Record("Plus de dégâts", damage, Format.N(damage?.DamageToPlayers ?? 0));
        var assists = all.MaxBy(m => m.Assists);
        if (assists?.Assists > 0) Record("Plus d'assistances", assists, $"{assists.Assists}");
        var shot = all.SelectMany(m => m.Events.Where(e => e.Kind is "knock" or "elim" && e.Meters is not null).Select(e => (m, e))).MaxBy(x => x.e.Meters);
        if (shot.m is not null) Record("Plus long tir", shot.m, $"{shot.e.Meters:0} m");
        var chests = all.MaxBy(m => m.MyChests);
        Record("Plus de coffres", chests, $"{chests?.MyChests}");
        var aim = all.Where(m => m.Kills > 0).MaxBy(m => m.Accuracy);
        Record("Meilleure précision", aim, aim?.Accuracy.ToString("P0", Format.Fr) ?? "");
        Records.ItemsSource = records;

        Modes.ItemsSource = all.GroupBy(m => Format.Mode(m.Playlist)).OrderByDescending(g => g.Count())
            .Select(g => new Figure(g.Key, $"{Format.Plural(g.Count(), "partie", "parties")}  ·  {Format.Plural(g.Count(m => m.Placement == 1), "victoire", "victoires")}  ·  "
                + (Chests ? $"{Format.D(g.Average(m => m.MyChests))} coffres/partie" : $"place moy. {Format.D(g.Average(m => m.Placement!.Value))}")))
            .ToList();
    }

    void ShowChestCounter(List<Match> all)
    {
        int mine = all.Sum(m => m.MyChests), team = all.Sum(m => m.TeamChests);
        var withTeam = all.Count(m => m.Team.Count > 0);
        ChestCaption.Text = "Tous les coffres que tu as ouverts, ou cassés sans les ouvrir, sur l'ensemble de ton historique. "
            + "Les coffres de tes coéquipiers ne comptent que s'ils étaient près de toi : le replay ne voit que ce qui t'entoure.";
        ChestTotal.Text = Format.N(mine);
        ChestTotalSub.Text = $"{Format.N(all.Sum(m => m.ChestsOpened))} ouverts, {Format.N(all.Sum(m => m.ChestsBroken))} cassés, en {Format.Plural(all.Count, "partie", "parties")}";

        double Chance(int n) => 1 - Math.Pow(1 - 1 / TokenOdds, n);
        ChestFigures.ItemsSource = new Figure[]
        {
            Trend(all, "coffres par partie", m => m.MyChests, v => Format.D(v)),
            new("avec ton équipe", Format.N(mine + team), withTeam > 0 ? $"{Format.N(team)} par tes coéquipiers" : "aucune partie en équipe"),
            new("chance du jeton", Chance(mine).ToString("P2", Format.Fr), $"{Chance(mine + team):P2} avec l'équipe · 1 sur 137 500 par coffre"),
        };
        ShowSession(all);

        // Carte de toutes les fouilles. Sans île calée pour la saison, les coffres s'affichent sur le quadrillage.
        var onIsland = all.Where(m => m.Build?.StartsWith("++Fortnite+Release-43.") == true).ToList();
        var mapped = onIsland.Count > 0 ? onIsland : all;
        ChestMap.ShowSpots(mapped.SelectMany(m => m.Chests).ToList(), onIsland.Count > 0);
        ChestMapCaption.Text = $"Chaque point est un coffre, sur {Format.Plural(mapped.Count, "partie", "parties")}"
            + (onIsland.Count > 0 && onIsland.Count < all.Count ? " jouées sur l'île actuelle" : "") + ". Plus c'est lumineux, plus tu y reviens.";

        var days = all.GroupBy(m => m.Date.Date).OrderByDescending(g => g.Key).Take(10).ToList();
        // Les jours où l'objectif est atteint ressortent en clair.
        var dayMax = days.Count > 0 ? Math.Max(1, days.Max(g => g.Sum(m => m.MyChests))) : 1;
        ChestDays.ItemsSource = days.Select(g =>
        {
            var n = g.Sum(m => m.MyChests);
            return new BarRow(Format.Day(g.Key), $"{n}  ·  {Format.D(g.Average(m => m.MyChests))}/partie",
                new GridLength(n, GridUnitType.Star), new GridLength(dayMax - n + 0.001, GridUnitType.Star),
                n >= _settings.ChestGoal ? Res("Loot") : Res("LootDark"),
                $"{Format.Plural(g.Count(), "partie", "parties")}, {g.Sum(m => m.ChestsOpened)} ouverts, {g.Sum(m => m.ChestsBroken)} cassés, {g.Sum(m => m.TeamChests)} par l'équipe");
        }).ToList();
        DaysCaption.Text = $"Tes coffres jour par jour, et la moyenne par partie. En clair, les jours où tu as atteint ton objectif de {_settings.ChestGoal}.";

        var records = new List<Figure>();
        var top = all.MaxBy(m => m.MyChests);
        if (top is not null) records.Add(new("Plus de coffres en une partie", $"{top.MyChests}, {top.Date.ToString("d MMM", Format.Fr)}"));
        var bestDay = all.GroupBy(m => m.Date.Date).MaxBy(g => g.Sum(m => m.MyChests));
        if (bestDay is not null) records.Add(new("Meilleure journée", $"{bestDay.Sum(m => m.MyChests)}, {bestDay.Key.ToString("d MMM", Format.Fr)}"));
        var pace = all.Where(m => m.MyChests > 0 && (m.DeathT ?? m.DurationMs / 1000.0) > 120).MaxBy(m => m.MyChests / (m.DeathT ?? m.DurationMs / 1000.0));
        if (pace is not null) records.Add(new("Meilleur rythme", $"{Format.D(pace.MyChests / ((pace.DeathT ?? pace.DurationMs / 1000.0) / 60))} par minute, {pace.Date.ToString("d MMM", Format.Fr)}"));
        var firsts = all.Where(m => m.Chests.Count > 0 && m.Chests[0].T > 0).Select(m => m.Chests[0].T).ToList();
        if (firsts.Count > 0) records.Add(new("Premier coffre, en moyenne", $"à {Format.Clock(firsts.Average())}"));
        var streak = 0; var run = 0;
        foreach (var m in all.AsEnumerable().Reverse()) { run = m.MyChests >= 10 ? run + 1 : 0; streak = Math.Max(streak, run); }
        records.Add(new("Parties d'affilée à 10 coffres ou plus", $"{streak}"));
        ChestRecords.ItemsSource = records;
    }

    /// Session : les parties du dernier jour joué, vers l'objectif du jour.
    void ShowSession(List<Match> all)
    {
        var goal = _settings.ChestGoal;
        GoalText.Text = $"Objectif : {goal} coffres par jour";
        var lastDay = all.FirstOrDefault()?.Date.Date;
        var session = all.Where(m => m.Date.Date == lastDay).OrderBy(m => m.Date).ToList();
        var count = session.Sum(m => m.MyChests);
        var isToday = lastDay == DateTime.Today;
        SessionTitle.Text = isToday || lastDay is null ? "Ta session du jour" : $"Ta dernière session, {Format.Day(lastDay.Value).ToLower(Format.Fr)}";
        SessionCaption.Text = "Le compteur repart de zéro chaque jour. Règle ton objectif sous l'anneau et suis-le partie après partie.";
        SessionCount.Text = $"{count}";
        SessionGoalText.Text = count >= goal ? "objectif atteint !" : $"sur {goal}, encore {goal - count}";
        GoalRing.Value = (double)count / goal;

        var max = session.Count > 0 ? Math.Max(1, session.Max(m => m.MyChests + m.TeamChests)) : 1;
        SessionMatches.ItemsSource = session.Select((m, i) => new SessionRow(m, $"Partie {i + 1}  ·  {m.Date:HH:mm}",
            new GridLength(m.ChestsOpened, GridUnitType.Star), new GridLength(m.ChestsBroken, GridUnitType.Star),
            new GridLength(m.TeamChests, GridUnitType.Star), new GridLength(max - m.MyChests - m.TeamChests + 0.001, GridUnitType.Star),
            $"{m.MyChests}", m.Team.Count > 0 ? $" + {m.TeamChests} équipe" : "",
            $"{Format.Mode(m.Playlist)}, {Format.Place(m).ToLower(Format.Fr)}\n{m.ChestsOpened} ouverts, {m.ChestsBroken} cassés"
                + (m.Team.Count > 0 ? $", {m.TeamChests} par l'équipe" : "") + "\nClique pour ouvrir la partie.")).ToList();
        SessionEmpty.Text = session.Count == 0 ? "Aucune partie pour l'instant." : "";

        var avg = all.Count > 0 ? all.Average(m => m.MyChests) : 0;
        var minutes = session.Sum(m => (m.DeathT ?? m.DurationMs / 1000.0) / 60);
        var last = session.LastOrDefault();
        var days = all.GroupBy(m => m.Date.Date).ToList();
        string D1(double v) => Format.D(v);
        SessionFigures.ItemsSource = new Figure[]
        {
            session.Count == 0 ? new("par partie, cette session", "—") : Fig("par partie, cette session", D1(session.Average(m => m.MyChests)), session.Average(m => m.MyChests), avg, D1),
            new("coffres par minute en jeu", minutes > 1 ? D1(count / minutes) : "—", "sur la session"),
            last is null ? new("dernière partie", "—") : Fig("dernière partie", $"{last.MyChests}", last.MyChests, avg, D1),
            new("jours à l'objectif", $"{days.Count(g => g.Sum(m => m.MyChests) >= goal)}", $"sur {Format.Plural(days.Count, "jour joué", "jours joués")}"),
        };
    }

    void OnGoalDown(object sender, RoutedEventArgs e) => SetGoal(_settings.ChestGoal - 5);
    void OnGoalUp(object sender, RoutedEventArgs e) => SetGoal(_settings.ChestGoal + 5);
    void SetGoal(int goal)
    {
        _settings.ChestGoal = Math.Clamp(goal, 5, 500);
        _settings.Save();
        ShowChestCounter(_complete);
    }

    void OnSessionClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SessionRow row) Open(row.Match);
    }

    void OnRecentClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TableRow row) Open(row.Match);
    }

    /// Tableau des dernières parties : chaque chiffre coloré par rapport à tes autres parties, du violet sombre au lilas clair.
    void ShowRecent(List<Match> all)
    {
        const int Count = 12;
        Brush night = Res("Night"), fg = Res("Fg"), gold = Res("Gold");
        Recent.ItemsSource = all.Take(Count).Select(m =>
        {
            var (notes, score) = _rates[m];
            Cell C(int i, string text) => i == 0 && m.Placement == 1 ? new(text, gold, night)
                : new(text, FormChart.Ramp(notes[i]), notes[i] > 0.55 ? night : fg);
            return new TableRow(m,
                Format.Cap(m.Date.ToString("ddd d", Format.Fr)) + $"  ·  {m.Date:HH:mm}",
                Format.Mode(m.Playlist),
                [C(0, $"#{m.Placement}"), C(1, $"{m.Kills}"), C(2, $"{m.Assists}"), C(3, Format.N(m.DamageToPlayers)), C(4, $"{m.MyChests}")],
                $"{score:0}", new GridLength(score + 0.001, GridUnitType.Star), new GridLength(100 - score + 0.001, GridUnitType.Star),
                Chests ? Res("Loot") : Res("Storm"));
        }).ToList();
        ChestsHeader.Foreground = Chests ? Res("Loot") : Res("Muted");
        ChestsHeader.FontWeight = Chests ? FontWeights.SemiBold : FontWeights.Normal;
        RecentHint.Text = all.Count == 0 ? ""
            : $"Tes {Math.Min(Count, all.Count)} dernières parties. Chaque chiffre est coloré par rapport à toutes tes parties : plus la case est claire, mieux c'est. Les victoires sont en or."
              + (Chests ? " En mode coffres, la note donne plus de poids aux coffres." : "") + " Clique sur une ligne pour ouvrir la partie.";
    }

    List<BarRow> Bars(IEnumerable<(string Name, double V, string Text, string? Tip)> rows, Brush brush)
    {
        var list = rows.ToList();
        var max = list.Count > 0 ? Math.Max(1, list.Max(r => r.V)) : 1;
        return list.Select(r => new BarRow(r.Name, r.Text, new GridLength(r.V, GridUnitType.Star),
            new GridLength(max - r.V + 0.001, GridUnitType.Star), brush, r.Tip)).ToList();
    }

    void OnNavigate(object sender, SelectionChangedEventArgs e)
    {
        Scroll.ScrollToTop();
        var match = (Nav.SelectedItem as MatchItem)?.Match;
        Overview.Visibility = match is null ? Visibility.Visible : Visibility.Collapsed;
        Detail.Visibility = match is null ? Visibility.Collapsed : Visibility.Visible;
        if (match is not null) ShowMatch(match);
    }

    void Open(Match m) => Nav.SelectedItem = _items.First(i => i.Match == m);

    void ShowMatch(Match m)
    {
        var win = m.Placement == 1;
        BigPlace.Text = m.Placement is int p ? $"#{p}" : "";
        BigPlace.Visibility = m.Complete ? Visibility.Visible : Visibility.Collapsed;
        BigPlace.Foreground = Outcome.Foreground = win ? Res("Gold") : Res("Fg");
        Outcome.Text = m.Complete ? (win ? "Victoire royale" : $"sur {m.Players} joueurs") : "Replay incomplet";
        ModeText.Text = Format.Mode(m.Playlist);
        When.Text = $"{Format.Day(m.Date)} à {m.Date:HH:mm}, replay de {Format.Clock(m.DurationMs / 1000.0)}";
        Incomplete.Visibility = m.Complete ? Visibility.Collapsed : Visibility.Visible;
        MatchBody.Visibility = m.Complete ? Visibility.Visible : Visibility.Collapsed;
        ScoreText.Text = "";
        if (!m.Complete) return;

        var score = _rates[m].Score;
        var beaten = _complete.Count > 1 ? _complete.Count(o => o != m && _rates[o].Score < score) / (double)(_complete.Count - 1) : 0;
        ScoreText.Text = $"Note {score:0}/100" + (_complete.Count > 1 ? $", mieux que {beaten:P0} de tes parties" : "");
        ScoreText.Foreground = beaten >= 0.5 ? Res("Loot") : Res("Muted");

        var all = _complete;
        double Avg(Func<Match, double> f) => all.Average(f);
        string D1(double v) => Format.D(v);
        Map.ChestFocus = Chests;
        Map.Match = m;
        FightLegend.Visibility = Chests ? Visibility.Collapsed : Visibility.Visible;
        MapHint.Text = Chests ? "Les numéros suivent l'ordre de fouille. Plein : coffre ouvert. Creux : coffre cassé. Survole un coffre pour l'heure."
            : "Plein : élimination ou coffre ouvert. Creux : mise à terre ou coffre cassé. Survole un repère pour le détail.";

        var alive = m.DeathT ?? m.DurationMs / 1000.0;
        var chestFigures = new[]
        {
            Fig("coffres", $"{m.MyChests}", m.MyChests, Avg(o => o.MyChests), D1),
            Fig("ouverts", $"{m.ChestsOpened}", m.ChestsOpened, Avg(o => o.ChestsOpened), D1),
            Fig("cassés", $"{m.ChestsBroken}", m.ChestsBroken, Avg(o => o.ChestsBroken), D1),
            m.Team.Count == 0 ? new Figure("par l'équipe", "—", "en solo") : Fig("par l'équipe", $"{m.TeamChests}", m.TeamChests, all.Where(o => o.Team.Count > 0).Average(o => o.TeamChests), D1),
        };
        var fightFigures = new[]
        {
            Fig("éliminations", $"{m.Kills}", m.Kills, Avg(o => o.Kills), D1),
            Fig("dégâts aux joueurs", Format.N(m.DamageToPlayers), m.DamageToPlayers, Avg(o => o.DamageToPlayers), Format.N),
            Fig("assistances", $"{m.Assists}", m.Assists, Avg(o => o.Assists), D1),
            Fig("précision", m.Accuracy.ToString("P1", Format.Fr), m.Accuracy * 100, Avg(o => o.Accuracy) * 100, v => $"{Format.D(v)} pts"),
        };
        KeyFigures.ItemsSource = Chests ? chestFigures : fightFigures;
        var rows = new List<Figure>();
        if (Chests)
        {
            rows.Add(new("Premier coffre", m.Chests.FirstOrDefault(c => c.T > 0) is { } first ? $"à {Format.Clock(first.T)}" : "—"));
            rows.Add(new("Rythme", alive > 60 ? $"{Format.D(m.MyChests / (alive / 60))} coffre par minute" : "—"));
            rows.Add(new("Éliminations, assistances", $"{m.Kills}, {m.Assists}"));
            rows.Add(new("Dégâts aux joueurs", Format.N(m.DamageToPlayers)));
        }
        else
        {
            rows.Add(new("Coffres ouverts, cassés", $"{m.ChestsOpened}, {m.ChestsBroken}"));
            rows.Add(new("Coffres de tes coéquipiers", m.Team.Count == 0 ? "—" : $"{m.TeamChests}"));
        }
        rows.AddRange(
        [
            new("Dégâts subis", Format.N(m.DamageTaken)),
            new("Dégâts des armes", Format.N(m.WeaponDamage)),
            new("Dégâts aux structures", Format.N(m.StructureDamage)),
            new("Réanimations", $"{m.Revives}"),
            new("Distance parcourue", $"{m.DistanceKm.ToString("0.0", Format.Fr)} km"),
            new("Temps en jeu", m.DeathT is double d ? Format.Clock(d) : "jusqu'au bout"),
        ]);
        MoreStats.ItemsSource = rows;

        // En mode coffres, le déroulé mêle les fouilles aux combats.
        var lines = m.Events.Select(e => (e.T, Line: Describe(e))).ToList();
        if (Chests)
            lines.AddRange(m.Chests.Select((c, i) => (c.T, new Line(c.T > 0 ? Format.Clock(c.T) : "", c.Broken ? Res("Night") : Res("Loot"), Res("Loot"),
                c.Broken ? "Casse le coffre" : "Ouvre le coffre", $"n° {i + 1}", "", ""))));
        TimelineTitle.Text = Chests ? "Déroulé : fouilles et combats" : "Déroulé des combats";
        Timeline.ItemsSource = lines.Count > 0 ? lines.OrderBy(l => l.T).Select(l => l.Line).ToList()
            : [new Line("", Brushes.Transparent, Brushes.Transparent, "Aucun combat enregistré pour toi dans cette partie.", "", "", "")];

        TeamTitle.Text = m.Team.Count == 0 ? "En solo" : $"Équipe, {Format.Plural(m.TeamKills, "élimination", "éliminations")}";
        Team.ItemsSource = new[] { new Mate((m.Name ?? "Toi") + " (toi)", m.Level, m.Kills, false) }.Concat(m.Team)
            .Select(t => new Figure(t.Name + (t.Bot ? " (bot)" : t.Level is int l ? $", niveau {l}" : ""), Format.Plural(t.Kills, "élim", "élims")))
            .ToList();
    }

    Line Describe(Event e)
    {
        Brush gold = Res("Gold"), hurt = Res("Hurt"), night = Res("Night"), storm = Res("Storm");
        var (fill, stroke, action) = e.Kind switch
        {
            "knock" => (night, gold, "Met à terre"),
            "elim" => (gold, gold, "Élimine"),
            "knocked" => (night, hurt, e.Other is null ? "Mis à terre" : "Mis à terre par"),
            "died" => (hurt, hurt, e.Other is null ? "Éliminé" : "Éliminé par"),
            "rebooted" => (storm, storm, "De retour grâce au fourgon de relance"),
            _ => (storm, storm, "Réanimé"),
        };
        var detail = string.Join(", ", new[] { Format.Weapon(e), e.Meters is double d ? $"à {d:0} m" : null }.OfType<string>());
        return new Line(Format.Clock(e.T), fill, stroke, action, e.Other ?? "", e.OtherBot ? "bot" : "", detail);
    }

    // Pour les captures publiques : aucun vrai pseudo à l'écran.
    static void Anonymize(List<Match> matches)
    {
        var names = new Dictionary<string, string>();
        string Fake(string n) => names.TryGetValue(n, out var f) ? f : names[n] = $"Joueur{names.Count + 1:00}";
        foreach (var m in matches)
        {
            m.Name = m.Name is null ? null : "MonPseudo";
            m.Team = m.Team.Select(t => t with { Name = t.Bot ? t.Name : Fake(t.Name) }).ToList();
            m.Events = m.Events.Select(e => e with { Other = e.Other is null || e.OtherBot ? e.Other : Fake(e.Other) }).ToList();
        }
    }

    // Capture de contrôle : FortniteStats.exe --shot image.png [élément de la liste] [hauteur] [--chests] [--anonymize]
    async Task Screenshot()
    {
        var args = Environment.GetCommandLineArgs().Where(a => a is not ("--anonymize" or "--chests")).ToArray();
        if (args.Length < 3 || args[1] != "--shot") return;
        if (Environment.GetCommandLineArgs().Contains("--chests")) { ChestSwitch.IsChecked = true; _settings.ChestMode = true; Populate(); }
        if (args.Length >= 4) Nav.SelectedIndex = int.Parse(args[3]);
        if (args.Length >= 5) Height = int.Parse(args[4]);
        if (args.Length >= 6 && args[5] == "--loading" && _items.FirstOrDefault(i => i.Match.Complete) is { } sample)
        {
            Loading.BeginAnimation(OpacityProperty, null);
            Loading.Opacity = 1;
            ShowProgress(new Library.Step(23, 38, sample.Match));
        }
        await MapView.EnsureIsland();
        Map.InvalidateVisual();
        ChestMap.InvalidateVisual();
        await Dispatcher.InvokeAsync(UpdateLayout, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await Task.Delay(800);
        var bmp = new RenderTargetBitmap((int)Root.ActualWidth, (int)Root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(Root);
        using (var f = File.Create(args[2])) new PngBitmapEncoder { Frames = { BitmapFrame.Create(bmp) } }.Save(f);
        Close();
    }

    // Barre de titre sombre (Windows 11) assortie au fond de l'app.
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    void DarkTitleBar()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        int on = 1, caption = 0x2A1115;   // COLORREF = 0x00BBGGRR
        DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int));
        DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int));
    }
}

/// Regroupe la liste par jour ; la vue d'ensemble reste seule en tête.
public class DayGroup : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => value is MatchItem m ? m.Day : "";
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}
