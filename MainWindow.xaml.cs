using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace FortniteStats;

public record Figure(string Label, string Value, string Note = "", Brush? NoteBrush = null);
public record PageItem(string Title, string Sub);
public record MatchItem(Match Match, string Day, string PlaceText, Brush PlaceBrush, string Mode, string Sub, double Opacity, ImageSource? Skin);
public record BarRow(string Name, string Value, GridLength Bar, GridLength Rest, Brush Brush, string? Tip = null);
public record Cell(string Text, Brush Back, Brush Fore);
public record TableRow(Match Match, string When, string Mode, Cell[] Cells, string Score, GridLength Bar, GridLength Rest);
public record SessionRow(Match Match, string Name, GridLength Opened, GridLength Broken, GridLength Team, GridLength Rest, string Mine, string TeamText, string Tip);
public record MateRow(string Name, string Split, string Games, string WinText, GridLength WinBar, GridLength WinRest,
    string TopText, GridLength TopBar, GridLength TopRest, string Place, string Kills, string Score, string Tip);
public record Line(string Time, Brush Fill, Brush Stroke, string Action, string Who, string Tag, string Detail);

/// Mise en forme des valeurs, en français.
public static class Format
{
    public static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    public static string Clock(double seconds) => $"{(int)Math.Max(0, seconds) / 60}:{(int)Math.Max(0, seconds) % 60:00}";
    public static string N(double v) => v.ToString("N0", Fr);
    public static string D(double v, int decimals = 1) => v.ToString("N" + decimals, Fr);
    public static string Plural(int n, string one, string many) => $"{N(n)} {(n > 1 ? many : one)}";
    public static string Cap(string s) => s.Length == 0 ? s : char.ToUpper(s[0], Fr) + s[1..];
    public static string Day(DateTime d) => Cap(d.ToString("dddd d MMMM", Fr));
    public static string Short(DateTime d) => d.ToString("d MMM", Fr);
    public static string Place(Match m) => m.Placement == 1 ? "Victoire royale" : $"{m.Placement}e sur {m.Players}";

    /// Taille de l'équipe : Solo, Duo, Trio ou Escouade.
    public static string Size(string? playlist) => Mode(playlist).Replace(" zéro construction", "");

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

    /// Résumé d'une partie sur quelques lignes, pour les infobulles.
    public static string Summary(Match m, double score) =>
        $"{Cap(m.Date.ToString("dddd d MMMM, HH:mm", Fr))}, {Mode(m.Playlist)}\n"
        + $"{Place(m)}, note {score:0}/100\n"
        + $"{Plural(m.Kills, "élimination", "éliminations")}, {Plural(m.Assists, "assistance", "assistances")}, {N(m.DamageToPlayers)} dégâts\n"
        + $"{Plural(m.MyChests, "coffre", "coffres")} ({m.ChestsOpened} ouverts, {m.ChestsBroken} cassés)";
}

public partial class MainWindow : Window
{
    Brush Res(string key) => (Brush)FindResource(key);

    readonly PageItem _overviewPage = new("Vue d'ensemble", "");
    readonly PageItem _chestPage = new("Coffres", "");
    readonly PageItem _careerPage = new("Carrière", "");
    List<Match> _matches = [];
    List<Match> _complete = [];
    List<MatchItem> _items = [];
    Dictionary<Match, (double[] Notes, double Score)> _rates = [];
    MapView.Layer _layer = MapView.Layer.All;
    bool _loading;

    int _season;   // saison affichée dans la vue d'ensemble et les coffres ; 0 : tout l'historique

    public MainWindow()
    {
        InitializeComponent();
        _overlay = new(_career);
        Form.MatchClicked += Open;
        ChestForm.MatchClicked += Open;
        SourceInitialized += (_, _) => DarkTitleBar();
        Loaded += async (_, _) =>
        {
            Updater.Cleanup();
            VersionText.Text = $"Version {Updater.CurrentText}";
            if (Environment.GetCommandLineArgs().Contains("--update-now")) { await UpdateNow(); return; }
            await Load();
            _ = MapView.EnsureIsland(_complete.Count > 0 ? _complete.Max(m => m.Season) : 0)
                .ContinueWith(_ => Dispatcher.Invoke(() => { Map.InvalidateVisual(); ChestMap.InvalidateVisual(); }));
            if (!Environment.GetCommandLineArgs().Contains("--shot")) { _ = CheckUpdate(); StartGameWatch(); }
            await Screenshot();
        };
    }

    // ---------- Lecture des replays ----------

