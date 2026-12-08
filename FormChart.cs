using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace FortniteStats;

/// Note chaque partie sur 100, en la comparant à tes autres parties.
public static class Perf
{
    // La place compte pour la part des joueurs survécus ; les autres critères, pour leur rang dans ton historique.
    static readonly (Func<Match, double> Value, double Weight)[] Criteria =
    [
        (m => 1 - (m.Placement!.Value - 1.0) / Math.Max(1, m.Players!.Value - 1), 0.35),
        (m => m.Kills, 0.25),
        (m => m.Assists, 0.10),
        (m => m.DamageToPlayers, 0.25),
        (m => m.MyChests, 0.05),
    ];

    /// Pour chaque partie : la note de chaque critère de 0 (ta pire partie) à 1 (ta meilleure), puis la note sur 100.
    /// Ordre des critères : place, élims, assists, dégâts, coffres.
    public static Dictionary<Match, (double[] Notes, double Score)> Rate(IReadOnlyList<Match> all)
    {
        var sorted = Criteria.Select(c => all.Select(c.Value).Order().ToArray()).ToArray();
        return all.ToDictionary(m => m, m =>
        {
            var notes = Criteria.Select((c, i) => i == 0 ? c.Value(m) : Rank(sorted[i], c.Value(m))).ToArray();
            return (notes, 100 * Criteria.Select((c, i) => notes[i] * c.Weight).Sum());
        });
    }

    // Rang centile : part des parties en dessous, les égalités comptant pour moitié.
    static double Rank(double[] sorted, double v)
    {
        if (sorted.Length < 2) return 0.5;
        int below = 0, equal = 0;
        foreach (var x in sorted) { if (x < v) below++; else if (x == v) equal++; }
        if (equal == sorted.Length) return 0.5;
        return (below + (equal - 1) / 2.0) / (sorted.Length - 1);
    }
}

/// Une valeur par partie, de la plus ancienne à la plus récente : chaque partie en point, la moyenne sur 5 parties en trait,
/// ta moyenne en pointillé. Survol : le détail ; clic : ouvre la partie.
public class FormChart : FrameworkElement
{
    public const int MaxMatches = 60;
    const double LabelW = 76, CurveH = 130, AxisH = 26;

    List<Match> _matches = [];
    Dictionary<Match, (double[] Notes, double Score)> _rates = [];
    bool _chests;
    int _hover = -1;
    readonly ToolTip _tip = new() { Placement = PlacementMode.Relative };

    public event Action<Match>? MatchClicked;

    public FormChart()
    {
        Height = CurveH + AxisH;
        ToolTip = _tip;
        ToolTipService.SetIsEnabled(this, false);
        _tip.PlacementTarget = this;
        Cursor = Cursors.Hand;
    }

    /// Les parties complètes, de la plus récente à la plus ancienne ; chests : la courbe compte les coffres au lieu de la note.
    public void Set(IReadOnlyList<Match> all, Dictionary<Match, (double[] Notes, double Score)> rates, bool chests)
    {
        _chests = chests;
        _rates = rates;
        _matches = all.Take(MaxMatches).Reverse().ToList();
        InvalidateVisual();
    }

