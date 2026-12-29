using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>
/// The full-screen view on every display that shows one. All windows share one CoverFlow and draw from the same song
/// clock, so they turn and move together. Closing one closes the view.
/// </summary>
public sealed class ScreenSet(MediaSource media, Settings settings, ColorFade colors, Action openSettings, AudioPulse? pulse, LookHistory? history = null, SongList? songs = null, Glow.GlowController? light = null)
{
    /// <summary>The controls are on one display and the lyrics on another.</summary>
    public bool IsTwo => _windows.Any(w => w.Window.Role == ScreenRole.Stage);
    readonly List<(string Key, LyricsWindow Window)> _windows = [];
    LyricsTimeline? _lyrics;
    LyricsState _state;
    /// <summary>The view was asked for although no display is set to show it, so the main one does until it is closed.</summary>
    bool _borrow;
    bool _changing, _suspended;
    string _roles = "";

    public CoverFlow Flow { get; } = new(MediaSource.Now);
    public bool IsOpen => _windows.Count > 0;
    /// <summary>What the view shows, or null while it is closed.</summary>
    public Page? Page => IsOpen ? Flow.Page : null;
    public event Action? OpenChanged;
    /// <summary>The displays that are covered right now, by Display.Key.</summary>
    public IReadOnlyCollection<string> Covered => _windows.Select(w => w.Key).ToList();
    /// <summary>The view has opened, closed, or covers other displays.</summary>
    public event Action? Arranged;
    internal IEnumerable<LyricsWindow> Windows => _windows.Select(w => w.Window);

    /// <summary>A full-screen game is running, so everything but the words rests.</summary>
    public bool Calm { set { _calm = value; foreach (var w in Windows) w.Calm = value; } }
    bool _calm;
    public bool Suspended { set { _suspended = value; foreach (var w in Windows) w.Suspended = value; } }

    public void SetLyrics(LyricsTimeline? lyrics, LyricsState state)
    {
        (_lyrics, _state) = (lyrics, state);
        Flow.Lyrics = state;
        foreach (var w in Windows.ToList()) w.SetLyrics(lyrics, state);
    }

    public void AskLyrics() { Open(r => r == ScreenRole.Lyrics); Flow.AskLyrics(); }
    public void AskCover() { Open(r => r is ScreenRole.Lyrics or ScreenRole.CoverPage); Flow.AskCover(); }
    /// <summary>Opens on the cover, which moves on to the lyrics by itself when a song plays.</summary>
    public void Show()
    {
        if (IsOpen) { _windows[0].Window.Activate(); return; }
        Open(Screens.Fills);
        Flow.Opened();
    }

    void Open(Func<ScreenRole, bool> wanted)
    {
        Flow.SetPlaying(media.SteadyPlaying);
        if (!Targets().Any(t => wanted(t.Role) || t.Role is ScreenRole.Controls or ScreenRole.Stage)) _borrow = true;
        Arrange();
    }

    public void Close()
    {
        if (!IsOpen) return;
        _changing = true;
        foreach (var w in Windows.ToList()) w.Close();
        _windows.Clear();
        _changing = _borrow = false;
        OpenChanged?.Invoke();
        Arranged?.Invoke();
    }

    /// <summary>The setup may have changed.</summary>
    public void SettingsChanged()
    {
        if (!IsOpen || Signature() == _roles) return;
        _borrow = false;
        if (Targets().Count == 0) Close(); else Arrange();
    }

    /// <summary>A display was plugged in, removed, resized or rescaled.</summary>
    public void DisplaysChanged()
    {
        if (!IsOpen) return;
        // If the display that showed the view has gone, the view moves to the main one.
        if (Targets().Count == 0) _borrow = true;
        Arrange();
    }

    string Signature() => string.Join("|", Screens.Roles(settings).Select(r => r.Display.Key + r.Role));

