using System.Runtime.InteropServices;
using System.Windows.Threading;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Glow;

/// <summary>
/// Runs the edge light. Windows are managed on the UI thread; drawing happens on its own thread,
/// in step with the screen, and that thread sleeps whenever the light has faded out.
/// </summary>
public sealed class GlowController : IDisposable
{
    /// <summary>How far the light stays up while a song is paused on the cover page.</summary>
    const double RestLevel = 0.36;
    const double FadeIn = 0.8, FadeOut = 1.0, LapSeconds = 52, ChaseSeconds = 9, SplitSeconds = 13, LiquidSeconds = 13, MinFrame = 0.011;

    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    [DllImport("kernel32.dll")] static extern nint GetCurrentThread();
    [DllImport("kernel32.dll")] static extern bool SetThreadInformation(nint thread, int kind, ref PowerThrottling info, int size);
    struct PowerThrottling { public uint Version, Control, State; }

    readonly Settings _settings;
    readonly MediaSource _media;
    readonly AudioPulse _pulse;
    readonly ColorFade _colors;
    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly object _gate = new();                       // guards the strips while a frame is drawn
    readonly AutoResetEvent _wake = new(false);
    readonly GlowPainter _painter = new();
    List<GlowStrip> _strips = [];
    volatile bool _wanted, _rest, _running, _quit, _flareNow;
    double _fade, _lap, _motion, _flare, _drive, _travel, _wave;
    (string, int) _layout;
    int _frames;
    GlowMode _travelMode = GlowMode.Liquid;
    readonly BeatFlash _beats = new();
    /// <summary>How much of the light belongs to Beat Flash, so that switching to and from it is not a flash itself.</summary>
    double _flashing;

    public GlowController(Settings settings, MediaSource media, AudioPulse pulse, ColorFade colors)
    {
        (_settings, _media, _pulse, _colors) = (settings, media, pulse, colors);
        new Thread(Loop) { IsBackground = true, Name = "Glow", Priority = ThreadPriority.AboveNormal }.Start();
    }

    /// <summary>Set while the session is locked or the PC sleeps.</summary>
    public bool Suspended { get; set; }
    /// <summary>Set while the full-screen view is open: a paused song then leaves a dim, still light instead of none.</summary>
    public bool RestWhenPaused { get; set; }
    /// <summary>Set while a full-screen game runs: the light stands still, which costs nothing.</summary>
    public bool Calm { get => _calm; set { if (value == _calm) return; _calm = value; Refresh(); } }
    volatile bool _calm;
    GlowMode Mode => _calm ? GlowMode.Still : _settings.Mode;
    /// <summary>Brightens the light for a moment, when the cover wakes up.</summary>
    public void Flare() => _flareNow = true;
    public bool Running => _running;
    internal IReadOnlyList<GlowStrip> Strips => _strips;
    internal int Frames => _frames;

    double Wanted => _settings.Spread * 1.3 + _settings.Thickness * 3;
    /// <summary>The strips grow in steps, so that dragging a slider does not replace the windows all the time.</summary>
    int Room => (int)Math.Ceiling(Wanted / 24) * 24;
    (string, int) Layout => (string.Join("|", Lit.Select(d => d.Key + (Inside(d) is null ? "" : "*"))), Room);
    /// <summary>Every display has the light, unless it is switched off.</summary>
    IEnumerable<Display> Lit => Screens.Roles(_settings).Where(r => r.Role != ScreenRole.Off).Select(r => r.Display);

    /// <summary>The full-screen views that cover a display now, and which one.</summary>
    readonly Dictionary<GlowLayer, string> _views = [];
    GlowLayer? Inside(Display d) => _views.FirstOrDefault(v => v.Value == d.Key).Key;

    /// <summary>A view covers this display now, so the light there becomes a part of its picture; null when it no longer does.</summary>
    internal void Cover(GlowLayer view, string? display)
    {
        if (_views.GetValueOrDefault(view) == display) return;
        if (display is null) _views.Remove(view); else _views[view] = display;
        if (_running) Rebuild(); else view.Set([]);
    }

    /// <summary>Call after anything that may affect the light.</summary>
    public void Refresh()
    {
        bool allowed = _settings.Glow && !Suspended && Lit.Any();
        _wanted = allowed && _media.SteadyPlaying;
        _rest = allowed && RestWhenPaused && _media.Track is not null;
        if (_running && _layout != Layout) Rebuild();
        if (_running)
        {
            if (_wanted && Mode != GlowMode.Still) _pulse.Start(); else if (_wanted || _rest) _pulse.Stop();
            _wake.Set();                 // it may be resting
            return;
        }
        if (!_wanted && !_rest) return;
        if (_strips.Count == 0 || _layout != Layout) Rebuild();
        if (_wanted && Mode != GlowMode.Still) _pulse.Start();
        _running = true;
        _wake.Set();
    }

