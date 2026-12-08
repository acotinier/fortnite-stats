using System.Windows;
using System.Windows.Controls;

namespace FortniteStats;

public record CareerRow(string Name, string Matches, string Wins, string WinText, GridLength WinBar, GridLength WinRest,
    string TopText, GridLength TopBar, GridLength TopRest, string Kills, string KillsPerMatch, string Kd, string Time, string Tip);
public record CompareRow(string Label, string Official, string Replays);

/// Page Carrière : les stats officielles de fortnite-api.com, avec le pseudo lu dans les replays.
public partial class MainWindow
{
    readonly Career.Settings _career = Career.Settings.Load();
    readonly Dictionary<bool, Career.Data> _careerData = [];   // true : la saison, false : toute la carrière
    bool _careerBusy, _careerEditing;

    string? CareerKey => Career.BundledKey ?? _career.ApiKey;
    string? CareerPlayer => _career.Player ?? _complete.FirstOrDefault(m => m.Name is not null)?.Name;
    bool CareerOn => !string.IsNullOrWhiteSpace(CareerKey) && !string.IsNullOrWhiteSpace(CareerPlayer);
    string CareerSub() => CareerOn ? "" : "à activer";

    async Task ShowCareer(bool reload = false)
    {
        var setup = !CareerOn || _careerEditing;
        CareerSetup.Visibility = setup ? Visibility.Visible : Visibility.Collapsed;
        CareerBody.Visibility = setup ? Visibility.Collapsed : Visibility.Visible;
        // Avec la clé de l'app, il n'y a que le pseudo à choisir.
        KeyArea.Visibility = GetKeyButton.Visibility = CareerOffButton.Visibility =
            Career.BundledKey is null ? Visibility.Visible : Visibility.Collapsed;
        if (setup)
        {
            PlayerBox.Text = CareerPlayer ?? "";
            if (_careerEditing) KeyBox.Password = _career.ApiKey ?? "";
            return;
        }

        if (reload) _careerData.Clear();
        if (_careerData.Count < 2 && !_careerBusy)
        {
            _careerBusy = true;
            CareerRefresh.IsEnabled = false;
            CareerStats.Visibility = Visibility.Collapsed;
            CareerStatus.Foreground = Res("Muted");
            CareerStatus.Text = "Lecture de tes statistiques sur fortnite-api.com…";
            try
            {
                await FetchCareer(CareerKey!, CareerPlayer!);
            }
            catch (Career.Problem problem)
            {
                CareerStatus.Foreground = Res("Hurt");
                CareerStatus.Text = problem.Message;
                return;
            }
            finally
            {
                _careerBusy = false;
                CareerRefresh.IsEnabled = true;
            }
        }
        RenderCareer();
    }

    async Task FetchCareer(string key, string player)
    {
        var season = Career.Fetch(key, player, season: true);
        var lifetime = Career.Fetch(key, player, season: false);
        await Task.WhenAll(season, lifetime);
        var all = lifetime.Result ?? throw new Career.Problem($"fortnite-api.com ne compte encore aucune partie pour « {player} ».");
        _careerData[false] = all;
        // Saison sans données officielles : page vide pour elle, et on montre la carrière.
        _careerData[true] = season.Result ?? all with { Stats = new(null, null, null, null) };
        if (season.Result is null) WindowLifetime.IsChecked = true;
    }

    // Les parties de la saison la plus récente dont l'app a le replay.
    List<Match> SeasonReplays() => _complete.Count == 0 ? [] : _complete.Where(m => m.Season == _complete.Max(x => x.Season)).ToList();

