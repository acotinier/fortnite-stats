using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace FortniteStats;

/// Une ligne de la carte de forme : un critère, sa valeur affichée et sa note de 0 à 1 dans ton historique.
public record Criterion(string Name, Func<Match, double> Value, Func<Match, string> Text, double Weight, double ChestWeight);

/// Note chaque partie sur plusieurs critères, en la comparant à tes autres parties.
public static class Perf
{
    // La place se note par la part des joueurs que tu as survécus ; les autres critères, par leur rang dans ton historique.
    public static readonly Criterion[] Criteria =
    [
        new("Place", m => 1 - (m.Placement!.Value - 1.0) / Math.Max(1, m.Players!.Value - 1), m => $"#{m.Placement}", 0.30, 0.15),
        new("Élims", m => m.Kills, m => $"{m.Kills}", 0.20, 0.10),
        new("Assists", m => m.Assists, m => $"{m.Assists}", 0.10, 0.05),
        new("Dégâts", m => m.DamageToPlayers, m => Format.N(m.DamageToPlayers), 0.20, 0.10),
        new("Coffres", m => m.MyChests, m => $"{m.MyChests}", 0.20, 0.60),
    ];

    /// Note de chaque critère, de 0 (ta pire partie) à 1 (ta meilleure), puis la note globale sur 100.
    public static Dictionary<Match, (double[] Notes, double Score)> Rate(IReadOnlyList<Match> all, bool chests)
    {
        var sorted = Criteria.Select(c => all.Select(c.Value).Order().ToArray()).ToArray();
        return all.ToDictionary(m => m, m =>
        {
            var notes = Criteria.Select((c, i) => i == 0 ? c.Value(m) : Rank(sorted[i], c.Value(m))).ToArray();
            var score = Criteria.Select((c, i) => notes[i] * (chests ? c.ChestWeight : c.Weight)).Sum();
            return (notes, score * 100);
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

/// Ta forme, partie après partie : une courbe (note globale, ou coffres en mode coffres) et, dessous,
/// une case par critère et par partie, d'autant plus claire que la partie est bonne sur ce critère.
public class FormChart : FrameworkElement
{
    public const int MaxMatches = 60;
    const double LabelW = 76, RowH = 22, RowGap = 4, AxisH = 26;

    /// Courbe seule, sans la grille de critères : le tableau des parties prend le relais.
    public bool Compact { get; set; }
    double CurveH => Compact ? 120 : 150;
    double Gap => Compact ? 4 : 26;

    List<Match> _matches = [];
    Dictionary<Match, (double[] Notes, double Score)> _rates = [];
    bool _chests;
    int _hover = -1;
    readonly ToolTip _tip = new() { Placement = PlacementMode.Relative };

    public event Action<Match>? MatchClicked;

    public FormChart()
    {
        ToolTip = _tip;
        ToolTipService.SetIsEnabled(this, false);
        _tip.PlacementTarget = this;
        Cursor = Cursors.Hand;
    }

    /// Les parties complètes, de la plus récente à la plus ancienne (ordre de l'historique).
    public void Set(IReadOnlyList<Match> all, bool chests)
    {
        _chests = chests;
        _rates = Perf.Rate(all, chests);
        _matches = all.Take(MaxMatches).Reverse().ToList();
        Height = CurveH + Gap + Rows.Length * (RowH + RowGap) + AxisH;
        InvalidateVisual();
    }

    // En mode coffres, les coffres passent en tête.
    Criterion[] Rows => Compact ? [] : _chests ? [Perf.Criteria[4], .. Perf.Criteria[..4]] : Perf.Criteria;
    int IndexOf(Criterion c) => Array.IndexOf(Perf.Criteria, c);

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
    static readonly Pen GridPen = P(B("#F5F2FF", 0.07), 1), AvgPen = P(B("#9B6BFF"), 3), MeanPen = P(B("#A49CCB", 0.6), 1, true),
        DotPen = P(Night, 2);
    static readonly Color Low = (Color)ColorConverter.ConvertFromString("#2A2350"), High = (Color)ColorConverter.ConvertFromString("#C9B0FF");

    /// Couleur d'une case : du violet sombre (ta pire partie) au lilas clair (ta meilleure).
    public static Brush Ramp(double t)
    {
        t = Math.Clamp(t, 0, 1);
        var b = new SolidColorBrush(Color.FromRgb((byte)(Low.R + (High.R - Low.R) * t), (byte)(Low.G + (High.G - Low.G) * t), (byte)(Low.B + (High.B - Low.B) * t)));
        b.Freeze();
        return b;
    }

    FormattedText Text(string s, double size, Brush brush, bool bold = false) => new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
        new Typeface((FontFamily)Application.Current.FindResource("Body"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
        size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    double ColW => _matches.Count == 0 ? 0 : (ActualWidth - LabelW) / _matches.Count;
    double ColX(int i) => LabelW + i * ColW;
    double Curve(Match m) => _chests ? m.MyChests : _rates[m].Score;

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));   // tout le contrôle réagit à la souris
        if (_matches.Count == 0 || ActualWidth <= LabelW) return;
        double cw = ColW;

        if (_hover >= 0) dc.DrawRoundedRectangle(Hover, null, new Rect(ColX(_hover), -6, cw, ActualHeight - AxisH + 10), 4, 4);

        // Courbe : chaque partie en point, la moyenne glissante sur 5 parties en trait.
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

        var mean = _matches.Average(Curve);
        dc.DrawLine(MeanPen, new Point(LabelW, Y(mean)), new Point(ActualWidth, Y(mean)));

        var pts = _matches.Select((m, i) => new Point(ColX(i) + cw / 2, Y(Curve(m)))).ToList();
        var avg = _matches.Select((m, i) => new Point(pts[i].X, Y(_matches.Skip(Math.Max(0, i - 4)).Take(Math.Min(5, i + 1)).Average(Curve)))).ToList();
        if (avg.Count > 1)
        {
            var geo = new StreamGeometry();
            using (var g = geo.Open()) { g.BeginFigure(avg[0], false, false); g.PolyLineTo(avg.Skip(1).ToList(), true, true); }
            geo.Freeze();
            dc.DrawGeometry(null, AvgPen, geo);
        }
        double r = Math.Clamp(cw / 4, 2.5, 4.5);
        for (int i = 0; i < pts.Count; i++)
        {
            var m = _matches[i];
            var fill = _chests ? Loot : m.Placement == 1 ? Gold : Fg;
            dc.DrawEllipse(fill, DotPen, pts[i], i == _hover ? r + 1.5 : r, i == _hover ? r + 1.5 : r);
        }

        // Grille de critères.
        double y0 = CurveH + Gap;
        var rows = Rows;
        for (int k = 0; k < rows.Length; k++)
        {
            double y = y0 + k * (RowH + RowGap);
            var label = Text(rows[k].Name, 13, _chests && k == 0 ? Loot : Muted, _chests && k == 0);
            dc.DrawText(label, new Point(0, y + (RowH - label.Height) / 2));
            int c = IndexOf(rows[k]);
            for (int i = 0; i < _matches.Count; i++)
            {
                var m = _matches[i];
                var fill = c == 0 && m.Placement == 1 ? Gold : Ramp(_rates[m].Notes[c]);
                var cell = new Rect(ColX(i) + 1, y, Math.Max(1, cw - 2), RowH);
                dc.DrawRoundedRectangle(fill, null, cell, 3, 3);
                if (cw >= 26)
                {
                    var v = Text(rows[k].Text(m), 11, _rates[m].Notes[c] > 0.55 || (c == 0 && m.Placement == 1) ? Night : Fg);
                    if (v.Width < cw - 4) dc.DrawText(v, new Point(cell.X + (cell.Width - v.Width) / 2, y + (RowH - v.Height) / 2));
                }
            }
        }

        // Axe du temps : le jour, chaque fois qu'il change et qu'il y a la place.
        double ya = y0 + rows.Length * (RowH + RowGap) + 6, lastX = double.NegativeInfinity;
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

    int Hit(Point at) => at.X < LabelW || _matches.Count == 0 || at.Y > ActualHeight - AxisH ? -1
        : Math.Clamp((int)((at.X - LabelW) / ColW), 0, _matches.Count - 1);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var at = e.GetPosition(this);
        var i = Hit(at);
        if (i != _hover) { _hover = i; InvalidateVisual(); }
        if (i < 0) { _tip.IsOpen = false; return; }
        var m = _matches[i];
        var (_, score) = _rates[m];
        _tip.Content = $"{Format.Cap(m.Date.ToString("dddd d MMMM, HH:mm", Format.Fr))}  ·  {Format.Mode(m.Playlist)}\n"
            + $"{Format.Place(m)}  ·  note {score:0}/100\n"
            + $"{Format.Plural(m.Kills, "élim", "élims")}  ·  {Format.Plural(m.Assists, "assist", "assists")}  ·  {Format.N(m.DamageToPlayers)} dégâts\n"
            + $"{Format.Plural(m.MyChests, "coffre", "coffres")} ({m.ChestsOpened} ouverts, {m.ChestsBroken} cassés)"
            + (m.Team.Count > 0 ? $"  ·  équipe {m.TeamChests}" : "")
            + "\nClique pour ouvrir la partie.";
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

/// Anneau de progression vers l'objectif du jour.
public class Ring : FrameworkElement
{
    double _value;
    public double Value { get => _value; set { _value = Math.Clamp(value, 0, 1); InvalidateVisual(); } }

    static readonly Pen Track = Freeze(new Pen(new SolidColorBrush(Color.FromRgb(0x2A, 0x23, 0x50)), 18));
    static readonly Pen Fill = Freeze(new Pen(new SolidColorBrush(Color.FromRgb(0x46, 0xE0, 0xC2)), 18) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
    static Pen Freeze(Pen p) { p.Freeze(); return p; }

    protected override void OnRender(DrawingContext dc)
    {
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        var r = Math.Min(ActualWidth, ActualHeight) / 2 - 10;
        if (r <= 0) return;
        dc.DrawEllipse(null, Track, c, r, r);
        if (_value <= 0) return;
        if (_value >= 1) { dc.DrawEllipse(null, Fill, c, r, r); return; }
        var a = _value * 2 * Math.PI;
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(new Point(c.X, c.Y - r), false, false);
            g.ArcTo(new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a)), new Size(r, r), 0, a > Math.PI, SweepDirection.Clockwise, true, false);
        }
        geo.Freeze();
        dc.DrawGeometry(null, Fill, geo);
    }
}
