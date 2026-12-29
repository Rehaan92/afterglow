using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Threading;
using Afterglow.Core;
using Afterglow.Dj;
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
    /// <summary>What is heard: the DJ, or the player that Windows tells about.</summary>
    MediaSwitch _media = null!;
    MediaSource _system = null!;
    DjMode _dj = null!;
    internal DjMode Dj => _dj;
    internal ColorFade Colours => _colors;
    /// <summary>For the checks.</summary>
    static App() => HeadStart.Begin();

    /// <summary>The settings that the demo starts with, for the checks.</summary>
    internal static Settings? Prepared { get; set; }
    internal (Settings Settings, MediaSource Media) Inner => (_settings, _media);
    AudioPulse _pulse = null!;
    ColorFade _colors = null!;
    GlowController _glow = null!;
    LyricsService _lyricsService = null!;
    Tray _tray = null!;
    Hotkeys _hotkeys = null!;
    PlayerWindow? _player;
    ScreenSet _view = null!;
    DesktopLyrics? _desktop;
    Wallpaper _wallpaper = null!;
    ScreenWatch _watch = null!;
    SettingsWindow? _settingsWindow;
    LightPanel? _panel;
    LookHistory _history = null!;
    SongList _songs = null!;
    string _shortcuts = "";

    LyricsTimeline? _lyrics;
    LyricsState _lyricsState;
    /// <summary>What the lyrics on screen were made from, so that a new emoji setting shows at once.</summary>
    (string? Lrc, double Duration, EmojiLevel Level, IconStyle Icons, bool Book) _made;
    SongSpace _songSpace = null!;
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

        if (!demo) Log.Write($"Afterglow {typeof(App).Assembly.GetName().Version?.ToString(3)} starts");
        Watchdog.Start(Dispatcher);
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Write($"Ended by an error: {a.ExceptionObject}");
        DispatcherUnhandledException += (_, a) => { Log.Write("Unhandled", a.Exception); a.Handled = true; };
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Write("Background", a.Exception); a.SetObserved(); };

        Watchdog.Doing = "reading the settings";
        _settings = demo ? Prepared ?? new Settings { InMemoryOnly = true } : Settings.Load();
        Watchdog.Doing = "preparing the parts";
        _system = demo ? new DemoMedia() : new SystemMedia();
        _media = new MediaSwitch(_system);
        _pulse = new AudioPulse { Demo = demo };
        _colors = new ColorFade(MediaSource.Now, ColorPair.Default) { Drive = () => _media.Blend };
        _lyricsService = new LyricsService();
        _dj = new DjMode(_settings, _media, _system, demo ? null : _lyricsService, () => demo ? new SilentOutput() : new Speaker(), demo ? null : System.IO.Path.Combine(Log.DataFolder, "dj"));
        _glow = new GlowController(_settings, _media, _pulse, _colors);
        _history = new LookHistory(_settings, MediaSource.Now);
        // The songs that have played stay on this PC; the demo remembers nothing.
        _songs = new SongList(_media, _settings, new SongHistory(demo ? null : System.IO.Path.Combine(Log.DataFolder, "history")), new Spotify(demo ? null : Log.DataFolder));
        _dj.Spotify = new SpotifyDj(_songs.Spotify, _system, _settings);
        _songs.Spotify.Wake = WakeSpotify;
        var book = new SongBook(demo ? null : System.IO.Path.Combine(Log.DataFolder, "dj"));
        _dj.Deck = new SpotifyDeck(_system, _media, book, _settings.Dj, link => !demo && SpotifyLink.Open(link), async (t, d, stop) => (await _lyricsService.GetAsync(t, d, stop)).Lrc);
        _songs.FromDj = () => _dj.Deck is { On: true } deck ? [.. deck.Next.Where(p => p.Song.Known).Select(p => new SongItem("", p.Song.Title, p.Song.Artist, book.CoverOf(p.Song), p.Song.Uri))] : null;
        _songs.ToDj = uri =>
        {
            if (_dj.Deck is not { Mode: DeckMode.Set } deck || uri is null || book.In(deck.Set).FirstOrDefault(c => c.Uri == uri) is not { } song) return false;
            deck.PlayNow(song);
            return true;
        };
        _dj.Deck.Changed += OnDeck;
        _view = new ScreenSet(_media, _settings, _colors, ShowSettings, _pulse, _history, _songs, _glow);
        _view.OpenChanged += OnView;
        (SpacePicker.Showing, SpacePicker.Reveal) = (() => _view.Page == Page.Lyrics || _wallpaper.IsOpen, () => _view.AskLyrics());
        SongPicker.SetUp = _view.ShowSongSetup;
        SongPicker.Instead = () => { if (!_media.OwnPlayer) return false; ShowDj(); return true; };
        _dj.Changed += OnDj;
        _songs.Picked += _view.AskLyrics;
        _songs.Spotify.Changed += () => _view.Aside = _songs.Spotify.Waiting;
        _view.Arranged += () => { if (_desktop is not null) _desktop.Covered = _view.Covered; Rest(); };
        _wallpaper = new Wallpaper(_media, _settings, _colors, _pulse, _songs);
        _wallpaper.Failed += () =>
        {
            _settings.Wallpaper = false;
            _settings.Update();
            _tray.Notify("Windows doesn't let Afterglow draw behind the desktop icons on this PC, so the lyrics are shown full screen instead.");
            _view.AskLyrics();
        };
        _watch = new ScreenWatch(() => _view.IsOpen || _wallpaper.IsOpen || _glow.Running);
        _watch.Changed += Rest;
        Watchdog.Doing = "the tray icon";
        _tray = new Tray(_settings, new MenuActions(TogglePanel, ShowPlayer, ToggleGlow, ToggleLyrics, ToggleCover, ShowSettings, Shutdown, () => _view.Page, () => SongPicker.Open(_songs, _media, null)) { Dj = ToggleDj, DjOn = () => _dj.On });

        Watchdog.Doing = "the shortcuts";
        _hotkeys = new Hotkeys();
        var taken = new List<string>();
        string Shortcut(char key, Action action, string what)
        {
            if (_hotkeys.AddCtrlAlt(key, action)) return $"Ctrl+Alt+{key} {what}";
            taken.Add($"Ctrl+Alt+{key}");
            return $"Ctrl+Alt+{key} {what} (used by another app)";
        }
        _shortcuts = $"Shortcuts: {Shortcut('G', ToggleGlow, "switches the glow")}, {Shortcut('L', ToggleLyrics, "opens the lyrics")}, {Shortcut('C', ToggleCover, "opens the cover page")}, {Shortcut('S', SwitchStyle, "goes to the next lyrics style")}, {Shortcut('D', ToggleDesktop, "shows the lyrics over the desktop")}, {Shortcut('M', SwapScreens, "swaps the two screens")}.";
        _shortcuts = _shortcuts.TrimEnd('.') + $", {Shortcut('J', ToggleDj, "switches DJ Mode")}, {Shortcut('N', MixNow, "mixes the next song in now")}.";
        if (taken.Count > 0) _tray.Notify($"Another app already uses {string.Join(" and ", taken)}. You can still use the tray menu.");

        _media.SteadyChanged += OnPlaying;
        _media.StateChanged += KeepAwake;
        _settings.Changed += KeepAwake;
        _media.ArtChanged += PickColors;
        _media.TrackChanged += OnTrack;
        _media.BlendStarted += OnBlend;
        // The length is the last thing that was missing.
        _media.DurationChanged += () => LookUp(60);
        _settings.Changed += PickColors;
        _settings.Changed += Remake;
        _settings.Changed += _view.SettingsChanged;
        _settings.Changed += ShowDesktop;
        _settings.ScreenChosen += _view.Show;
        Watchdog.Doing = "listening to the system";
        _songSpace = new SongSpace(_settings, _media, _history);
        LoadEmojis();
        var planets = new DispatcherTimer { Interval = PlanetTime };
        planets.Tick += (_, _) => { if (_settings.SpaceShuffle == SpaceShuffle.EveryFewMinutes && (_view.IsOpen || _wallpaper.IsOpen) && _media.SteadyPlaying && !_locked) NextPlanet(); };
        planets.Start();

        SystemEvents.PowerModeChanged += OnPower;
        SystemEvents.SessionSwitch += OnSession;
        SystemEvents.DisplaySettingsChanged += OnDisplays;
        NetworkChange.NetworkAvailabilityChanged += OnNetwork;

        if (!demo) _ = AutoStart.Repair();
        Watchdog.Doing = "the media controls";
        _ = _media.StartAsync();
        Watchdog.Doing = "opening the view";
        ShowDesktop();
        _wallpaper.Arrange();
        if (Has("--lyrics")) ToggleLyrics(); else if (!Has("--tray") && !StoreApp.OpenedAtSignIn) ShowView();
        if (Has("--settings")) ShowSettings();
        Watchdog.Doing = "started";
    }

    // ---- colours and lyrics follow the song ----

    void PickColors()
    {
        _colors.To(_settings.CustomColors ? _settings.CustomPair : _media.Art?.Colors ?? ColorPair.Default);
        _glow.Refresh();
    }

    void OnPlaying()
    {
        if (_media.SteadyPlaying && _view.IsOpen) _glow.Flare();
        _glow.Refresh();
    }

    void OnTrack()
    {
        var t = _media.Track;
        _tray.SetSong(t is null ? null : t.Artist.Length > 0 ? $"{t.Title}, {t.Artist}" : t.Title);
        _glow.Refresh();
        // The same song again only means that a detail, such as the album, arrived late.
        if (t is not null && t.Key != _songKey)
        {
            if (_settings.Shuffle && _songKey is not null) _history.Quietly(() => _settings.Style = Settings.Another(_settings.Style, Random.Shared));
            if (_songKey is not null && _blended != t.Key) { if (_dj.On) Fly(); else if (_settings.SpaceShuffle == SpaceShuffle.EverySong) NextPlanet(); }
            // The DJ goes from lyrics to lyrics, without the cover page in between.
            if (_dj.On && _view.Page == Page.Lyrics) _view.Flow.Chosen();
            _view.Flow.NewSong();
            if (_blended != t.Key) _songSpace.NewSong(_dj.On && _songKey is not null);
            if (_dj.On) _glow.Flare();
        }
        _blended = null;
        if (t is null || t.Key != _songKey) SetLyrics(null, t is null ? LyricsState.None : LyricsState.Looking);
        if (t is not null) _songKey = t.Key;
        // Players report the new length a moment after the new title, and LRCLIB matches on it.
        LookUp(900);
    }

    /// <summary>The song that the pictures already belong to.</summary>
    string? _blended;

    /// <summary>The DJ's transition begins: the pictures set off to the next song, the lyrics follow when it takes over.</summary>
    void OnBlend()
    {
        if (_media.Coming is not { } next || next.Key == _songKey) return;
        _blended = next.Key;
        Fly();
        _songSpace.NewSong(true);
    }

    /// <summary>Where the user was before the DJ began to fly, and where it flew last.</summary>
    (SpaceBody Body, SpaceBody? Focus) _home;
    SpaceBody? _flown;

    /// <summary>With a space background every transition goes to another planet.</summary>
    void Fly()
    {
        if (_settings.Background != LyricsBackground.Space) { if (_settings.SpaceShuffle == SpaceShuffle.EverySong) NextPlanet(); return; }
        if (_settings.SpaceMatch) return;
        if (_flown is null) _home = (_settings.Space, _settings.SpaceFocus);
        NextPlanet();
        _flown = _settings.Space;
    }

    void OnDj()
    {
        if (!_dj.On)
        {
            // Unless the user has chosen something else since, everything looks as it did before.
            if (_flown is { } last && last == _settings.Space && _settings.SpaceShuffle == SpaceShuffle.Off && !_settings.SpaceMatch) _history.Quietly(() => (_settings.Space, _settings.SpaceFocus) = _home);
            _flown = null;
        }
        if (_dj.Player is { } player && !_djKnown)
        {
            _djKnown = true;
            player.LyricsReady += song => { if (_media.OwnPlayer && song == player.Current) LookUp(0); };
        }
    }
    bool _djKnown;
    LoadedSong? _worded;

    internal void ToggleDj()
    {
        if (!_dj.On) { _dj.Turn(true); ShowDj(); }
        else if (_djWindow is { IsVisible: true }) { _dj.Turn(false); _djWindow.Close(); }
        else ShowDj();
    }

    DjWindow? _djWindow;
    internal DjWindow? DjWindow => _djWindow;
    void ShowDj()
    {
        if (_djWindow is null)
        {
            _djWindow = new DjWindow(_dj, _settings, _view.AskLyrics, SkipSpotify, _view.ShowSongSetup);
            _djWindow.Closed += (_, _) => _djWindow = null;
            _djWindow.Place(_settings);
            _djWindow.Topmost = _view.IsOpen;
            _djWindow.Show();
        }
        _djWindow.Topmost = _view.IsOpen;
        if (_djWindow.WindowState == WindowState.Minimized) _djWindow.WindowState = WindowState.Normal;
        if (!LyricsWindow.Quiet) _djWindow.Activate();
    }

    void MixNow()
    {
        if (_dj.Deck is { On: true } deck) deck.Skip();
        else if (_dj is { On: true, Spotify.On: true, Other: "Spotify" }) SkipSpotify();
        else if (_dj.On) _dj.Player!.MixNow();
        else ToggleDj();
    }

    bool _deckOn;
    void OnDeck()
    {
        _songs.DjChanged();
        bool on = _dj.Deck!.On;
        if (_deckOn && !on && _dj.Deck.Note is { } note && _djWindow is not { IsVisible: true, WindowState: not WindowState.Minimized }) _tray.Notify(note);
        _deckOn = on;
    }

    /// <summary>Presses Play in Spotify through Windows, or opens it.</summary>
    async Task<bool> WakeSpotify()
    {
        if (await _system.PlayAsync("spotify")) return true;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("spotify:") { UseShellExecute = true }); return true; }
        catch (Exception ex) { Log.Write("Opening Spotify: " + ex.Message); return false; }
    }

    void SkipSpotify() { if (_media.OwnPlayer) _system.Next(); else _songs.Skip(true); }

    /// <summary>Another planet, or another of the user's photos.</summary>
    void NextPlanet()
    {
        if (_settings.Background == LyricsBackground.Space && _settings.SpaceMatch) return;
        if (_settings.Background == LyricsBackground.Space) _history.Quietly(() => (_settings.Space, _settings.SpaceFocus) = (Sky.Another(_settings.Space, Random.Shared), null));
        else if (_settings.Background == LyricsBackground.Photo && _settings.Photos.Where(p => p != _settings.Photo).ToList() is { Count: > 0 } others) _history.Quietly(() => _settings.Photo = others[Random.Shared.Next(others.Count)]);
    }

    /// <summary>Time between two planets when they change every few minutes.</summary>
    static readonly TimeSpan PlanetTime = TimeSpan.FromMinutes(4);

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
        _songSpace.SetLyrics(lyrics, state);
        _view.SetLyrics(lyrics, state);
        _wallpaper.SetLyrics(lyrics, state);
        _desktop?.SetLyrics(lyrics);
    }

    async void LookUp(int delayMs)
    {
        _lookup?.Cancel();
        _lookupOffline = false;
        // A song that has not started yet has no length to look for.
        if (_media.Track is not { } track || _media.Guessing) return;
        if (_media.OwnPlayer)
        {
            // The DJ has them ready before the song begins.
            if (_dj.Player!.Current is not { Asked: true } now || now == _worded && _lyricsState != LyricsState.Looking) return;
            _worded = now;
            var words = Make(now.Lrc, now.Pcm.Seconds);
            SetLyrics(words, words is null ? LyricsState.None : LyricsState.Found);
            return;
        }
        if (_system is DemoMedia)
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
    void KeepAwake() => Native.KeepAwake(_media.IsPlaying && !_locked && !_asleep && (_settings.KeepAwake || _view.IsOpen));

    void ShowPlayer()
    {
        _player ??= new PlayerWindow(_media, ToggleLyrics, ShowSettings) { Songs = () => SongPicker.Open(_songs, _media, _player), Skip = _songs.Skip };
        _player.Reveal();
    }

    void ToggleGlow()
    {
        _settings.Glow = !_settings.Glow;
        _settings.Update();
    }

    void ToggleDesktop()
    {
        _settings.Desktop = !_settings.Desktop;
        _settings.Update();
    }

    /// <summary>Opens or closes the lyrics over the desktop, as the settings say.</summary>
    void ShowDesktop()
    {
        if (_settings.Desktop == _desktop is not null) return;
        if (_desktop is not null) { _desktop.Close(); _desktop = null; return; }
        _desktop = new DesktopLyrics(_media, _settings, _colors);
        _desktop.SetLyrics(_lyrics);
        _desktop.Open();
        _desktop.Covered = _view.Covered;
        if (_locked || _asleep) _desktop.Suspended = true;
        if (_lookupOffline) LookUp(0);
    }

    /// <summary>Nothing is drawn where nobody can see it, and a full-screen game gets the graphics card to itself.</summary>
    void Rest()
    {
        _wallpaper.Hidden = [.. _watch.Hidden, .. _view.Covered];
        _wallpaper.Calm = _view.Calm = _glow.Calm = _watch.Game;
    }

    void SwitchStyle()
    {
        _settings.Style = (LyricsStyle)(((int)_settings.Style + 1) % Enum.GetValues<LyricsStyle>().Length);
        _settings.Update();
    }

    /// <summary>Swaps the controls and the lyrics. Without two-screen mode it starts it.</summary>
    void SwapScreens()
    {
        if (Screens.Two(_settings) is null)
        {
            if (Screens.TwoProblem() is { } problem) { _tray.Notify(problem); return; }
            Screens.SetTwo(_settings, true);
            return;
        }
        Screens.Swap(_settings);
        if (!_view.IsOpen) _view.Show();
    }

    void ToggleLyrics()
    {
        if (_view.IsTwo) { _view.Close(); return; }
        if (_view.Page == Page.Lyrics) { _view.Close(); return; }
        bool opened = !_view.IsOpen;
        _view.AskLyrics();
        // Without lyrics there is only the cover to show, so a second press closes that.
        if (!opened && _view.Page == Page.Cover) _view.Close();
    }

    void ToggleCover()
    {
        if (_view.IsTwo) { _view.Close(); return; }
        if (_view.Page == Page.Cover && (_view.Flow.Pinned || !_media.SteadyPlaying)) { _view.Close(); return; }
        _view.AskCover();
    }

    void ShowView() => _view.Show();

    /// <summary>The full-screen view has opened or closed.</summary>
    void OnView()
    {
        _glow.RestWhenPaused = _view.IsOpen;
        _glow.Refresh();
        KeepAwake();
        if (_settingsWindow is not null) _settingsWindow.Topmost = _view.IsOpen;
        if (_djWindow is not null) _djWindow.Topmost = _view.IsOpen;
        if (_view.IsOpen && _lookupOffline) LookUp(0);
    }

    void ShowSettings()
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(_settings, _media, _shortcuts);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }
        _settingsWindow.Topmost = _view.IsOpen;      // the full-screen view is always on top too
        if (_settingsWindow.WindowState == WindowState.Minimized) _settingsWindow.WindowState = WindowState.Normal;
        _settingsWindow.Activate();
    }

    // ---- sleep, lock, monitors ----

    void OnPower(object s, PowerModeChangedEventArgs e) => Dispatcher.BeginInvoke(async () =>
    {
        if (e.Mode == PowerModes.Suspend) { _asleep = true; _dj.Player?.Pause(); Suspend(); }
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
        _view.Suspended = off;
        _wallpaper.Suspended = off;
        if (_desktop is not null) _desktop.Suspended = off;
        KeepAwake();
    }

    void OnDisplays(object? s, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        // Docking fires several of these in a row; act once things settle.
        _displayDelay ??= new DispatcherTimer(TimeSpan.FromMilliseconds(600), DispatcherPriority.Normal, (_, _) =>
        {
            _displayDelay!.Stop();
            _glow.DisplaysChanged();
            _view.DisplaysChanged();
            _wallpaper.Arrange();
            if (_desktop is not null) { _desktop.Place(true); _desktop.Covered = _view.Covered; }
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
            if (_system is not DemoMedia) Log.Write("Afterglow closes");
            _dj.Dispose();
            _wallpaper.Close();
            _songs.History.Saved.Wait(1500);
            _hotkeys.Dispose();
            _glow.Dispose();
            _pulse.Dispose();
            _tray.Dispose();
            Native.KeepAwake(false);
        }
        base.OnExit(e);
    }
}