    /// <summary>Monitors were added, removed, resized or rescaled.</summary>
    public void DisplaysChanged()
    {
        _layout = default;
        if (_running) { Rebuild(); _wake.Set(); } else Clear();
    }

    void Rebuild()
    {
        var old = _strips;
        _layout = Layout;
        var strips = new List<GlowStrip>();
        var lit = new HashSet<GlowLayer>();
        foreach (var display in Lit)
        {
            var view = Inside(display);
            // Such soft light needs only every second pixel. The graphics card fills in the rest, which it does not do for windows.
            var d = view is null ? display : display with { Width = (display.Width + 1) / 2, Height = (display.Height + 1) / 2, Scale = display.Scale / 2 };
            int depth = Math.Min(Reach(d), Math.Min(d.Width, d.Height) / 2);
            GlowStrip[] four =
            [
                new(d, 0, 0, d.Width, depth, view), new(d, 0, d.Height - depth, d.Width, depth, view),
                new(d, 0, depth, depth, d.Height - 2 * depth, view), new(d, d.Width - depth, depth, depth, d.Height - 2 * depth, view),
            ];
            view?.Set(four);
            if (view is not null) lit.Add(view);
            strips.AddRange(four);
        }
        lock (_gate)
        {
            _strips = strips;
            // The new windows carry on where the old ones were, so the change can't be seen.
            if (_running) Draw(0); else foreach (var s in strips) s.Present();
            foreach (var s in strips) s.Show(true);
        }
        foreach (var v in _shown) if (!lit.Contains(v)) v.Set([]);
        _shown = lit;
        // A view shows its light a frame or two later than a window does, so the windows it replaces wait for it.
        if (lit.Count > 0 && old.Any(s => s.HasWindow)) After(old); else foreach (var s in old) s.Dispose();
    }

    HashSet<GlowLayer> _shown = [];

    static async void After(List<GlowStrip> old)
    {
        await Task.Delay(50);
        foreach (var s in old) s.Dispose();
    }

    int Reach(Display d) => (int)Math.Ceiling(Room * d.Scale);

    void Clear()
    {
        List<GlowStrip> old;
        lock (_gate) { old = _strips; _strips = []; }
        foreach (var v in _shown) v.Set([]);
        _shown = [];
        foreach (var s in old) s.Dispose();
    }

    // ---- render thread ----

    void Loop()
    {
        // Windows 11 slows down apps without a window in front. This thread has a frame to deliver
        // every 16 ms, so it opts out. (Windows 10 before 1709 ignores the request.)
        var normal = new PowerThrottling { Version = 1, Control = 1, State = 0 };
        SetThreadInformation(GetCurrentThread(), 3, ref normal, Marshal.SizeOf<PowerThrottling>());
        double last = 0, raised = 0;
        while (!_quit)
        {
            if (!_running)
            {
                _wake.WaitOne();
                last = MediaSource.Now();
                continue;
            }
            // Waits for the next screen refresh. It can return at once when the screen is off.
            if (DwmFlush() != 0) Thread.Sleep(16);
            double now = MediaSource.Now(), dt = now - last;
            if (dt < MinFrame) { Thread.Sleep(1); continue; }      // about 75 fps is plenty on fast screens
            last = now;
            dt = Math.Min(dt, 0.1);
            bool wanted = _wanted;
            double goal = wanted ? 1 : _rest ? RestLevel : 0;
            _fade = _fade < goal ? Math.Min(goal, _fade + dt / FadeIn) : Math.Max(goal, _fade - dt / FadeOut);
            _motion = Math.Clamp(_motion + (wanted ? dt / FadeIn : -dt / FadeOut), 0, 1);
            if (_flareNow) { _flareNow = false; _flare = 1; }
            try
            {
                lock (_gate)
                {
                    Draw(dt);
                    if (now - raised > 2) { raised = now; foreach (var s in _strips) s.Raise(); }
                }
            }
            catch (Exception ex) { Log.Write("Glow", ex); Thread.Sleep(500); }
            Interlocked.Increment(ref _frames);
            if (_fade == 0 && !wanted) { _running = false; _ui.BeginInvoke(Stopped); }
            else if (_fade == goal && (wanted ? Mode == GlowMode.Still && _motion == 1 && _travel == 0 && _flashing == 0 : _motion == 0) && _flare == 0 && !_flareNow && !_colors.Active)
            {
                // Dim and still, or simply still: nothing changes, so stop drawing and only keep the strips in front.
                while (!_wake.WaitOne(2000)) lock (_gate) foreach (var s in _strips) s.Raise();
                last = MediaSource.Now();
            }
        }
    }

