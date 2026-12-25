using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Threading;
using Afterglow.Core;
using Afterglow.Glow;
using Afterglow.Services;
using Afterglow.Views;
using Microsoft.Win32;

namespace Afterglow;

/// <summary>Owns every part of the app and connects them. Everything here runs on the UI thread.</summary>
public partial class App : Application
{
    Mutex? _single;
    EventWaitHandle? _showSignal;
    Settings _settings = null!;
    MediaSource _media = null!;
    AudioPulse _pulse = null!;
    ColorFade _colors = null!;
    GlowController _glow = null!;
    LyricsService _lyricsService = null!;
    Tray _tray = null!;
    Hotkeys _hotkeys = null!;
    PlayerWindow? _player;
    LyricsWindow? _lyricsWindow;
    SettingsWindow? _settingsWindow;
    LightPanel? _panel;
    string _shortcuts = "";

    LyricsTimeline? _lyrics;
    LyricsState _lyricsState;
    /// <summary>What the lyrics on screen were made from, so that a new emoji setting shows at once.</summary>
    (string? Lrc, double Duration, EmojiLevel Level, IconStyle Icons, bool Book) _made;
    EmojiBook? _emojis;
    string? _songKey;
    CancellationTokenSource? _lookup;
    bool _lookupOffline, _locked, _asleep;
    DispatcherTimer? _displayDelay;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool Has(string flag) => e.Args.Contains(flag, StringComparer.OrdinalIgnoreCase);
        bool demo = Has("--demo");

