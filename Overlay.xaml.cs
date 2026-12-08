using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace FortniteStats;

public record OverlayRow(string Label, string Today, string Total);

/// Panneau posé par-dessus le jeu : il ne prend jamais le focus et laisse passer les clics, sauf en mode déplacement.
/// Fenêtre ordinaire, sans injection : Fortnite doit être en plein écran fenêtré.
public partial class Overlay : Window
{
    const int ExStyle = -20, ClickThrough = 0x20, ToolWindow = 0x80, NoActivate = 0x08000000;

    readonly Career.Settings _settings;   // la même instance que la page Carrière : un seul fichier, sans écrasement
    bool _moving;

    public Overlay(Career.Settings settings)
    {
        _settings = settings;
        InitializeComponent();
        Apply();
        SourceInitialized += (_, _) => SetClickThrough(true);
        SizeChanged += (_, _) => Place();
        Closing += (_, e) => e.Cancel = true;   // Alt+F4 en mode déplacement ; l'arrêt de l'app passe outre
        IsVisibleChanged += (_, _) => { if (!IsVisible && _moving) ToggleMove(); };
        MouseLeftButtonDown += (_, _) =>
        {
            if (!_moving) return;
            DragMove();   // rend la main quand le bouton est relâché
            (_settings.OverlayLeft, _settings.OverlayTop) = (Left, Top);
            Place();
            _settings.Save();
        };
        MouseWheel += (_, e) =>
        {
            if (!_moving) return;
            _settings.OverlayOpacity = Math.Clamp(_settings.OverlayOpacity + Math.Sign(e.Delta) * 0.05, 0.2, 1);
            Apply();
            _settings.Save();
        };
    }

    /// Reprend les réglages : opacité et forme.
    public void Apply()
    {
        Panel.Opacity = _settings.OverlayOpacity;
        Full.Visibility = _settings.OverlayCompact ? Visibility.Collapsed : Visibility.Visible;
        Thin.Visibility = _settings.OverlayCompact ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ToggleCompact()
    {
        _settings.OverlayCompact = !_settings.OverlayCompact;
        Apply();
        _settings.Save();
    }

    public void ToggleMove()
    {
        _moving = !_moving;
        SetClickThrough(!_moving);
        Panel.BorderBrush = _moving ? (Brush)FindResource("Gold") : Brushes.Transparent;
        MoveHint.Visibility = _moving ? Visibility.Visible : Visibility.Collapsed;
    }

    void SetClickThrough(bool on)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var style = GetWindowLong(hwnd, ExStyle) | ToolWindow;
        SetWindowLong(hwnd, ExStyle, on ? style | ClickThrough | NoActivate : style & ~(ClickThrough | NoActivate));
    }

    // Par défaut à droite de l'écran ; compact, toujours collé au bord le plus proche.
    // ponytail: le mode compact colle aux bords de l'écran principal seulement.
    void Place()
    {
        double width = SystemParameters.PrimaryScreenWidth, minX = SystemParameters.VirtualScreenLeft, minY = SystemParameters.VirtualScreenTop;
        var left = _settings.OverlayLeft ?? width - ActualWidth - 16;
        var top = _settings.OverlayTop ?? SystemParameters.PrimaryScreenHeight * 0.35;
        Left = _settings.OverlayCompact ? (left + ActualWidth / 2 < width / 2 ? 0 : width - ActualWidth)
            : Math.Clamp(left, minX, Math.Max(minX, minX + SystemParameters.VirtualScreenWidth - ActualWidth));
        Top = Math.Clamp(top, minY, Math.Max(minY, minY + SystemParameters.VirtualScreenHeight - ActualHeight));
    }

    public void Set(List<Match> all)
    {
        var today = all.Where(m => m.Date.Date == DateTime.Today).ToList();
        OverlayRow Row(string label, Func<List<Match>, string> value) => new(label, value(today), value(all));
        var rows = new[]
        {
            Row("parties", l => Format.N(l.Count)),
            Row("victoires", l => Format.N(l.Count(m => m.Placement == 1))),
            Row("élims", l => Format.N(l.Sum(m => m.Kills))),
            Row("dég. moy.", l => l.Count == 0 ? "—" : Format.N(l.Average(m => m.DamageToPlayers))),
            Row("élims/mort", l => l.Count == 0 ? "—" : Format.D(l.Sum(m => m.Kills) / (double)Math.Max(1, l.Count(m => m.Placement != 1)), 2)),
            Row("place moy.", l => l.Count == 0 ? "—" : Format.D(l.Average(m => m.Placement!.Value))),
        };
        Rows.ItemsSource = rows;
        Thin.ItemsSource = rows.Take(4);
        // La liste va de la plus récente à la plus ancienne.
        Last.Text = (all.FirstOrDefault() is { } m ? $"Dernière : #{m.Placement}, {Format.Plural(m.Kills, "élim", "élims")}. " : "")
            + $"Vérifié à {DateTime.Now:HH:mm}.";
    }

    /// Repasse au premier plan sans voler le focus : un jeu peut se placer par-dessus.
    public void Raise() => SetWindowPos(new WindowInteropHelper(this).Handle, -1 /* HWND_TOPMOST */, 0, 0, 0, 0, 0x13 /* NOSIZE | NOMOVE | NOACTIVATE */);

    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