    void Draw(double dt)
    {
        var mode = Mode;
        bool travels = mode is GlowMode.Chase or GlowMode.Split or GlowMode.Liquid;
        double bass = mode == GlowMode.Still ? 0.3 * _motion : _pulse.Next(dt) * _motion, fade = _fade * _fade * (3 - 2 * _fade), power = _settings.Intensity;
        // The speed follows the beat through a slower filter: it surges with the music without jerking.
        _drive += (bass - _drive) * (1 - Math.Exp(-dt / 0.18));
        double lap = mode switch { GlowMode.Chase => (0.55 + 2.2 * _drive) / ChaseSeconds, GlowMode.Split => (0.55 + 2.2 * _drive) / SplitSeconds, GlowMode.Liquid => (0.65 + 1.5 * _drive) / LiquidSeconds, GlowMode.Pulse or GlowMode.Flash => 1 / LapSeconds, _ => 0 };
        _lap = (_lap + dt * _motion * lap) % 1;
        _travel = Math.Clamp(_travel + (travels && _wanted ? dt : -dt) / 0.8, 0, 1);
        _wave = (_wave + dt * _motion * (0.16 + 0.34 * _drive)) % 1000;
        _flare *= Math.Exp(-dt / 0.9);
        if (_flare < 0.005) _flare = 0;
        // Between beats the border is dim and even; a strong beat lifts all of it at once.
        _flashing = Math.Clamp(_flashing + (mode == GlowMode.Flash ? dt : -dt) / 0.6, 0, 1);
        double beat = mode == GlowMode.Flash ? _beats.Next(bass, dt) * (_settings.FlashOn ? _settings.FlashStrength : 0) * _motion : 0;
        if (mode == GlowMode.Flash) bass = 0;
        double line = 0.72 + 0.4 * bass, halo = 0.34 + 0.5 * bass;
        line += (0.34 + 0.75 * beat - line) * _flashing;
        halo += (0.20 + 0.85 * beat - halo) * _flashing;
        var colors = _colors.Current;
        if (!_settings.TwoColors) colors = new ColorPair(colors.A, colors.A);
        if (travels) _travelMode = mode;         // so that leaving Chase fades from Chase
        // The waves of Liquid reach much further than an even line, and are thin again in between.
        bool liquid = _travelMode == GlowMode.Liquid;
        double thick = liquid ? 3.6 : 1, wide = liquid ? 1.9 : 1;
        bool ready = false;
        foreach (var s in _strips)
        {
            double scale = s.Display.Scale;
            var look = new GlowLook(colors, _lap,
                Thickness: _settings.Thickness * scale * thick * (0.75 + (liquid ? 0.35 : 0.9) * bass + 0.7 * beat + 0.5 * _flare),
                HaloLength: _settings.Spread * scale * wide * (0.24 + (liquid ? 0.08 : 0.20) * bass + (liquid ? 0.12 : 0.24) * beat + 0.08 * _flare),
                Line: Math.Min(1, fade * power * (line + 0.4 * _flare)),
                Halo: fade * power * (halo + 0.4 * _flare),
                Mode: _travelMode, Balance: _settings.Balance, Travel: _travel, Wave: _wave, Bass: Math.Min(1, bass + 0.5 * _flare));
            if (!ready) { ready = true; _painter.Prepare(look); }
            _painter.Paint(s, look, Math.Min(Wanted * scale, Math.Min(s.Width, s.Height)));
            s.Present();
        }
    }

    // ---- UI thread ----

    void Stopped()
    {
        if (_running) return;
        Refresh();                 // playback may have resumed on the very last frame
        if (_running) return;
        _pulse.Stop();
        Clear();
    }

    /// <summary>Ends drawing at once, without the fade.</summary>
    public void StopNow()
    {
        _wanted = _running = false;
        _rest = false;
        lock (_gate) _fade = _motion = 0;
        _wake.Set();
        _pulse.Stop();
        Clear();
    }

    public void Dispose()
    {
        StopNow();
        _quit = true;
        _wake.Set();
    }
}