    void RenderCareer()
    {
        var season = WindowSeason.IsChecked == true;
        if (!_careerData.TryGetValue(season, out var data)) return;
        var stats = data.Stats;

        // Un appareil jamais utilisé n'a pas de stats : on ne propose pas de le choisir.
        InputKeyboard.IsEnabled = stats.KeyboardMouse?.Overall is not null;
        InputGamepad.IsEnabled = stats.Gamepad?.Overall is not null;
        InputTouch.IsEnabled = stats.Touch?.Overall is not null;
        foreach (var r in new[] { InputKeyboard, InputGamepad, InputTouch })
            if (r.IsChecked == true && !r.IsEnabled) InputAll.IsChecked = true;
        var (device, platform) = InputKeyboard.IsChecked == true ? ("au clavier et à la souris", stats.KeyboardMouse)
            : InputGamepad.IsChecked == true ? ("à la manette", stats.Gamepad)
            : InputTouch.IsChecked == true ? ("en tactile", stats.Touch)
            : ("tous appareils confondus", stats.All);

        CareerWho.Text = Environment.GetCommandLineArgs().Contains("--anonymize") ? "MonPseudo" : data.Account.Name;
        if (data.BattlePass is { } pass)
        {
            CareerPass.Text = $"Passe de combat niveau {pass.Level}, {pass.Progress} % du niveau suivant";
            PassDone.Width = new GridLength(pass.Progress + 0.001, GridUnitType.Star);
            PassLeft.Width = new GridLength(100 - pass.Progress + 0.001, GridUnitType.Star);
        }

        var all = platform?.Overall;
        CareerStats.Visibility = all is null || all.Matches == 0 ? Visibility.Collapsed : Visibility.Visible;
        CareerStatus.Foreground = Res("Muted");
        var noSeason = _careerData.GetValueOrDefault(true)?.Stats.All is null;   // rien d'officiel pour la saison
        var recent = SeasonReplays();
        var fromReplays = recent.Count == 0 ? "" : $" D'après tes replays de la saison {recent[0].Season} : {Format.Plural(recent.Count, "partie", "parties")}, "
            + $"{Format.Plural(recent.Count(m => m.Placement == 1), "victoire", "victoires")}, {Format.Plural(recent.Sum(m => m.Kills), "élimination", "éliminations")}.";
        CareerStatus.Text = all is null || all.Matches == 0
            ? season && noSeason
                ? "fortnite-api.com ne compte encore aucune partie pour la saison en cours." + fromReplays
                : $"Aucune partie {device} {(season ? "cette saison" : "sur ton compte")}."
            : (noSeason ? "Rien d'officiel pour la saison en cours, voici donc ta carrière. " : "") + $"{(season ? "La saison en cours" : "Toute ta carrière")}, {device}. Dernière partie comptée le {all.LastModified.ToLocalTime().ToString("d MMMM à HH:mm", Format.Fr)}."
              // Une partie dure plus de 4 minutes : en dessous, Epic n'a pas compté le temps de toutes les saisons.
              + (Per(all.MinutesPlayed, all.Matches) < 4 ? " Le temps de jeu des anciennes saisons n'est pas compté par Epic : il est sous-estimé." : "");
        if (all is null || all.Matches == 0) return;

        string Pct(double v) => v.ToString("P1", Format.Fr);
        double Per(double v, long n) => n > 0 ? v / n : 0;
        string Hours(long minutes) => minutes < 60 ? $"{minutes} min" : $"{minutes / 60} h {minutes % 60:00}";
        CareerFigures.ItemsSource = new Figure[]
        {
            new("parties", Format.N(all.Matches)),
            new("victoires", Format.N(all.Wins), $"{Pct(Per(all.Wins, all.Matches))} des parties"),
            new("éliminations", Format.N(all.Kills)),
            new("élims par partie", Format.D(Per(all.Kills, all.Matches), 2)),
            new("élims par mort", Format.D(Per(all.Kills, Math.Max(1, all.Deaths)), 2), $"{Format.Plural((int)all.Deaths, "mort", "morts")}"),
            new("temps de jeu", Hours(all.MinutesPlayed), $"{Format.D(Per(all.MinutesPlayed, all.Matches))} min par partie"),
            new("joueurs survécus", Format.N(all.PlayersOutlived), $"{Format.D(Per(all.PlayersOutlived, all.Matches))} par partie"),
            new("score par partie", Format.N(Per(all.Score, all.Matches))),
        };

        GridLength Star(double v) => new(v + 0.001, GridUnitType.Star);
        var modes = new (string Name, Career.Mode? Mode)[]
        {
            ("Solo", platform!.Solo), ("Duo", platform.Duo), ("Trio", platform.Trio),
            ("Trio et escouade", platform.Squad), ("Modes temporaires", platform.Ltm),
        };
        CareerModes.ItemsSource = modes.Where(x => x.Mode is { Matches: > 0 }).Select(x =>
        {
            var m = x.Mode!;
            double wins = Per(m.Wins, m.Matches);
            var (label, count) = Career.Top(x.Name, m);
            var hasTop = x.Name != "Modes temporaires";
            double top = hasTop ? Per(count, m.Matches) : 0;
            return new CareerRow(x.Name, Format.N(m.Matches), Format.N(m.Wins), Pct(wins), Star(wins), Star(1 - wins),
                hasTop ? $"{label} : {top.ToString("P0", Format.Fr)}" : "—", Star(top), Star(1 - top),
                Format.N(m.Kills), Format.D(Per(m.Kills, m.Matches), 2), Format.D(Per(m.Kills, Math.Max(1, m.Deaths)), 2), Hours(m.MinutesPlayed),
                $"{x.Name} : {Format.Plural((int)m.Matches, "partie", "parties")}, {Format.Plural((int)m.Wins, "victoire", "victoires")}\n"
                + $"{Format.N(m.Kills)} éliminations pour {Format.Plural((int)m.Deaths, "mort", "morts")}\n"
                + $"{Format.N(m.PlayersOutlived)} joueurs survécus, score moyen {Format.N(Per(m.Score, m.Matches))}");
        }).ToList();

        // Comparaison : la saison complète face aux parties de la saison dont l'app a le replay.
        var replays = recent;
        CompareBlock.Visibility = season && replays.Count > 0 && platform == stats.All ? Visibility.Visible : Visibility.Collapsed;
        if (CompareBlock.Visibility != Visibility.Visible) return;
        var deaths = replays.Count(m => m.Placement != 1);
        CompareCaption.Text = $"L'app a le replay de {replays.Count} de tes {Format.N(all.Matches)} parties de la saison ({Per(replays.Count, all.Matches).ToString("P0", Format.Fr)}). "
            + "Les comparer montre si tes replays donnent une image fidèle de ta saison.";
        Compare.ItemsSource = new CompareRow[]
        {
            new("Parties", Format.N(all.Matches), Format.N(replays.Count)),
            new("Part de victoires", Pct(Per(all.Wins, all.Matches)), Pct(Per(replays.Count(m => m.Placement == 1), replays.Count))),
            new("Élims par partie", Format.D(Per(all.Kills, all.Matches), 2), Format.D(replays.Average(m => m.Kills), 2)),
            new("Élims par mort", Format.D(Per(all.Kills, Math.Max(1, all.Deaths)), 2), Format.D(Per(replays.Sum(m => m.Kills), Math.Max(1, deaths)), 2)),
            new("Minutes par partie", Format.D(Per(all.MinutesPlayed, all.Matches)), Format.D(replays.Average(m => (m.DeathT ?? m.DurationMs / 1000.0) / 60))),
        };
    }