    static Brush B(string hex, double a = 1) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)) { Opacity = a }; b.Freeze(); return b; }
    static Pen P(Brush b, double w, bool dash = false)
    {
        var p = new Pen(b, w) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (dash) p.DashStyle = new DashStyle([3, 3], 0);
        p.Freeze();
        return p;
    }

    static readonly Brush Fg = B("#F5F2FF"), Muted = B("#A49CCB"), Gold = B("#FFC83D"), Night = B("#15112A"),
        Loot = B("#46E0C2"), Hover = B("#F5F2FF", 0.06);
    static readonly Pen GridPen = P(B("#F5F2FF", 0.07), 1), NotePen = P(B("#9B6BFF"), 3), ChestPen = P(B("#2C7F72"), 3),
        MeanPen = P(B("#A49CCB", 0.6), 1, true), DotPen = P(Night, 2);
    static readonly Color Low = (Color)ColorConverter.ConvertFromString("#2A2350"), High = (Color)ColorConverter.ConvertFromString("#C9B0FF");

    /// Couleur d'une case du tableau : du violet sombre (ta pire partie) au lilas clair (ta meilleure).
    public static Brush Ramp(double t)
    {
        t = Math.Clamp(t, 0, 1);
        var b = new SolidColorBrush(Color.FromRgb((byte)(Low.R + (High.R - Low.R) * t), (byte)(Low.G + (High.G - Low.G) * t), (byte)(Low.B + (High.B - Low.B) * t)));
        b.Freeze();
        return b;
    }

    FormattedText Text(string s, double size, Brush brush) => new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
        new Typeface((FontFamily)Application.Current.FindResource("Body"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
        size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    double ColW => _matches.Count == 0 ? 0 : (ActualWidth - LabelW) / _matches.Count;
    double ColX(int i) => LabelW + i * ColW;
    double Value(Match m) => _chests ? m.MyChests : _rates[m].Score;

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));   // tout le contrôle réagit à la souris
        if (_matches.Count == 0 || ActualWidth <= LabelW) return;
        double cw = ColW;

        if (_hover >= 0) dc.DrawRoundedRectangle(Hover, null, new Rect(ColX(_hover), 0, cw, CurveH), 4, 4);

        double top = _chests ? NiceMax(_matches.Max(m => m.MyChests)) : 100;
        double Y(double v) => 8 + (CurveH - 16) * (1 - v / top);
        foreach (var g in new[] { 0, 0.5, 1 })
        {
            var y = Y(top * g);
            dc.DrawLine(GridPen, new Point(LabelW, y), new Point(ActualWidth, y));
            var t = Text(Format.N(top * g), 12, Muted);
            dc.DrawText(t, new Point(LabelW - 10 - t.Width, y - t.Height / 2));
        }
        var title = Text(_chests ? "coffres" : "note", 12, Muted);
        dc.DrawText(title, new Point(0, Y(top) - title.Height / 2));

        var mean = _matches.Average(Value);
        dc.DrawLine(MeanPen, new Point(LabelW, Y(mean)), new Point(ActualWidth, Y(mean)));

        var pts = _matches.Select((m, i) => new Point(ColX(i) + cw / 2, Y(Value(m)))).ToList();
        var avg = _matches.Select((m, i) => new Point(pts[i].X, Y(_matches.Skip(Math.Max(0, i - 4)).Take(Math.Min(5, i + 1)).Average(Value)))).ToList();
        if (avg.Count > 1)
        {
            var geo = new StreamGeometry();
            using (var g = geo.Open()) { g.BeginFigure(avg[0], false, false); g.PolyLineTo(avg.Skip(1).ToList(), true, true); }
            geo.Freeze();
            dc.DrawGeometry(null, _chests ? ChestPen : NotePen, geo);
        }
        double r = Math.Clamp(cw / 4, 2.5, 4.5);
        for (int i = 0; i < pts.Count; i++)
        {
            var fill = _chests ? Loot : _matches[i].Placement == 1 ? Gold : Fg;
            var size = i == _hover ? r + 1.5 : r;
            dc.DrawEllipse(fill, DotPen, pts[i], size, size);
        }

        // Axe du temps : le jour, chaque fois qu'il change et qu'il y a la place.
        double ya = CurveH + 6, lastX = double.NegativeInfinity;
        for (int i = 0; i < _matches.Count; i++)
        {
            if (i > 0 && _matches[i].Date.Date == _matches[i - 1].Date.Date) continue;
            var t = Text(_matches[i].Date.ToString("d MMM", Format.Fr), 12, Muted);
            var x = ColX(i) + 1;
            if (x - lastX < t.Width + 14 || x + t.Width > ActualWidth) continue;
            dc.DrawLine(GridPen, new Point(x, ya - 4), new Point(x, ya + 2));
            dc.DrawText(t, new Point(x, ya));
            lastX = x;
        }
    }

    static double NiceMax(double v)
    {
        if (v <= 4) return 4;
        var step = v <= 20 ? 5 : v <= 60 ? 10 : 25;
        return Math.Ceiling(v / step) * step;
    }

    int Hit(Point at) => at.X < LabelW || _matches.Count == 0 || at.Y > CurveH ? -1
        : Math.Clamp((int)((at.X - LabelW) / ColW), 0, _matches.Count - 1);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var at = e.GetPosition(this);
        var i = Hit(at);
        if (i != _hover) { _hover = i; InvalidateVisual(); }
        if (i < 0) { _tip.IsOpen = false; return; }
        _tip.Content = Format.Summary(_matches[i], _rates[_matches[i]].Score) + "\nClique pour ouvrir la partie.";
        _tip.HorizontalOffset = Math.Min(ColX(i) + ColW + 8, ActualWidth - 40);
        _tip.VerticalOffset = at.Y + 12;
        _tip.IsOpen = true;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _tip.IsOpen = false;
        if (_hover >= 0) { _hover = -1; InvalidateVisual(); }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        var i = Hit(e.GetPosition(this));
        if (i >= 0) { _tip.IsOpen = false; MatchClicked?.Invoke(_matches[i]); }
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info) { base.OnRenderSizeChanged(info); InvalidateVisual(); }
}