        // A second double-click brings up the copy that is already running.
        string name = demo ? "Afterglow.Demo" : "Afterglow.App";
        _single = new Mutex(true, name, out bool isFirst);
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Show");
        if (!isFirst) { _showSignal.Set(); Shutdown(); return; }
        ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) => Dispatcher.BeginInvoke(ShowView), null, -1, false);

        DispatcherUnhandledException += (_, a) => { Log.Write("Unhandled", a.Exception); a.Handled = true; };
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Write("Background", a.Exception); a.SetObserved(); };

        _settings = demo ? new Settings { InMemoryOnly = true } : Settings.Load();
        _media = demo ? new DemoMedia() : new SystemMedia();
        _pulse = new AudioPulse { Demo = demo };
        _colors = new ColorFade(MediaSource.Now, ColorPair.Default);
        _lyricsService = new LyricsService();
        _glow = new GlowController(_settings, _media, _pulse, _colors);
        _tray = new Tray(TogglePanel, ShowPlayer, ToggleGlow, ToggleLyrics, ToggleCover, ShowSettings, Shutdown,
            () => _tray.SetState(_settings.Glow, _lyricsWindow?.Page));

        _hotkeys = new Hotkeys();
        var taken = new List<string>();
        string Shortcut(char key, Action action, string what)
        {
            if (_hotkeys.AddCtrlAlt(key, action)) return $"Ctrl+Alt+{key} {what}";
            taken.Add($"Ctrl+Alt+{key}");
            return $"Ctrl+Alt+{key} {what} (used by another app)";
        }
        _shortcuts = $"Shortcuts: {Shortcut('G', ToggleGlow, "switches the glow")}, {Shortcut('L', ToggleLyrics, "opens the lyrics")}, {Shortcut('C', ToggleCover, "opens the cover page")}, {Shortcut('S', SwitchStyle, "switches the lyrics style")}.";
        if (taken.Count > 0) _tray.Notify($"Another app already uses {string.Join(" and ", taken)}. You can still use the tray menu.");

        _media.SteadyChanged += OnPlaying;
        _media.StateChanged += KeepAwake;
        _settings.Changed += KeepAwake;
        _media.ArtChanged += PickColors;
        _media.TrackChanged += OnTrack;
        _media.DurationChanged += () => LookUp(600);
        _settings.Changed += PickColors;
        _settings.Changed += Remake;
        LoadEmojis();

        SystemEvents.PowerModeChanged += OnPower;
        SystemEvents.SessionSwitch += OnSession;
        SystemEvents.DisplaySettingsChanged += OnDisplays;
        NetworkChange.NetworkAvailabilityChanged += OnNetwork;

        if (!demo) AutoStart.Repair();
        _ = _media.StartAsync();
        if (Has("--lyrics")) ToggleLyrics(); else if (!Has("--tray")) ShowView();
        if (Has("--settings")) ShowSettings();
    }

    // ---- colours and lyrics follow the song ----

    void PickColors()
    {
        _colors.To(_settings.CustomColors ? _settings.CustomPair : _media.Art?.Colors ?? ColorPair.Default);
        _glow.Refresh();
    }

    void OnPlaying()
    {
        if (_media.SteadyPlaying && _lyricsWindow is not null) _glow.Flare();
        _glow.Refresh();
    }

    void OnTrack()
    {
        var t = _media.Track;
        _tray.SetSong(t is null ? null : t.Artist.Length > 0 ? $"{t.Title}, {t.Artist}" : t.Title);
        _glow.Refresh();
        // The same song again only means that a detail, such as the album, arrived late.
        if (t is null || t.Key != _songKey) SetLyrics(null, t is null ? LyricsState.None : LyricsState.Looking);
        _songKey = t?.Key;
        // Players report the new length a moment after the new title, and LRCLIB matches on it.
        LookUp(900);
    }

    async void LoadEmojis()
    {
        try { _emojis = await EmojiArt.LoadBook(); Remake(); }
        catch (Exception ex) { Log.Write("Emojis", ex); }        // lyrics work without them
    }

    /// <summary>Builds the lyrics again when the emoji list has loaded or its setting has changed.</summary>
    void Remake()
    {
        if (_made.Lrc is not null && (_made.Level, _made.Icons, _made.Book) != (_settings.Emojis, _settings.Icons, _emojis is not null)) SetLyrics(Make(_made.Lrc, _made.Duration), _lyricsState);
    }

    LyricsTimeline? Make(string? lrc, double duration)
    {
        _made = (lrc, duration, _settings.Emojis, _settings.Icons, _emojis is not null);
        var made = LyricsTimeline.FromLrc(lrc, duration, _emojis, _settings.Emojis, _settings.Icons);
        if (made is not null) EmojiArt.Prepare(made.Phrases.SelectMany(p => p.Words).Select(w => w.Icon).OfType<string>());
        return made;
    }

    void SetLyrics(LyricsTimeline? lyrics, LyricsState state)
    {
        if (lyrics is null) _made = default;
        (_lyrics, _lyricsState) = (lyrics, state);
        _lyricsWindow?.SetLyrics(lyrics, state);
    }

    async void LookUp(int delayMs)
    {
        _lookup?.Cancel();
        _lookupOffline = false;
        if (_media.Track is not { } track) return;
        if (_media is DemoMedia)
        {
            // The second demo song has no lyrics on purpose, to show the cover page staying up.
            var demo = track.Title == "Paper Lanterns" ? Make(DemoMedia.Lyrics, _media.Duration) : null;
            SetLyrics(demo, demo is null ? LyricsState.None : LyricsState.Found);
            return;
        }
        var cancel = _lookup = new CancellationTokenSource();
        try
        {
            await Task.Delay(delayMs, cancel.Token);
            double duration = _media.Duration;
            var result = await _lyricsService.GetAsync(track, duration, cancel.Token);
            if (cancel.IsCancellationRequested) return;
            _lookupOffline = result.Outcome == LyricsService.Outcome.Offline;
            var found = Make(result.Lrc, duration);
            SetLyrics(found, found is not null ? LyricsState.Found : _lookupOffline ? LyricsState.Offline : LyricsState.None);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Write("Lyrics", ex); }
    }

    void OnNetwork(object? s, NetworkAvailabilityEventArgs e)
    {
        if (e.IsAvailable) Dispatcher.BeginInvoke(() => { if (_lookupOffline) LookUp(2000); });
    }

    // ---- windows ----

    internal void TogglePanel()
    {
        _panel ??= new LightPanel(_settings, ShowPlayer, ShowSettings, Shutdown);
        var at = System.Windows.Forms.Cursor.Position;
        _panel.Toggle(at.X, at.Y);
    }

    /// <summary>The screen stays on for the full-screen view, or for any music if the user asked for that.</summary>
    void KeepAwake() => Native.KeepAwake(_media.IsPlaying && !_locked && !_asleep && (_settings.KeepAwake || _lyricsWindow is not null));

    void ShowPlayer()
    {
        _player ??= new PlayerWindow(_media, ToggleLyrics, ShowSettings);
        _player.Reveal();
    }

    void ToggleGlow()
    {
        _settings.Glow = !_settings.Glow;
        _settings.Update();
    }

    void SwitchStyle()
    {
        _settings.Style = _settings.Style == LyricsStyle.Focus ? LyricsStyle.Constellation : LyricsStyle.Focus;
        _settings.Update();
    }

    void ToggleLyrics()
    {
        if (_lyricsWindow?.Page == Page.Lyrics) { _lyricsWindow.Close(); return; }
        bool opened = _lyricsWindow is null;
        View().AskLyrics();
        // Without lyrics there is only the cover to show, so a second press closes that.
        if (!opened && _lyricsWindow!.Page == Page.Cover) _lyricsWindow.Close();
    }

    void ToggleCover()
    {
        if (_lyricsWindow is { Page: Page.Cover } w && (w.Flow.Pinned || !_media.SteadyPlaying)) { w.Close(); return; }
        View().AskCover();
    }

    /// <summary>Opening the app shows the cover, which moves on to the lyrics by itself when a song plays.</summary>
    void ShowView()
    {
        if (_lyricsWindow is null) View().ShowOpened(); else _lyricsWindow.Activate();
    }

    /// <summary>The full-screen view, opened if need be.</summary>
    LyricsWindow View()
    {
        if (_lyricsWindow is not null) return _lyricsWindow;
        var w = _lyricsWindow = new LyricsWindow(_media, _settings, _colors, ShowSettings, _pulse);
        w.Closed += (_, _) =>
        {
            _lyricsWindow = null;
            _glow.RestWhenPaused = false;
            _glow.Refresh();
            KeepAwake();
            if (_settingsWindow is not null) _settingsWindow.Topmost = false;
        };
        w.SetLyrics(_lyrics, _lyricsState);
        w.OpenOn(LyricsDisplay());
        _glow.RestWhenPaused = true;
        _glow.Refresh();
        KeepAwake();
        if (_lookupOffline) LookUp(0);
        return w;
    }

    Display LyricsDisplay() => Display.For(_settings.Monitor)[0];

    void ShowSettings()
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(_settings, _media, _shortcuts);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }
        _settingsWindow.Topmost = _lyricsWindow is not null;      // the full-screen view is always on top too
        if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
        _settingsWindow.Activate();
    }

    // ---- sleep, lock, monitors ----

    void OnPower(object s, PowerModeChangedEventArgs e) => Dispatcher.BeginInvoke(async () =>
    {
        if (e.Mode == PowerModes.Suspend) { _asleep = true; Suspend(); }
        else if (e.Mode == PowerModes.Resume)
        {
            await Task.Delay(1500);        // audio and media services need a moment after waking
            _asleep = false;
            _media.Reconnect();
            if (_glow.Running) _pulse.Restart(0);
            _glow.DisplaysChanged();
            Suspend();
            if (_lookupOffline) LookUp(3000);
        }
    });

    void OnSession(object s, SessionSwitchEventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        if (e.Reason == SessionSwitchReason.SessionLock) _locked = true;
        else if (e.Reason == SessionSwitchReason.SessionUnlock) _locked = false;
        else return;
        Suspend();
    });

    /// <summary>Draws nothing while the PC is locked or asleep.</summary>
    void Suspend()
    {
        bool off = _locked || _asleep;
        _glow.Suspended = off;
        if (off) _glow.StopNow(); else _glow.Refresh();
        if (_lyricsWindow is not null) _lyricsWindow.Suspended = off;
        KeepAwake();
    }

    void OnDisplays(object? s, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        // Docking fires several of these in a row; act once things settle.
        _displayDelay ??= new DispatcherTimer(TimeSpan.FromMilliseconds(600), DispatcherPriority.Normal, (_, _) =>
        {
            _displayDelay!.Stop();
            _glow.DisplaysChanged();
            _lyricsWindow?.DisplaysChanged(LyricsDisplay());
            _settingsWindow?.ShowMonitors();
            _panel?.ShowDisplays();
        }, Dispatcher);
        _displayDelay.Stop();
        _displayDelay.Start();
    });

    protected override void OnExit(ExitEventArgs e)
    {
        if (_tray is not null)
        {
            SystemEvents.PowerModeChanged -= OnPower;
            SystemEvents.SessionSwitch -= OnSession;
            SystemEvents.DisplaySettingsChanged -= OnDisplays;
            NetworkChange.NetworkAvailabilityChanged -= OnNetwork;
            _settings.SaveNow();
            _hotkeys.Dispose();
            _glow.Dispose();
            _pulse.Dispose();
            _tray.Dispose();
            Native.KeepAwake(false);
        }
        base.OnExit(e);
    }
}
