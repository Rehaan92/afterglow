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
    string _shortcuts = "";

    LyricsTimeline? _lyrics;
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
        ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) => Dispatcher.BeginInvoke(ShowPlayer), null, -1, false);

        DispatcherUnhandledException += (_, a) => { Log.Write("Unhandled", a.Exception); a.Handled = true; };
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Write("Background", a.Exception); a.SetObserved(); };

        _settings = demo ? new Settings { InMemoryOnly = true } : Settings.Load();
        _media = demo ? new DemoMedia() : new SystemMedia();
        _pulse = new AudioPulse { Demo = demo };
        _colors = new ColorFade(MediaSource.Now, ColorPair.Default);
        _lyricsService = new LyricsService();
        _glow = new GlowController(_settings, _media, _pulse, _colors);
        _tray = new Tray(ShowPlayer, ToggleGlow, ToggleLyrics, ShowSettings, Shutdown,
            () => _tray.SetState(_settings.Glow, _lyricsWindow is not null));

        _hotkeys = new Hotkeys();
        bool g = _hotkeys.AddCtrlAlt('G', ToggleGlow), l = _hotkeys.AddCtrlAlt('L', ToggleLyrics);
        _shortcuts = $"Shortcuts: Ctrl+Alt+G switches the glow{(g ? "" : " (used by another app)")}, Ctrl+Alt+L opens the lyrics{(l ? "" : " (used by another app)")}.";
        if (!g || !l) _tray.Notify($"Another app already uses {(g ? "Ctrl+Alt+L" : l ? "Ctrl+Alt+G" : "Ctrl+Alt+G and Ctrl+Alt+L")}. You can still use the tray menu.");

        _media.StateChanged += _glow.Refresh;
        _media.ArtChanged += PickColors;
        _media.TrackChanged += OnTrack;
        _media.DurationChanged += () => LookUp(600);
        _settings.Changed += () => { PickColors(); _glow.Refresh(); };

        SystemEvents.PowerModeChanged += OnPower;
        SystemEvents.SessionSwitch += OnSession;
        SystemEvents.DisplaySettingsChanged += OnDisplays;
        NetworkChange.NetworkAvailabilityChanged += OnNetwork;

        if (!demo) AutoStart.Repair();
        if (!Has("--tray")) ShowPlayer();
        _ = _media.StartAsync();
        if (Has("--lyrics")) ToggleLyrics();
        if (Has("--settings")) ShowSettings();
    }

    // ---- colours and lyrics follow the song ----

    void PickColors() => _colors.To(_settings.CustomColors ? _settings.CustomPair : _media.Art?.Colors ?? ColorPair.Default);

    void OnTrack()
    {
        var t = _media.Track;
        _tray.SetSong(t is null ? null : t.Artist.Length > 0 ? $"{t.Title}, {t.Artist}" : t.Title);
        _lyrics = null;
        _lyricsWindow?.SetLyrics(null);
        // Players report the new length a moment after the new title, and LRCLIB matches on it.
        LookUp(900);
    }

    async void LookUp(int delayMs)
    {
        _lookup?.Cancel();
        _lookupOffline = false;
        if (_media.Track is not { } track) return;
        if (_media is DemoMedia)
        {
            // The second demo song has no lyrics on purpose, to show the title card.
            _lyrics = track.Title == "Paper Lanterns" ? LyricsTimeline.FromLrc(DemoMedia.Lyrics, _media.Duration) : null;
            _lyricsWindow?.SetLyrics(_lyrics);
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
            _lyrics = LyricsTimeline.FromLrc(result.Lrc, duration);
            _lyricsWindow?.SetLyrics(_lyrics);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Write("Lyrics", ex); }
    }

    void OnNetwork(object? s, NetworkAvailabilityEventArgs e)
    {
        if (e.IsAvailable) Dispatcher.BeginInvoke(() => { if (_lookupOffline) LookUp(2000); });
    }

    // ---- windows ----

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

    void ToggleLyrics()
    {
        if (_lyricsWindow is not null) { _lyricsWindow.Close(); return; }
        var w = _lyricsWindow = new LyricsWindow(_media, _settings, _colors);
        w.Closed += (_, _) => _lyricsWindow = null;
        w.SetLyrics(_lyrics);
        w.OpenOn(LyricsDisplay());
        if (_lookupOffline) LookUp(0);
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