    /// Lit les replays nouveaux ou modifiés, puis remplit l'app en gardant la page ouverte.
    /// En automatique : sans écran de chargement, et rien ne bouge s'il n'y a rien de neuf.
    async Task Load(bool auto = false)
    {
        if (_loading) return;
        _loading = true;
        RefreshButton.IsEnabled = false;
        if (!auto) Status.Text = "Recherche de nouvelles parties…";
        try
        {
            var progress = auto ? null : new Progress<Library.Step>(ShowProgress);
            var skipLive = GameRunning();   // la partie en cours n'est pas encore lisible
            var (matches, added, failed, read, stuck) = await Task.Run(() => Library.Refresh(progress, skipLive));
            if (auto && read == 0)
            {
                _overlay.Set(_complete);   // l'heure de vérification, et la session qui change à minuit
            }
            else
            {
                if (Environment.GetCommandLineArgs().Contains("--anonymize")) Anonymize(matches);
                _matches = matches;
                var scroll = Scroll.VerticalOffset;
                Populate();
                if (auto) Scroll.ScrollToVerticalOffset(scroll);
                Status.Text = matches.Count == 0
                    ? $"Aucun replay dans {Library.ReplayDir}. Active l'enregistrement des replays dans les réglages de Fortnite (onglet Jeu), joue une partie, puis cherche de nouvelles parties."
                    : (added == 0 ? "Aucune nouvelle partie." : $"{Format.Plural(added, "nouvelle partie", "nouvelles parties")}.")
                      + (failed > 0 ? $" {Format.Plural(failed, "replay illisible", "replays illisibles")} pour l'instant : une partie encore en cours, sans doute." : "")
                      + (stuck.Count > 0 ? $" {Format.Plural(stuck.Count, "replay ignoré", "replays ignorés")}, car {(stuck.Count > 1 ? "leur" : "sa")} lecture ne finissait pas : {string.Join(", ", stuck)}." : "");
            }
        }
        catch (Exception e)
        {
            Status.Text = "Lecture impossible : " + e.Message;
        }
        HideLoading();
        RefreshButton.IsEnabled = true;
        _loading = false;
    }

