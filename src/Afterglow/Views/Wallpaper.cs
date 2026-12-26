using System.Windows.Threading;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>The lyrics screen as a live wallpaper behind the desktop icons, on the main display or on all of them.</summary>
public sealed class Wallpaper
{
    /// <summary>At sign-in the desktop may not be there yet, and when Explorer restarts it is gone for a moment.</summary>
    const int Tries = 8;

    readonly Func<LyricsWindow> _make;
    readonly Settings _settings;
    readonly DispatcherTimer _again = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly List<(string Key, LyricsWindow Window)> _windows = [];
    LyricsTimeline? _lyrics;
    LyricsState _state;
    IReadOnlyCollection<string> _hidden = [];
    int _failed;
    bool _suspended, _calm, _changing;

    public bool IsOpen => _windows.Count > 0;
    internal IEnumerable<LyricsWindow> Windows => _windows.Select(w => w.Window);
    /// <summary>Windows does not allow it on this PC.</summary>
    public event Action? Failed;

    public Wallpaper(MediaSource media, Settings settings, ColorFade colors, AudioPulse? pulse, SongList? songs)
    {
        _settings = settings;
        _make = () => new LyricsWindow(media, settings, colors, () => { }, pulse) { Songs = songs, Role = ScreenRole.Wallpaper };
        _again.Tick += (_, _) => { _again.Stop(); Arrange(); };
        settings.Changed += () => { if (Wanted.Count != _windows.Count && !_again.IsEnabled) Arrange(); };
    }

    List<Display> Wanted => !_settings.Wallpaper ? [] : _settings.WallpaperEverywhere ? Display.All() : [.. Display.All().Take(1)];

    public bool Suspended { set { _suspended = value; Rest(); } }
    public bool Calm { set { _calm = value; foreach (var w in Windows) w.Calm = value; } }
    /// <summary>Displays whose desktop can't be seen now. Nothing is drawn there.</summary>
    public IReadOnlyCollection<string> Hidden { set { _hidden = value; Rest(); } }
    void Rest() { foreach (var (key, w) in _windows) w.Suspended = _suspended || _hidden.Contains(key); }

    public void SetLyrics(LyricsTimeline? lyrics, LyricsState state)
    {
        (_lyrics, _state) = (lyrics, state);
        foreach (var w in Windows.ToList()) w.SetLyrics(lyrics, state);
    }

    /// <summary>One window for each display that has the wallpaper. Call when displays or settings have changed.</summary>
    public void Arrange()
    {
        var wanted = Wanted;
        if (wanted.Count == 0) { Close(); return; }
        var at = DesktopHost.Find();
        if (at is null) { Retry(); return; }
        _changing = true;
        foreach (var gone in _windows.Where(w => !wanted.Any(d => d.Key == w.Key)).ToList()) { _windows.Remove(gone); gone.Window.Close(); }
        bool ok = true;
        foreach (var d in wanted)
        {
            if (_windows.FirstOrDefault(w => w.Key == d.Key).Window is { } there) { there.DisplaysChanged(d); continue; }
            var w = _make();
            w.SetLyrics(_lyrics, _state);
            w.Calm = _calm;
            if (!w.OpenBehind(d, at.Value)) { ok = false; w.Close(); break; }
            _windows.Add((d.Key, w));
            // When Explorer ends, Windows takes our window with it.
            w.Closed += (_, _) => { if (_changing) return; _windows.RemoveAll(x => x.Window == w); Retry(); };
        }
        _changing = false;
        Rest();
        if (ok) _failed = 0; else Retry();
    }

    void Retry()
    {
        if (++_failed < Tries) { _again.Stop(); _again.Start(); return; }
        _failed = 0;
        Close();
        Failed?.Invoke();
    }

    public void Close()
    {
        _again.Stop();
        if (_windows.Count == 0) return;
        _changing = true;
        var at = Windows.Select(w => w.Behind).FirstOrDefault(b => b is not null);
        foreach (var w in Windows.ToList()) w.Close();
        _windows.Clear();
        _changing = false;
        if (at is { } p) DesktopHost.Refresh(p);
    }
}
