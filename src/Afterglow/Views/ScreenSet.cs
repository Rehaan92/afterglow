using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>
/// The full-screen view on every display that shows one. All windows share one CoverFlow and draw from the same song
/// clock, so they turn and move together. Closing one closes the view.
/// </summary>
public sealed class ScreenSet(MediaSource media, Settings settings, ColorFade colors, Action openSettings, AudioPulse? pulse)
{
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
        if (!Targets().Any(t => wanted(t.Role))) _borrow = true;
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
        if (_borrow && all.Count > 0 && !all.Any(r => r.Role == ScreenRole.Lyrics)) all[0] = (all[0].Display, ScreenRole.Lyrics);
        return all.Where(r => r.Role.Fills()).OrderBy(r => r.Role).ToList();      // lyrics first: that window gets the keyboard
    }

    /// <summary>One window for each display that needs one; those that can stay do.</summary>
    void Arrange()
    {
        bool was = IsOpen;
        _roles = Signature();
        _changing = true;
        var targets = Targets();
        foreach (var gone in _windows.Where(w => !targets.Any(t => t.Display.Key == w.Key)).ToList())
        {
            _windows.Remove(gone);
            gone.Window.Close();
        }
        foreach (var (display, role) in targets)
        {
            if (_windows.FirstOrDefault(w => w.Key == display.Key).Window is { } there)
            {
                there.Role = role;
                there.DisplaysChanged(display);
                continue;
            }
            var w = new LyricsWindow(media, settings, colors, openSettings, pulse, Flow) { Role = role };
            if (IsOpen) w.ShowActivated = w.ShowInTaskbar = false;
            _windows.Add((display.Key, w));
            w.Closed += (_, _) => { if (!_changing) { _windows.RemoveAll(x => x.Window == w); if (IsOpen) Close(); else { _borrow = false; OpenChanged?.Invoke(); Arranged?.Invoke(); } } };
            w.SetLyrics(_lyrics, _state);
            if (_suspended) w.Suspended = true;
            w.OpenOn(display);
        }
        _changing = false;
        if (was != IsOpen) OpenChanged?.Invoke();
        Arranged?.Invoke();
    }
}