    void ShowProgress(Library.Step s)
    {
        if (s.Total == 0) return;
        Loading.BeginAnimation(OpacityProperty, null);
        Loading.Opacity = 1;
        Loading.Visibility = Visibility.Visible;
        LoadingTitle.Text = s.Total == 1 ? "Lecture du nouveau replay" : $"Lecture de {s.Total} nouveaux replays";
        LoadingBar.Maximum = s.Total;
        LoadingBar.Value = s.Done;
        LoadingCount.Text = $"{s.Done} sur {s.Total}";
        if (s.Last is { } m)
            LoadingMatch.Text = $"{Format.Day(m.Date)} à {m.Date:HH:mm}, "
                + (m.Complete ? $"{Format.Mode(m.Playlist)}, {Format.Place(m).ToLower(Format.Fr)}" : "replay incomplet");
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

    async void OnRefresh(object sender, RoutedEventArgs e) => await Load();

    // ---------- Mises à jour ----------

    Updater.Release? _update;

    async Task CheckUpdate()
    {
        try
        {
            _update = await Updater.Check();
            if (_update is null) { VersionText.Text = $"Version {Updater.CurrentText}, à jour"; return; }
            UpdateTitle.Text = $"Version {_update.Version.ToString(3)} disponible";
            UpdateBanner.Visibility = Visibility.Visible;
        }
        catch (Exception) { }   // hors ligne ou GitHub injoignable : nouvel essai au prochain lancement
    }

    async void OnUpdate(object sender, RoutedEventArgs e)
    {
        if (_update is null) return;
        UpdateButton.IsEnabled = false;
        try
        {
            await Updater.Install(_update, new Progress<double>(p => UpdateText.Text = $"Téléchargement de la mise à jour : {p:P0}"));
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            UpdateText.Text = $"Mise à jour impossible : {ex.Message} Télécharge-la depuis la page des nouveautés.";
            UpdateButton.IsEnabled = true;
        }
    }

    void OnUpdateNotes(object sender, RoutedEventArgs e) { if (_update is not null) Updater.OpenPage(_update.Page); }

    // Test de bout en bout : FortniteStats.exe --update-now installe la dernière release si elle est plus récente, puis quitte.
    async Task UpdateNow()
    {
        try { if (await Updater.Check() is { } release) await Updater.Install(release, new Progress<double>()); }
        finally { Application.Current.Shutdown(); }
    }

    // ---------- Navigation ----------

    /// Remplit la colonne de gauche et les pages, en gardant la page ou la partie ouverte.
    void Populate()
    {
        var selected = Pages.SelectedItem ?? Nav.SelectedItem;
        var selectedMatch = (selected as MatchItem)?.Match;
        _complete = _matches.Where(m => m.Complete).ToList();
        _rates = Perf.Rate(_complete);

        if (_complete.FirstOrDefault() is { Name: not null } latest)
        {
            PlayerName.Text = latest.Name;
            PlayerLevel.Text = latest.Level is int l ? $"Niveau {l}" : "";
        }

        var perDay = _matches.GroupBy(m => m.Date.Date).ToDictionary(g => g.Key, g => g.Count());
        _items = _matches.Select(m => new MatchItem(m,
            Day: $"{Format.Day(m.Date)}, {Format.Plural(perDay[m.Date.Date], "partie", "parties")}",
            PlaceText: m.Placement is int p ? $"#{p}" : "—",
            PlaceBrush: m.Placement == 1 ? Res("Gold") : m.Placement <= 10 ? Res("Fg") : Res("Muted"),
            Mode: Format.Mode(m.Playlist),
            Sub: m.Complete ? $"{m.Date:HH:mm}, {Format.Plural(m.Kills, "élim", "élims")}"
                : $"{m.Date:HH:mm}, replay incomplet",
            Opacity: m.Complete ? 1 : 0.55,
            Skin: Skins.Get(m.Skin)?.Image)).ToList();

        // Les pages restent fixes en haut ; seule la liste des parties défile.
        var seasons = _complete.Select(m => m.Season).Where(s => s > 0).Distinct().OrderDescending().ToList();
        if (!seasons.Contains(_season)) _season = 0;
        var shown = _season == 0 ? _complete : _complete.Where(m => m.Season == _season).ToList();
        ShowSeasons(seasons);
        var pages = new[] { _overviewPage with { Sub = $"{shown.Count}" }, _careerPage with { Sub = CareerSub() }, _chestPage };
        Pages.ItemsSource = pages;
        var view = new ListCollectionView(_items);
        view.GroupDescriptions.Add(new PropertyGroupDescription(null, new DayGroup()));
        Nav.ItemsSource = view;

        ShowOverview(shown);
        ShowChests(shown);
        _overlay.Set(_complete);
        if (selectedMatch is not null && _items.FirstOrDefault(i => i.Match.Date == selectedMatch.Date) is { } again) Nav.SelectedItem = again;
        else Pages.SelectedItem = pages.FirstOrDefault(p => p.Title == (selected as PageItem)?.Title) ?? pages[0];
        _ = LoadSkins();
    }

    void ShowSeasons(List<int> seasons)
    {
        SeasonBox.Visibility = seasons.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        SeasonBar.Children.Clear();
        foreach (var s in seasons.Prepend(0))
        {
            var choice = new RadioButton { Content = s == 0 ? "Tout" : $"Saison {s}", Style = (Style)FindResource("Segment"), GroupName = "Season", IsChecked = s == _season };
            choice.Checked += (_, _) => { _season = s; Populate(); };
            SeasonBar.Children.Add(choice);
        }
    }

    // Les images des tenues arrivent après coup : la liste et la partie ouverte sont alors redessinées.
    async Task LoadSkins()
    {
        if (!await Skins.Ensure(_matches.Select(m => m.Skin))) return;
        var scroll = Scroll.VerticalOffset;
        Populate();
        Scroll.ScrollToVerticalOffset(scroll);
    }

    /// Deux listes, une seule sélection : choisir une page désélectionne la partie, et inversement.
    void OnNavigate(object sender, SelectionChangedEventArgs e)
    {
        var list = (ListBox)sender;
        if (list.SelectedItem is null) return;
        (list == Pages ? Nav : Pages).SelectedItem = null;
        Scroll.ScrollToTop();
        var match = (list.SelectedItem as MatchItem)?.Match;
        var page = (list.SelectedItem as PageItem)?.Title;
        Overview.Visibility = page == "Vue d'ensemble" ? Visibility.Visible : Visibility.Collapsed;
        ChestPage.Visibility = page == "Coffres" ? Visibility.Visible : Visibility.Collapsed;
        CareerPage.Visibility = page == "Carrière" ? Visibility.Visible : Visibility.Collapsed;
        if (page == "Carrière") _ = ShowCareer();
        Detail.Visibility = match is null ? Visibility.Collapsed : Visibility.Visible;
        if (match is not null) ShowMatch(match);
    }

    void Open(Match m) => Nav.SelectedItem = _items.First(i => i.Match == m);

    void OnRowClick(object sender, MouseButtonEventArgs e)
    {
        switch ((sender as FrameworkElement)?.DataContext)
        {
            case TableRow row: Open(row.Match); break;
            case SessionRow row: Open(row.Match); break;
        }
    }

    // La liste va de la plus récente à la plus ancienne.
    void Step(int delta)
    {
        if (Nav.SelectedItem is not MatchItem item) return;
        var i = _items.IndexOf(item) + delta;
        if (i < 0 || i >= _items.Count) return;
        Nav.SelectedItem = _items[i];
        Nav.ScrollIntoView(_items[i]);
    }
    void OnOlder(object sender, RoutedEventArgs e) => Step(+1);
    void OnNewer(object sender, RoutedEventArgs e) => Step(-1);

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5) { _ = Load(); e.Handled = true; }
        else if (Detail.IsVisible && e.Key is Key.Left or Key.Right && Keyboard.FocusedElement is not TextBoxBase)
        {
            Step(e.Key == Key.Left ? +1 : -1);
            e.Handled = true;
        }
    }

    // ---------- Mise en page ----------

    /// Fenêtre large : le contenu prend toute la largeur et passe sur trois colonnes, pour tout voir sans défiler.
    void OnResize(object sender, SizeChangedEventArgs e)
    {
        // Taille réelle de la zone : la taille « visible » du ScrollViewer n'est pas encore à jour quand la fenêtre change de taille.
        var width = Scroll.ActualWidth - 8 - 104;   // moins la barre de défilement et les marges du contenu
        var height = Scroll.ActualHeight;
        if (width <= 0) return;
        var wide = width >= 1300;
        // Calé à gauche, le contenu prendrait la largeur de ce qu'il contient : on lui donne celle de la fenêtre.
        Page.Width = Math.Min(width, wide ? 2400 : 1200);
        var star = new GridLength(1, GridUnitType.Star);
        GridLength Px(double v) => new(v);

        // Une partie : carte à la hauteur de l'écran | chiffres | équipe puis déroulé.
        var map = Math.Max(420, Math.Min(height - 330, Math.Min(760, width * 0.45)));
        MapCol.Width = wide ? Px(map) : new GridLength(11, GridUnitType.Star);
        MapCol.MaxWidth = wide ? double.PositiveInfinity : 620;
        StatsCol.Width = wide ? star : new GridLength(9, GridUnitType.Star);
        SideGap.Width = Px(wide ? 56 : 0);
        SideCol.Width = wide ? new GridLength(1.1, GridUnitType.Star) : Px(0);
        Place(Side, wide ? 1 : 2, wide ? 4 : 0, wide ? 1 : 3, new Thickness(0, wide ? 0 : 44, 0, 0));
        Place(TeamPanel, 0, wide ? 0 : 2, wide ? 3 : 1, new Thickness(0, 0, 0, wide ? 36 : 0));
        Place(TimelinePanel, wide ? 1 : 0, 0, wide ? 3 : 1, new Thickness(0));

        // Vue d'ensemble : [forme et tableau] | [armes, records, modes l'un sous l'autre].
        Pair(OverviewPair, wide, 64, 0.62);
        Place(WeaponsPanel, 0, 0, wide ? 3 : 1, new Thickness(0));
        Grid.SetRowSpan(WeaponsPanel, wide ? 1 : 2);
        Place(RecordsPanel, wide ? 1 : 0, wide ? 0 : 2, wide ? 3 : 1, new Thickness(0, wide ? 40 : 0, 0, 0));
        Place(ModesPanel, wide ? 2 : 1, wide ? 0 : 2, wide ? 3 : 1, new Thickness(0, wide ? 40 : 36, 0, 0));

        // Coffres : [total | chiffres], [session | courbe], puis carte | par jour | records.
        Pair(ChestHeroPair, wide, 64, 1.2);
        Pair(SessionPair, wide, 64, 1);
        ChestGap.Width = Px(wide ? 56 : 0);
        ChestThird.Width = wide ? star : Px(0);
        ChestDaysCol.Width = wide ? star : new GridLength(9, GridUnitType.Star);

        // Coffres : carte | par jour | records.
        ChestMapCol.Width = wide ? Px(Math.Max(420, Math.Min(height - 160, Math.Min(640, width * 0.4)))) : new GridLength(11, GridUnitType.Star);
        ChestMapCol.MaxWidth = wide ? double.PositiveInfinity : 560;
        Place(ChestRecordsPanel, wide ? 0 : 1, wide ? 4 : 2, 1, new Thickness(0, wide ? 0 : 36, 0, 0));
    }

    /// Grille à deux blocs : le second passe sous le premier, ou à sa droite quand la fenêtre est large.
    static void Pair(Grid g, bool wide, double gap, double ratio)
    {
        g.ColumnDefinitions[1].Width = new GridLength(wide ? gap : 0);
        g.ColumnDefinitions[2].Width = wide ? new GridLength(ratio, GridUnitType.Star) : new GridLength(0);
        var second = (FrameworkElement)g.Children[1];
        Grid.SetRow(second, wide ? 0 : 1);
        Grid.SetColumn(second, wide ? 2 : 0);
    }

    static void Place(FrameworkElement e, int row, int column, int span, Thickness margin)
    {
        Grid.SetRow(e, row);
        Grid.SetColumn(e, column);
        Grid.SetColumnSpan(e, span);
        e.Margin = margin;
    }

    // ---------- Comparaisons ----------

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

    // Tendance : moyenne des 10 dernières parties comparée à tout l'historique, à partir de 15 parties.
    Figure Trend(List<Match> all, string label, Func<Match, double> f, Func<double, string> fmt, bool lowerIsBetter = false)
    {
        var avg = all.Count > 0 ? all.Average(f) : 0;
        if (all.Count < 15) return new(label, fmt(avg));
        var recent = all.Take(10).Average(f);
        var (note, brush) = Versus(recent, avg, fmt, lowerIsBetter);
        return new(label, fmt(avg), note == "dans ta moyenne" ? "stable récemment" : $"{(recent > avg ? "▲" : "▼")} {fmt(recent)} récemment", brush);
    }

    static double Alive(Match m) => m.DeathT ?? m.DurationMs / 1000.0;

    List<BarRow> Bars(IEnumerable<(string Name, double V, string Text, string? Tip)> rows, Brush brush)
    {
        var list = rows.ToList();
        var max = list.Count > 0 ? Math.Max(1, list.Max(r => r.V)) : 1;
        return list.Select(r => new BarRow(r.Name, r.Text, new GridLength(r.V, GridUnitType.Star),
            new GridLength(max - r.V + 0.001, GridUnitType.Star), brush, r.Tip)).ToList();
    }

    // ---------- Vue d'ensemble ----------

    void ShowOverview(List<Match> all)
    {
        OverviewCaption.Text = all.Count == 0 ? "Aucune partie complète pour l'instant."
            : $"{Format.Plural(all.Count, "partie complète", "parties complètes")}, du {Format.Short(all[^1].Date)} au {Format.Short(all[0].Date)}";

        var deaths = all.Count(m => m.Placement != 1);
        var wins = all.Count(m => m.Placement == 1);
        var top10 = all.Count(m => m.Placement <= 10);
        string Share(int n) => all.Count > 0 ? $"{(double)n / all.Count:P0} des parties" : "";
        Results.ItemsSource = new Figure[]
        {
            new("parties", $"{all.Count}"),
            new("victoires", $"{wins}", Share(wins)),
            new("top 10", $"{top10}", Share(top10)),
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
            new("heures en jeu", Format.D(all.Sum(Alive) / 3600)),
            Trend(all, "minutes en jeu par partie", m => Alive(m) / 60, v => Format.D(v)),
            new("km parcourus", Format.N(all.Sum(m => m.DistanceKm))),
            Trend(all, "km par partie", m => m.DistanceKm, v => Format.D(v)),
        };
        TrendNote.Text = all.Count >= 15 ? "Les flèches comparent tes 10 dernières parties à l'ensemble de ton historique." : "";

        Form.Set(all, _rates, chests: false);
        ShowRecent(all);

        // Pour chaque adversaire d'une partie, l'arme du premier coup qui l'a fait tomber.
        var downs = all.SelectMany(m => m.Events.Where(e => e.Kind is "knock" or "elim" && e.Weapon is not null)
                .GroupBy(e => e.Other ?? "").SelectMany(g => g.Key is "" or "Joueur anonyme" ? g : g.Take(1)))
            .GroupBy(e => e.Weapon!).Select(g => (Name: g.Key, Count: g.Count())).OrderByDescending(g => g.Count).Take(8).ToList();
        Weapons.ItemsSource = Bars(downs.Select(d => (d.Name, (double)d.Count, $"{d.Count}", (string?)null)), Res("Storm"));

        var records = new List<Figure>();
        void Record(string label, Match? m, string value) { if (m is not null) records.Add(new(label, $"{value}, {Format.Short(m.Date)}")); }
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
        var aim = all.Where(m => m.Kills > 0).MaxBy(m => m.Accuracy);
        Record("Meilleure précision", aim, aim?.Accuracy.ToString("P0", Format.Fr) ?? "");
        Records.ItemsSource = records;

        ShowMates(all);

        Modes.ItemsSource = all.GroupBy(m => Format.Mode(m.Playlist)).OrderByDescending(g => g.Count())
            .Select(g => new Figure(g.Key, $"{Format.Plural(g.Count(), "partie", "parties")}, {Format.Plural(g.Count(m => m.Placement == 1), "victoire", "victoires")}, place moy. {Format.D(g.Average(m => m.Placement!.Value))}"))
            .ToList();
    }

    /// Les coéquipiers les plus fréquents (hors bots et joueurs anonymes), avec vos résultats ensemble.
    void ShowMates(List<Match> all)
    {
        GridLength Star(double v) => new(v + 0.001, GridUnitType.Star);
        string Pct(double v) => v.ToString("P0", Format.Fr);
        var teamGames = all.Where(m => m.Team.Count > 0).ToList();
        var mates = all.SelectMany(m => m.Team.Where(t => !t.Bot && t.Name != "Joueur anonyme").Select(t => (Mate: t, Match: m)))
            .GroupBy(x => x.Mate.Name)
            .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Count(x => x.Match.Placement == 1))
            .Take(8).ToList();
        Mates.ItemsSource = mates.Select(g =>
        {
            var games = g.Select(x => x.Match).ToList();
            double wins = games.Count(m => m.Placement == 1) / (double)games.Count, top = games.Count(m => m.Placement <= 10) / (double)games.Count;
            var split = string.Join(", ", games.GroupBy(m => Format.Size(m.Playlist)).OrderByDescending(s => s.Count()).Select(s => $"{s.Count()} {s.Key.ToLower(Format.Fr)}"));
            var level = g.Select(x => x.Mate.Level).LastOrDefault(l => l is not null);
            return new MateRow(g.Key, split, $"{games.Count}",
                Pct(wins), Star(wins), Star(1 - wins),
                Pct(top), Star(top), Star(1 - top),
                Format.D(games.Average(m => m.Placement!.Value)),
                Format.D(g.Average(x => x.Mate.Kills)),
                $"{games.Average(m => _rates[m].Score):0}",
                $"{g.Key}{(level is int l ? $", niveau {l}" : "")}\n"
                + $"{Format.Plural(games.Count, "partie", "parties")} ensemble, la dernière le {Format.Short(games[0].Date)}\n"
                + $"{Format.Plural(games.Count(m => m.Placement == 1), "victoire", "victoires")}, {Format.Plural(games.Count(m => m.Placement <= 10), "top 10", "tops 10")}\n"
                + $"{Format.Plural(g.Sum(x => x.Mate.Kills), "élimination", "éliminations")} de son côté, {Format.N(games.Sum(m => m.Kills))} du tien");
        }).ToList();
        MatesBlock.Visibility = mates.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        MatesCaption.Text = $"Les joueurs avec qui tu as le plus joué, sur tes {Format.Plural(teamGames.Count, "partie", "parties")} en équipe. "
            + "Une victoire est un top 1. Survole un joueur pour le détail.";
        MatesHint.Text = "Ta note : ta note moyenne dans les parties avec ce joueur.";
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
                $"{Format.Cap(m.Date.ToString("ddd d", Format.Fr))}, {m.Date:HH:mm}",
                Format.Mode(m.Playlist),
                [C(0, $"#{m.Placement}"), C(1, $"{m.Kills}"), C(2, $"{m.Assists}"), C(3, Format.N(m.DamageToPlayers))],
                $"{score:0}", new GridLength(score + 0.001, GridUnitType.Star), new GridLength(100 - score + 0.001, GridUnitType.Star));
        }).ToList();
        RecentHint.Text = all.Count == 0 ? ""
            : $"Tes {Math.Min(Count, all.Count)} dernières parties. Plus une case est claire, meilleure est la partie sur ce critère par rapport aux autres ; les victoires sont en or. Clique sur une ligne pour ouvrir la partie.";
    }

    // ---------- Coffres ----------

    void ShowChests(List<Match> all)
    {
        int mine = all.Sum(m => m.MyChests), team = all.Sum(m => m.TeamChests);
        var minutes = all.Sum(Alive) / 60;
        ChestTotal.Text = Format.N(mine);
        ChestTotalSub.Text = $"{Format.N(all.Sum(m => m.ChestsOpened))} ouverts et {Format.N(all.Sum(m => m.ChestsBroken))} cassés, en {Format.Plural(all.Count, "partie", "parties")}";

        ChestFigures.ItemsSource = new Figure[]
        {
            Trend(all, "coffres par partie", m => m.MyChests, v => Format.D(v)),
            new("coffres par minute en jeu", minutes > 1 ? Format.D(mine / minutes) : "—"),
            new("avec tes coéquipiers", Format.N(mine + team), all.Any(m => m.Team.Count > 0) ? $"dont {Format.N(team)} par eux" : "aucune partie en équipe"),
        };

        ShowSession(all);
        ChestForm.Set(all, _rates, chests: true);

        // Carte des fouilles d'une seule île : celle de la saison la plus récente affichée.
        var season = all.Count > 0 ? all.Max(m => m.Season) : 0;
        var mapped = all.Where(m => m.Season == season).ToList();
        ChestMap.ShowSpots(mapped.SelectMany(m => m.Chests).ToList(), season);
        ChestMapCaption.Text = $"Chaque point est un coffre, sur {Format.Plural(mapped.Count, "partie", "parties")}"
            + (mapped.Count < all.Count ? $" de la saison {season}" : "") + ". Plus c'est lumineux, plus tu y reviens.";

        var days = all.GroupBy(m => m.Date.Date).OrderByDescending(g => g.Key).Take(10).ToList();
        ChestDays.ItemsSource = Bars(days.Select(g => (Format.Cap(g.Key.ToString("ddd d MMM", Format.Fr)), (double)g.Sum(m => m.MyChests),
            $"{g.Sum(m => m.MyChests)}",
            (string?)$"{Format.Plural(g.Count(), "partie", "parties")} : {g.Sum(m => m.ChestsOpened)} ouverts, {g.Sum(m => m.ChestsBroken)} cassés, {Format.D(g.Average(m => m.MyChests))} par partie, {g.Sum(m => m.TeamChests)} par tes coéquipiers")), Res("Loot"));

        var records = new List<Figure>();
        var top = all.MaxBy(m => m.MyChests);
        if (top is not null) records.Add(new("Plus de coffres en une partie", $"{top.MyChests}, {Format.Short(top.Date)}"));
        var bestDay = all.GroupBy(m => m.Date.Date).MaxBy(g => g.Sum(m => m.MyChests));
        if (bestDay is not null) records.Add(new("Plus de coffres en une journée", $"{bestDay.Sum(m => m.MyChests)}, {Format.Short(bestDay.Key)}"));
        var pace = all.Where(m => m.MyChests > 0 && Alive(m) > 120).MaxBy(m => m.MyChests / Alive(m));
        if (pace is not null) records.Add(new("Meilleur rythme", $"{Format.D(pace.MyChests / (Alive(pace) / 60))} par minute, {Format.Short(pace.Date)}"));
        var firsts = all.Where(m => m.Chests.Count > 0 && m.Chests[0].T > 0).Select(m => m.Chests[0].T).ToList();
        if (firsts.Count > 0) records.Add(new("Premier coffre, en moyenne", $"à {Format.Clock(firsts.Average())} de jeu"));
        var streak = 0; var run = 0;
        foreach (var m in all.AsEnumerable().Reverse()) { run = m.MyChests >= 10 ? run + 1 : 0; streak = Math.Max(streak, run); }
        records.Add(new("Parties d'affilée à 10 coffres ou plus", $"{streak}"));
        ChestRecords.ItemsSource = records;
    }

    /// Les parties du dernier jour joué, avec les coffres ouverts, cassés et ceux de l'équipe.
    void ShowSession(List<Match> all)
    {
        var lastDay = all.FirstOrDefault()?.Date.Date;
        var session = all.Where(m => m.Date.Date == lastDay).OrderBy(m => m.Date).ToList();
        SessionTitle.Text = lastDay is null ? "Ta dernière session"
            : lastDay == DateTime.Today ? "Ta session du jour" : $"Ta dernière session, {Format.Day(lastDay.Value).ToLower(Format.Fr)}";
        var avg = all.Count > 0 ? all.Average(m => m.MyChests) : 0;
        SessionCaption.Text = session.Count == 0 ? "Aucune partie pour l'instant."
            : $"{Format.Plural(session.Count, "partie", "parties")}, {Format.Plural(session.Sum(m => m.MyChests), "coffre", "coffres")}, "
              + $"soit {Format.D(session.Average(m => m.MyChests))} par partie contre {Format.D(avg)} en moyenne. Clique sur une partie pour l'ouvrir.";

        var max = session.Count > 0 ? Math.Max(1, session.Max(m => m.MyChests + m.TeamChests)) : 1;
        SessionMatches.ItemsSource = session.Select((m, i) => new SessionRow(m, $"Partie {i + 1}, {m.Date:HH:mm}",
            new GridLength(m.ChestsOpened, GridUnitType.Star), new GridLength(m.ChestsBroken, GridUnitType.Star),
            new GridLength(m.TeamChests, GridUnitType.Star), new GridLength(max - m.MyChests - m.TeamChests + 0.001, GridUnitType.Star),
            $"{m.MyChests}", m.Team.Count > 0 ? $"+ {m.TeamChests} équipe" : "",
            Format.Summary(m, _rates[m].Score))).ToList();
    }

    // ---------- Une partie ----------

    void OnLayer(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;   // « Tout » est coché pendant la construction de la fenêtre
        _layer = LayerChests.IsChecked == true ? MapView.Layer.Chests : LayerFights.IsChecked == true ? MapView.Layer.Fights : MapView.Layer.All;
        if (Nav?.SelectedItem is MatchItem { Match.Complete: true } item) ShowMatch(item.Match);
    }

    void ShowMatch(Match m)
    {
        var index = _items.FindIndex(i => i.Match == m);
        OlderButton.IsEnabled = index < _items.Count - 1;
        NewerButton.IsEnabled = index > 0;

        var skin = Skins.Get(m.Skin);
        SkinCard.Visibility = skin is null ? Visibility.Collapsed : Visibility.Visible;
        SkinImage.Source = skin?.Image;
        SkinName.Text = skin?.Name ?? "";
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
        Map.Show = _layer;
        Map.Match = m;
        ChestLegend.Visibility = _layer == MapView.Layer.Fights ? Visibility.Collapsed : Visibility.Visible;
        FightLegend.Visibility = _layer == MapView.Layer.Chests ? Visibility.Collapsed : Visibility.Visible;
        MapHint.Text = _layer switch
        {
            MapView.Layer.Chests => "Les numéros suivent l'ordre de fouille. Plein : coffre ouvert, creux : coffre cassé. Survole un coffre pour l'heure.",
            MapView.Layer.Fights => "Plein : élimination, creux : mise à terre. Survole un repère pour le détail.",
            _ => "Plein : élimination ou coffre ouvert, creux : mise à terre ou coffre cassé. Survole un repère pour le détail.",
        };

        KeyFigures.ItemsSource = new[]
        {
            Fig("éliminations", $"{m.Kills}", m.Kills, Avg(o => o.Kills), D1),
            Fig("assistances", $"{m.Assists}", m.Assists, Avg(o => o.Assists), D1),
            Fig("dégâts aux joueurs", Format.N(m.DamageToPlayers), m.DamageToPlayers, Avg(o => o.DamageToPlayers), Format.N),
            Fig("précision", m.Accuracy.ToString("P1", Format.Fr), m.Accuracy * 100, Avg(o => o.Accuracy) * 100, v => $"{Format.D(v)} pts"),
            Fig("dégâts subis", Format.N(m.DamageTaken), m.DamageTaken, Avg(o => o.DamageTaken), Format.N, lowerIsBetter: true),
            Fig(m.DeathT is null ? "en jeu, jusqu'au bout" : "temps en jeu", Format.Clock(Alive(m)), Alive(m), Avg(Alive), Format.Clock),
        };
        var alive = Alive(m);
        MoreStats.ItemsSource = new Figure[]
        {
            new("Dégâts des armes", Format.N(m.WeaponDamage)),
            new("Dégâts aux structures", Format.N(m.StructureDamage)),
            new("Réanimations", $"{m.Revives}"),
            new("Distance parcourue", $"{m.DistanceKm.ToString("0.0", Format.Fr)} km"),
            new("Coffres ouverts, cassés", $"{m.ChestsOpened}, {m.ChestsBroken}"),
            new("Coffres de tes coéquipiers", m.Team.Count == 0 ? "—" : $"{m.TeamChests}"),
            new("Premier coffre", m.Chests.FirstOrDefault(c => c.T > 0) is { } first ? $"à {Format.Clock(first.T)}" : "—"),
            new("Rythme de fouille", alive > 60 ? $"{Format.D(m.MyChests / (alive / 60))} par minute" : "—"),
        };

        // Le déroulé suit le même filtre que la carte.
        var lines = new List<(double T, Line Line)>();
        if (_layer != MapView.Layer.Chests) lines.AddRange(m.Events.Select(e => (e.T, Describe(e))));
        if (_layer != MapView.Layer.Fights)
            lines.AddRange(m.Chests.Select((c, i) => (c.T, new Line(c.T > 0 ? Format.Clock(c.T) : "", c.Broken ? Res("Night") : Res("Loot"), Res("Loot"),
                c.Broken ? "Casse le coffre" : "Ouvre le coffre", $"n° {i + 1}", "", ""))));
        TimelineTitle.Text = _layer switch { MapView.Layer.Chests => "Déroulé des fouilles", MapView.Layer.Fights => "Déroulé des combats", _ => "Déroulé" };
        Timeline.ItemsSource = lines.Count > 0 ? lines.OrderBy(l => l.T).Select(l => l.Line).ToList()
            : [new Line("", Brushes.Transparent, Brushes.Transparent, "Rien d'enregistré pour toi ici dans cette partie.", "", "", "")];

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

    // ---------- Outils ----------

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

    // Capture : FortniteStats.exe --shot image.png [élément de la liste] [hauteur] [--loading] [--chests] [--anonymize]
    // L'élément 0 est la vue d'ensemble, 1 la page Carrière, 2 la page Coffres, puis les parties.
    // --overlay capture le panneau affiché par-dessus le jeu, --compact dans sa forme fine.
    // --chests filtre la partie sur ses coffres ; --lifetime montre la carrière au lieu de la saison  ; --season=<n> filtre une saison ; --current remontre la saison sur la page Carrière.
    async Task Screenshot()
    {
        var all = Environment.GetCommandLineArgs();
        var args = all.Where(a => !a.StartsWith("--") || a == "--shot").ToArray();
        if (args.Length < 3 || args[1] != "--shot") return;
        if (all.Contains("--chests")) LayerChests.IsChecked = true;
        if (all.FirstOrDefault(a => a.StartsWith("--season=")) is { } only) { _season = int.Parse(only[9..]); Populate(); }
        if (all.Contains("--lifetime")) WindowLifetime.IsChecked = true;
        if (args.Length >= 4 && int.Parse(args[3]) is var index)
        {
            if (index < 3) Pages.SelectedIndex = index;
            else Nav.SelectedIndex = index - 3;
        }
        if (CareerPage.Visibility == Visibility.Visible) await ShowCareer();
        if (args.Length >= 5) Height = int.Parse(args[4]);
        if (all.Contains("--wide")) { WindowState = WindowState.Maximized; await Task.Delay(300); }
        if (all.Contains("--overlay"))
        {
            if (all.Contains("--compact")) { _career.OverlayCompact = true; _overlay.Apply(); }   // sans l'enregistrer
            _overlay.Show();
        }
        if (all.Contains("--loading") && _items.FirstOrDefault(i => i.Match.Complete) is { } sample) ShowProgress(new Library.Step(23, 38, sample.Match));
        await MapView.EnsureIsland(_complete.Count > 0 ? _complete.Max(m => m.Season) : 0);
        await LoadSkins();
        if (all.FirstOrDefault(a => a.StartsWith("--scroll=")) is { } scroll) { UpdateLayout(); Scroll.ScrollToVerticalOffset(double.Parse(scroll[9..])); }
        Map.InvalidateVisual();
        ChestMap.InvalidateVisual();
        await Dispatcher.InvokeAsync(UpdateLayout, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await Task.Delay(800);
        if (all.Contains("--current")) { WindowSeason.IsChecked = true; await Task.Delay(300); }   // une fois les stats arrivées
        var target = all.Contains("--overlay") ? (FrameworkElement)_overlay.Content : Root;
        var bmp = new RenderTargetBitmap((int)target.ActualWidth, (int)target.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(target);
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

/// Regroupe la liste par jour ; les pages restent en tête, sans titre de groupe.
public class DayGroup : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => value is MatchItem m ? m.Day : "";
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}
