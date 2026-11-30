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

public record Figure(string Label, string Value);
public record OverviewItem;
public record MatchItem(Match Match, string Day, string PlaceText, Brush PlaceBrush, string Mode, string Sub, double Opacity);
public record FormBar(Match Match, double Height, Brush Brush, string Tip);
public record WeaponBar(string Name, int Count, GridLength Bar, GridLength Rest);
public record Line(string Time, Brush Fill, Brush Stroke, string Action, string Who, string Tag, string Detail);

/// Mise en forme des valeurs, en français.
public static class Format
{
    public static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    public static string Clock(double seconds) => $"{(int)Math.Max(0, seconds) / 60}:{(int)Math.Max(0, seconds) % 60:00}";
    public static string N(double v) => v.ToString("N0", Fr);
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
    List<MatchItem> _items = [];

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => DarkTitleBar();
        Loaded += async (_, _) => await Start();
    }

    async Task Start()
    {
        _ = MapView.EnsureIsland().ContinueWith(_ => Dispatcher.Invoke(Map.InvalidateVisual));
        Status.Text = "Lecture de l'historique…";
        try
        {
            var progress = new Progress<Library.Step>(ShowProgress);
            var (matches, added, failed) = await Task.Run(() => Library.Refresh(progress));
            if (Environment.GetCommandLineArgs().Contains("--anonymize")) Anonymize(matches);
            Show(matches);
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

    void Show(List<Match> matches)
    {
        var complete = matches.Where(m => m.Complete).ToList();
        if (complete.FirstOrDefault() is { Name: not null } latest)
        {
            PlayerName.Text = latest.Name;
            PlayerLevel.Text = latest.Level is int l ? $"Niveau {l}" : "";
        }

        _items = matches.Select(m => new MatchItem(m,
            Day: Format.Day(m.Date),
            PlaceText: m.Placement is int p ? $"#{p}" : "—",
            PlaceBrush: m.Placement == 1 ? Res("Gold") : m.Placement <= 10 ? Res("Fg") : Res("Muted"),
            Mode: Format.Mode(m.Playlist),
            Sub: m.Complete ? $"{m.Date:HH:mm}, {Format.Plural(m.Kills, "élim", "élims")}" : $"{m.Date:HH:mm}, replay incomplet",
            Opacity: m.Complete ? 1 : 0.55)).ToList();
        var view = new ListCollectionView(new List<object> { new OverviewItem() }.Concat(_items).ToList());
        view.GroupDescriptions.Add(new PropertyGroupDescription(null, new DayGroup()));
        Nav.ItemsSource = view;
        Nav.SelectedIndex = 0;

        ShowOverview(complete);
    }

    void ShowOverview(List<Match> all)
    {
        FormCaption.Text = all.Count == 0 ? "Aucune partie complète pour l'instant."
            : $"Tes {all.Count} parties complètes, de la plus ancienne à la plus récente. Plus la barre est haute, mieux tu as fini.";
        Form.ItemsSource = all.AsEnumerable().Reverse().Select(m =>
        {
            var survived = 1 - (m.Placement!.Value - 1.0) / Math.Max(1, m.Players!.Value - 1);
            return new FormBar(m, 6 + survived * 152,
                m.Placement == 1 ? Res("Gold") : m.Placement <= 10 ? Res("Fg") : Res("Dim"),
                $"{m.Date.ToString("dddd d MMMM, HH:mm", Format.Fr)}\n{Format.Place(m)}, {Format.Mode(m.Playlist)}\n{Format.Plural(m.Kills, "élimination", "éliminations")}");
        }).ToList();

        var deaths = all.Count(m => m.Placement != 1);
        double Avg(Func<Match, double> f) => all.Count > 0 ? all.Average(f) : 0;
        Totals.ItemsSource = new Figure[]
        {
            new("parties", $"{all.Count}"),
            new("victoires", $"{all.Count(m => m.Placement == 1)}"),
            new("top 10", $"{all.Count(m => m.Placement <= 10)}"),
            new("place moyenne", Avg(m => m.Placement!.Value).ToString("0.0", Format.Fr)),
            new("éliminations", $"{all.Sum(m => m.Kills)}"),
            new("élims par mort", (all.Sum(m => m.Kills) / (double)Math.Max(1, deaths)).ToString("0.00", Format.Fr)),
            new("élims par partie", Avg(m => m.Kills).ToString("0.0", Format.Fr)),
            new("dégâts par partie", Format.N(Avg(m => m.DamageToPlayers))),
            new("précision", Avg(m => m.Accuracy).ToString("P0", Format.Fr)),
            new("coffres ouverts", $"{all.Sum(m => m.ChestsOpened)}"),
            new("coffres par partie", Avg(m => m.ChestsOpened + m.ChestsBroken).ToString("0.0", Format.Fr)),
            new("km parcourus", Format.N(all.Sum(m => m.DistanceKm))),
        };

        // Pour chaque adversaire d'une partie, l'arme du premier coup qui l'a fait tomber.
        var downs = all.SelectMany(m => m.Events.Where(e => e.Kind is "knock" or "elim" && e.Weapon is not null)
                .GroupBy(e => e.Other ?? "").SelectMany(g => g.Key is "" or "Joueur anonyme" ? g : g.Take(1)))
            .GroupBy(e => e.Weapon!).Select(g => (Name: g.Key, Count: g.Count())).OrderByDescending(g => g.Count).Take(8).ToList();
        var max = downs.Count > 0 ? downs[0].Count : 1;
        Weapons.ItemsSource = downs.Select(d => new WeaponBar(d.Name, d.Count,
            new GridLength(d.Count, GridUnitType.Star), new GridLength(max - d.Count + 0.001, GridUnitType.Star))).ToList();

        var records = new List<Figure>();
        void Record(string label, Match? m, string value) { if (m is not null) records.Add(new(label, $"{value}, {m.Date.ToString("d MMM", Format.Fr)}")); }
        var kills = all.MaxBy(m => m.Kills);
        Record("Plus d'éliminations", kills, $"{kills?.Kills}");
        var damage = all.MaxBy(m => m.DamageToPlayers);
        Record("Plus de dégâts", damage, Format.N(damage?.DamageToPlayers ?? 0));
        var shot = all.SelectMany(m => m.Events.Where(e => e.Kind is "knock" or "elim" && e.Meters is not null).Select(e => (m, e))).MaxBy(x => x.e.Meters);
        if (shot.m is not null) Record("Plus long tir", shot.m, $"{shot.e.Meters:0} m");
        var chests = all.MaxBy(m => m.ChestsOpened + m.ChestsBroken);
        Record("Plus de coffres", chests, $"{chests?.ChestsOpened + chests?.ChestsBroken}");
        var aim = all.Where(m => m.Kills > 0).MaxBy(m => m.Accuracy);
        Record("Meilleure précision", aim, aim?.Accuracy.ToString("P0", Format.Fr) ?? "");
        Records.ItemsSource = records;

        Modes.ItemsSource = all.GroupBy(m => Format.Mode(m.Playlist)).OrderByDescending(g => g.Count())
            .Select(g => new Figure(g.Key, $"{Format.Plural(g.Count(), "partie", "parties")}, {Format.Plural(g.Count(m => m.Placement == 1), "victoire", "victoires")}"))
            .ToList();
    }

    void OnNavigate(object sender, SelectionChangedEventArgs e)
    {
        Scroll.ScrollToTop();
        var match = (Nav.SelectedItem as MatchItem)?.Match;
        Overview.Visibility = match is null ? Visibility.Visible : Visibility.Collapsed;
        Detail.Visibility = match is null ? Visibility.Collapsed : Visibility.Visible;
        if (match is not null) ShowMatch(match);
    }

    void OnFormClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is FormBar bar) Nav.SelectedItem = _items.First(i => i.Match == bar.Match);
    }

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
        if (!m.Complete) return;

        Map.Match = m;
        KeyFigures.ItemsSource = new Figure[]
        {
            new("éliminations", $"{m.Kills}"),
            new("dégâts aux joueurs", Format.N(m.DamageToPlayers)),
            new("précision", m.Accuracy.ToString("P1", Format.Fr)),
            new("coffres", $"{m.ChestsOpened + m.ChestsBroken}"),
        };
        MoreStats.ItemsSource = new Figure[]
        {
            new("Coffres ouverts, cassés", $"{m.ChestsOpened}, {m.ChestsBroken}"),
            new("Coffres de tes coéquipiers", m.Team.Count == 0 ? "—" : $"{m.TeamChests}"),
            new("Dégâts subis", Format.N(m.DamageTaken)),
            new("Dégâts des armes", Format.N(m.WeaponDamage)),
            new("Dégâts aux structures", Format.N(m.StructureDamage)),
            new("Assistances", $"{m.Assists}"),
            new("Réanimations", $"{m.Revives}"),
            new("Distance parcourue", $"{m.DistanceKm.ToString("0.0", Format.Fr)} km"),
            new("Temps en jeu", m.DeathT is double d ? Format.Clock(d) : "jusqu'au bout"),
        };

        var lines = m.Events.Select(Describe).ToList();
        Timeline.ItemsSource = lines.Count > 0 ? lines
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

    // Capture de contrôle : FortniteStats.exe --shot image.png [élément de la liste] [hauteur]
    async Task Screenshot()
    {
        var args = Environment.GetCommandLineArgs().Where(a => a != "--anonymize").ToArray();
        if (args.Length < 3 || args[1] != "--shot") return;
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
