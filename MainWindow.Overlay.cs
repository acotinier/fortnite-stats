using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace FortniteStats;

/// Détection du jeu : pendant qu'il tourne, l'overlay s'affiche et les replays sont relus toutes les 5 minutes.
public partial class MainWindow
{
    static readonly TimeSpan DetectEvery = TimeSpan.FromSeconds(15), CheckEvery = TimeSpan.FromMinutes(5);

    const int ShowKey = 1, CompactKey = 2, MoveKey = 3;
    const uint CtrlShift = 0x4006;   // Ctrl + Maj, sans répétition

    readonly Overlay _overlay;   // créé après InitializeComponent : la première fenêtre construite devient la fenêtre principale
    bool _gameRunning;
    DateTime _nextCheck;

    void StartGameWatch()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(hwnd).AddHook(OnHotKey);
        ShowOverlayNews(!_career.OverlaySeen);
        // Raccourcis globaux : ils doivent répondre pendant que le jeu a le focus.
        if (!RegisterHotKey(hwnd, ShowKey, CtrlShift, 'O'))
        {
            OverlayHint.Text = "Ctrl+Maj+O est déjà pris par une autre application : utilise le bouton ci-dessous.";
            OverlayHint.Visibility = Visibility.Visible;
        }
        // Compact et déplacement ne sont réservés que lorsque l'overlay est affiché : Ctrl+Maj+C sert ailleurs.
        _overlay.IsVisibleChanged += (_, _) =>
        {
            OverlayButtonText.Text = _overlay.IsVisible ? "Masquer l'overlay" : "Afficher l'overlay";
            if (!_overlay.IsVisible) { UnregisterHotKey(hwnd, CompactKey); UnregisterHotKey(hwnd, MoveKey); return; }
            RegisterHotKey(hwnd, CompactKey, CtrlShift, 'C');
            RegisterHotKey(hwnd, MoveKey, CtrlShift, 'P');
        };

        var timer = new DispatcherTimer { Interval = DetectEvery };
        timer.Tick += async (_, _) => await WatchGame();
        timer.Start();
        _ = WatchGame();
    }

    async Task WatchGame()
    {
        var running = GameRunning();
        var changed = running != _gameRunning;
        _gameRunning = running;
        GameStatus.Text = running ? "Fortnite est lancé : replays vérifiés toutes les 5 minutes." : "Fortnite n'est pas lancé.";
        if (changed)
        {
            if (running) { _nextCheck = DateTime.Now + CheckEvery; _overlay.Show(); }
            else _overlay.Hide();
        }
        if (_overlay.IsVisible) _overlay.Raise();

        // Un dernier passage à la fermeture du jeu, pour ne pas manquer la dernière partie.
        if (running ? DateTime.Now >= _nextCheck : changed)
        {
            _nextCheck = DateTime.Now + CheckEvery;
            await Load(auto: true);
        }
    }

    // Seul le nom des processus est lu : le jeu, protégé par son anti-triche, n'est jamais ouvert.
    static bool GameRunning()
    {
        var processes = Process.GetProcesses();
        var found = processes.Any(p => p.ProcessName.StartsWith("FortniteClient-Win64-Shipping", StringComparison.OrdinalIgnoreCase));
        foreach (var p in processes) p.Dispose();
        return found;
    }

    IntPtr OnHotKey(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != 0x0312 /* WM_HOTKEY */) return IntPtr.Zero;
        switch ((int)wParam)
        {
            case CompactKey: _overlay.ToggleCompact(); break;
            case MoveKey: _overlay.ToggleMove(); break;
            default: ToggleOverlay(); break;
        }
        handled = true;
        return IntPtr.Zero;
    }

    void ToggleOverlay()
    {
        if (_overlay.IsVisible) _overlay.Hide();
        else { _overlay.Show(); _overlay.Raise(); }
    }

    // La carte d'annonce détaille les raccourcis : le rappel court ne revient qu'après elle.
    void ShowOverlayNews(bool news)
    {
        OverlayBanner.Visibility = news ? Visibility.Visible : Visibility.Collapsed;
        OverlayHint.Visibility = news ? Visibility.Collapsed : Visibility.Visible;
    }

    void OnToggleOverlay(object sender, RoutedEventArgs e) => ToggleOverlay();

    void OnOverlaySeen(object sender, RoutedEventArgs e)
    {
        _career.OverlaySeen = true;
        _career.Save();
        ShowOverlayNews(false);
    }

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