    async void OnActivate(object sender, RoutedEventArgs e)
    {
        var player = PlayerBox.Text.Trim();
        var key = Career.BundledKey ?? KeyBox.Password.Trim();
        if (player.Length == 0 || key.Length == 0) { SetupError.Text = Career.BundledKey is null ? "Renseigne ton pseudo Epic et ta clé API." : "Renseigne ton pseudo Epic."; return; }
        ActivateButton.IsEnabled = false;
        SetupError.Text = "";
        try
        {
            // On vérifie la clé et le pseudo avant de les enregistrer.
            await FetchCareer(key, player);
            if (Career.BundledKey is null) _career.ApiKey = key;
            _career.Player = _careerData[false].Account.Name;
            _career.Save();
            _careerEditing = false;
            KeyBox.Password = "";
            Populate();   // met à jour la colonne de gauche ; la page Carrière reste ouverte
        }
        catch (Career.Problem problem) { SetupError.Text = problem.Message; }
        finally { ActivateButton.IsEnabled = true; }
    }

    void OnGetKey(object sender, RoutedEventArgs e) => Updater.OpenPage("https://dash.fortnite-api.com/account");
    void OnCareerFilter(object sender, RoutedEventArgs e) { if (IsInitialized && CareerBody is not null) RenderCareer(); }
    async void OnCareerRefresh(object sender, RoutedEventArgs e) => await ShowCareer(reload: true);
    async void OnCareerEdit(object sender, RoutedEventArgs e) { _careerEditing = true; await ShowCareer(); }

    void OnCareerOff(object sender, RoutedEventArgs e)
    {
        _career.ApiKey = null;
        _career.Save();
        _careerData.Clear();
        Populate();
    }
}