    List<(Display Display, ScreenRole Role)> Targets()
    {
        var all = Screens.Roles(settings);
        if (_borrow && all.Count > 0 && !all.Any(r => r.Role is ScreenRole.Lyrics or ScreenRole.Stage)) all[0] = (all[0].Display, ScreenRole.Lyrics);
        // The lyrics come first, because the first window gets the keyboard; in two-screen mode the controls do.
        return all.Where(r => r.Role.Fills()).OrderBy(r => r.Role == ScreenRole.Controls ? -1 : (int)r.Role).ToList();
    }

    /// <summary>Lets the browser be seen while the user logs in to Spotify there.</summary>
    public bool Aside { set { foreach (var w in Windows) w.Aside = value; } }

    /// <summary>Opens the Edit panel at the steps for connecting Spotify.</summary>
    public void ShowSongSetup()
    {
        if (!IsOpen) Show();
        var w = Windows.FirstOrDefault(w => w.Role is ScreenRole.Controls or ScreenRole.Lyrics);
        w?.OpenPanel();
        w?.Panel?.Go("Song list");
    }

    /// <summary>One window for each display that needs one; those that can stay do.</summary>
    void Arrange()
    {
        bool was = IsOpen;
        var before = _windows.ToList();
        _roles = Signature();
        _changing = true;
        try { Place(before, was); }
        finally
        {
            // Also when something went wrong halfway: no window may stay open that nobody knows of.
            foreach (var (_, window) in before) if (Windows.All(w => w != window)) window.Close();
            _changing = false;
        }
        if (was != IsOpen) OpenChanged?.Invoke();
        Arranged?.Invoke();
    }

    void Place(List<(string Key, LyricsWindow Window)> before, bool was)
    {
        var targets = Targets();
        before = [.. before];
        bool front = before.Any(b => b.Window.IsActive), panel = before.Any(b => b.Window.Panel is not null);
        _windows.Clear();
        foreach (var (display, role) in targets)
        {
            // The two halves of two-screen mode are different kinds of window. When the screens are swapped each window moves with
            // everything it shows, so nothing starts again. Any other window just shows something else.
            static bool Half(ScreenRole r) => r is ScreenRole.Controls or ScreenRole.Stage;
            var there = before.FirstOrDefault(b => Half(role) ? b.Window.Role == role : b.Key == display.Key && !Half(b.Window.Role));
            if (there.Window is { } same)
            {
                before.Remove(there);
                _windows.Add((display.Key, same));
                if (same.Role != role) same.Role = role;
                same.DisplaysChanged(display);
                continue;
            }
            Watchdog.Doing = $"making the {role} window";
            var w = new LyricsWindow(media, settings, colors, openSettings, pulse, Flow) { Role = role, History = history, Songs = songs, Light = light, FindStage = () => Windows.FirstOrDefault(x => x.IsStage) };
            // Only the first window gets the keyboard, and only if the view had it.
            if (_windows.Count > 0 || role == ScreenRole.Stage || was && !front) w.ShowActivated = false;
            if (_windows.Count > 0 || role == ScreenRole.Stage) w.ShowInTaskbar = false;
            _windows.Add((display.Key, w));
            w.Closed += (_, _) => { if (!_changing) { _windows.RemoveAll(x => x.Window == w); if (IsOpen) Close(); else { _borrow = false; OpenChanged?.Invoke(); Arranged?.Invoke(); } } };
            w.SetLyrics(_lyrics, _state);
            if (_suspended) w.Suspended = true;
            w.Calm = _calm;
            Watchdog.Doing = $"opening the {role} window";
            w.OpenOn(display);
            Watchdog.Doing = $"the {role} window is open";
        }
        // Old windows go last, so that the desktop never shows in between.
        foreach (var gone in before) gone.Window.Close();
        // An open Edit panel stays open when two screens start or end.
        if (panel && !Windows.Any(w => w.Panel is not null)) Windows.FirstOrDefault(w => w.Role is ScreenRole.Controls or ScreenRole.Lyrics)?.OpenPanel();
        foreach (var w in Windows) w.Panel?.Preview.Attach();
    }
}
