using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FortniteStats;

/// Vue du dessus d'une partie : l'île, les zones de tempête, le trajet, les combats et les coffres.
public class MapView : FrameworkElement
{
    // Images de l'île publiées par fortnite-api.com (2048 px) et leur calage : pixel = K × coordonnée du jeu + décalage.
    // Calé sur les lieux nommés de la saison 43 ; vérifié sur ceux de la saison 44 (écart moyen de 1,4 px).
    // L'adresse ne sert que la carte du moment : chaque saison garde son image sur le disque, celles d'avant ne se retéléchargent pas.
    // ponytail: à chaque nouvelle carte, vérifier le calage puis changer CurrentSeason.
    const int CurrentSeason = 44;
    const double K = 0.0066082, OffX = 978.36, OffY = 1017.17;
    const string IslandUrl = "https://fortnite-api.com/images/map.png";
    static readonly DateTime Season44 = new(2026, 12, 6);
    static readonly System.Collections.Concurrent.ConcurrentDictionary<int, BitmapImage> Islands = new();   // écrit hors interface, lu au dessin
    static Task? _loading;

    static string IslandFile(int season) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FortniteStats", $"island-{season}.png");

    static BitmapImage Read(string file)
    {
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.UriSource = new Uri(file);
        img.EndInit();
        img.Freeze();
        return img;
    }

    /// Charge les îles gardées et télécharge celle de la saison actuelle. Sans image, la carte reste un simple quadrillage.
    /// latest : la saison la plus récente jouée ; au-delà de CurrentSeason, l'adresse sert une carte que l'app ne sait pas placer.
    public static Task EnsureIsland(int latest) => _loading ??= Task.Run(async () =>
    {
        try
        {
            var old = IslandFile(43);
            // La 1.4 rangeait sous « 43 » la carte du moment : écrite après la sortie de la 44, ce n'est pas la bonne.
            if (File.Exists(old) && File.GetLastWriteTime(old) < Season44) Islands[43] = Read(old);

            var current = IslandFile(CurrentSeason);
            if (!File.Exists(current) && latest <= CurrentSeason)
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
                var bytes = await http.GetByteArrayAsync(IslandUrl);
                Directory.CreateDirectory(Path.GetDirectoryName(current)!);
                await File.WriteAllBytesAsync(current + ".tmp", bytes);
                File.Move(current + ".tmp", current, true);
            }
            if (File.Exists(current)) Islands[CurrentSeason] = Read(current);
        }
        catch (Exception) { _loading = null; }   // nouvel essai au prochain affichage
    });

    public enum Layer { All, Fights, Chests }

    record Marker(Point At, string Tip);

    Match? _match;
    readonly List<Marker> _markers = [];
    readonly ToolTip _tip = new() { Placement = PlacementMode.Relative };

    IReadOnlyList<Spot> _spots = [];
    int _season;
    Layer _layer;

    public Match? Match { get => _match; set { _match = value; _spots = []; InvalidateVisual(); } }

    /// Ce que la carte montre : tout, les combats seuls, ou les coffres seuls, numérotés dans l'ordre de fouille.
    public Layer Show { get => _layer; set { _layer = value; InvalidateVisual(); } }

    /// Tous les coffres de plusieurs parties d'une même saison sur une carte.
    public void ShowSpots(IReadOnlyList<Spot> spots, int season)
    {
        _match = null;
        _spots = spots;
        _season = season;
        InvalidateVisual();
    }

    public MapView()
    {
        ToolTip = _tip;
        ToolTipService.SetIsEnabled(this, false);   // ouvert à la main, au survol d'un repère
        _tip.PlacementTarget = this;
    }

    static Brush B(string hex, double a = 1)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)) { Opacity = a };
        b.Freeze();
        return b;
    }
    static Pen P(Brush b, double w)
    {
        var p = new Pen(b, w) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        p.Freeze();
        return p;
    }

    static readonly Brush Night = B("#15112A"), Panel = B("#1D1838"), Fg = B("#F5F2FF"), Gold = B("#FFC83D"),
        Hurt = B("#FF6B8B"), Loot = B("#46E0C2"), Veil = B("#15112A", 0.18), Swarm = B("#46E0C2", 0.45), Storm = B("#4A2499", 0.30);
    static readonly Pen Grid = P(B("#F5F2FF", 0.05), 1), Zone = P(B("#C9B0FF", 0.55), 1.5), LastZone = P(B("#C9B0FF"), 2.5),
        Halo = P(B("#15112A", 0.75), 6), Trail = P(Fg, 2.5), Ring = P(Night, 2.5), GoldPen = P(Gold, 2.5), HurtPen = P(Hurt, 2.5);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        _markers.Clear();
        dc.DrawRectangle(Panel, null, new Rect(0, 0, w, h));
        var m = _match;
        if ((m is null && _spots.Count == 0) || w < 10) return;

        var actions = m?.Events.Where(e => e.X != 0 || e.Y != 0).ToList() ?? [];
        var path = m?.Path ?? [];
        var chests = m?.Chests ?? _spots;
        var xs = new List<double>(); var ys = new List<double>();
        for (int i = 0; i + 1 < path.Length; i += 2) { xs.Add(path[i]); ys.Add(path[i + 1]); }
        foreach (var e in actions) { xs.Add(e.X); ys.Add(e.Y); }
        foreach (var c in chests) { xs.Add(c.X); ys.Add(c.Y); }
        if (xs.Count == 0) { Empty(dc, w, h); return; }

        // Cadre : toute l'action, avec une marge, au moins 250 m de côté.
        double cx = (xs.Min() + xs.Max()) / 2, cy = (ys.Min() + ys.Max()) / 2;
        double span = Math.Max(25_000, Math.Max(xs.Max() - xs.Min(), ys.Max() - ys.Min())) * 1.18;
        double scale = Math.Min(w, h) / span;
        Point S(double x, double y) => new(w / 2 + (x - cx) * scale, h / 2 + (y - cy) * scale);   // nord en haut

        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), 14, 14));
        if (Islands.GetValueOrDefault(m?.Season ?? _season) is { } island)
        {
            // Coin haut-gauche et taille de l'image, en coordonnées du jeu.
            var topLeft = S(-OffX / K, -OffY / K);
            var size = island.PixelWidth / K * scale;
            dc.DrawImage(island, new Rect(topLeft, new Size(size, size)));
            dc.DrawRectangle(Veil, null, new Rect(0, 0, w, h));
        }
        else
        {
            var step = new[] { 10_000, 20_000, 50_000, 100_000 }.First(s => span / s <= 10);
            for (var g = Math.Floor((cx - span) / step) * step; g < cx + span; g += step) dc.DrawLine(Grid, new(S(g, 0).X, 0), new(S(g, 0).X, h));
            for (var g = Math.Floor((cy - span) / step) * step; g < cy + span; g += step) dc.DrawLine(Grid, new(0, S(0, g).Y), new(w, S(0, g).Y));
        }

        // La tempête : tout ce qui est hors de la dernière zone est assombri.
        if (m is null)
        {
            // Vue de toutes les parties : un point translucide par coffre, les zones fréquentées ressortent d'elles-mêmes.
            foreach (var c in chests) dc.DrawEllipse(Swarm, null, S(c.X, c.Y), 4, 4);
            dc.Pop();
            return;
        }

        if (m.Zones.Count > 0)
        {
            var last = m.Zones[^1];
            var outside = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, w, h)),
                new EllipseGeometry(S(last.X, last.Y), last.R * scale, last.R * scale));
            dc.DrawGeometry(Storm, null, outside);
            foreach (var z in m.Zones) dc.DrawEllipse(null, z == last ? LastZone : Zone, S(z.X, z.Y), z.R * scale, z.R * scale);
        }

        if (m.Path.Length >= 4)
        {
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(S(m.Path[0], m.Path[1]), false, false);
                var pts = new List<Point>();
                for (int i = 2; i + 1 < m.Path.Length; i += 2) pts.Add(S(m.Path[i], m.Path[i + 1]));
                g.PolyLineTo(pts, true, true);
            }
            geo.Freeze();
            dc.DrawGeometry(null, Halo, geo);
            dc.DrawGeometry(null, Trail, geo);
            var jump = S(m.Path[0], m.Path[1]);
            dc.DrawEllipse(Night, P(Fg, 2.5), jump, 6, 6);
            _markers.Add(new(jump, "Saut du bus"));
        }

        for (int i = 0; i < (_layer == Layer.Fights ? 0 : m.Chests.Count); i++)
        {
            var c = m.Chests[i];
            var p = S(c.X, c.Y);
            var tip = $"{(c.T > 0 ? Format.Clock(c.T) + "  " : "")}Coffre n° {i + 1}, {(c.Broken ? "cassé" : "ouvert")}";
            if (_layer == Layer.Chests)
            {
                // Numéro dans l'ordre d'ouverture : on lit l'itinéraire de fouille.
                var n = new FormattedText($"{i + 1}", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), 10.5, c.Broken ? Loot : Night, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                var size = Math.Max(17, n.Width + 7);
                dc.DrawRoundedRectangle(c.Broken ? Night : Loot, P(Loot, 1.5), new Rect(p.X - size / 2, p.Y - 8.5, size, 17), 4, 4);
                dc.DrawText(n, new Point(p.X - n.Width / 2, p.Y - n.Height / 2));
            }
            else dc.DrawRoundedRectangle(c.Broken ? Night : Loot, P(Loot, 2), new Rect(p.X - 4.5, p.Y - 4.5, 9, 9), 2, 2);
            _markers.Add(new(p, tip));
        }

        foreach (var e in _layer == Layer.Chests ? [] : actions)
        {
            var mine = e.Kind is "knock" or "elim";
            if (!mine && e.Kind is not ("knocked" or "died")) continue;
            var p = S(e.X, e.Y);
            var full = e.Kind is "elim" or "died";
            dc.DrawEllipse(Night, null, p, 9, 9);
            dc.DrawEllipse(full ? (mine ? Gold : Hurt) : Night, mine ? GoldPen : HurtPen, p, 6, 6);
            _markers.Add(new(p, Describe(e)));
        }
        dc.Pop();
    }

    static void Empty(DrawingContext dc, double w, double h)
    {
        var text = new FormattedText("Aucune position enregistrée pour cette partie.", System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, new Typeface("Segoe UI"), 14, B("#A49CCB"), 1);
        dc.DrawText(text, new Point((w - text.Width) / 2, (h - text.Height) / 2));
    }

    public static string Describe(Event e) => $"{Format.Clock(e.T)}  " + e.Kind switch
    {
        "knock" => $"Met à terre {e.Other}",
        "elim" => $"Élimine {e.Other}",
        "knocked" => e.Other is null ? "Mis à terre" : $"Mis à terre par {e.Other}",
        _ => e.Other is null ? "Éliminé" : $"Éliminé par {e.Other}",
    } + (e.Weapon is null ? "" : $"\n{e.Weapon}{(e.Meters is double d ? $", à {d:0} m" : "")}");

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var at = e.GetPosition(this);
        var near = _markers.Where(m => (m.At - at).Length < 12).MinBy(m => (m.At - at).Length);
        Cursor = near is null ? null : Cursors.Hand;
        if (near is null) { _tip.IsOpen = false; return; }
        _tip.Content = near.Tip;
        _tip.HorizontalOffset = near.At.X + 14;
        _tip.VerticalOffset = near.At.Y + 10;
        _tip.IsOpen = true;
    }

    protected override void OnMouseLeave(MouseEventArgs e) => _tip.IsOpen = false;
}
