using System.Diagnostics;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Afterglow.Core;

namespace Afterglow.Services;

/// <summary>What is playing right now. All members and events belong to the UI thread.</summary>
public abstract class MediaSource
{
    static readonly Stopwatch Watch = Stopwatch.StartNew();
    public static double Now() => Watch.Elapsed.TotalSeconds;

    protected readonly PlaybackClock Clock = new(Now);

    public Track? Track { get; private set; }
    public Artwork? Art { get; private set; }
    public bool IsPlaying => Clock.Playing;
    public virtual double Position => Clock.Position;
    public double Duration => Clock.Duration;

    // ---- while one song turns into the next ----

    /// <summary>0 to 1 while the pictures of one song turn into those of the next, otherwise null. Can be read from any thread.</summary>
    public virtual double? Blend => null;
    /// <summary>That begins now. The new cover follows at once, the new title when the new song takes over.</summary>
    public event Action? BlendStarted;
    protected void RaiseBlend() => BlendStarted?.Invoke();
    /// <summary>The song that is on its way while the one before still counts.</summary>
    public virtual Track? Coming => null;
    /// <summary>The DJ is changing the song on Spotify, or has just done so.</summary>
    public virtual Dj.Hop? Hop => null;
    /// <summary>What comes next, if that is known.</summary>
    public virtual UpNext? Next_ => null;
    /// <summary>The lyrics leave room for a card with the next song.</summary>
    public virtual bool KeepsCard => false;
    /// <summary>Afterglow plays this itself.</summary>
    public virtual bool OwnPlayer => false;
    internal void JumpTo(double seconds) => SeekTo(seconds);

    public event Action? TrackChanged;
    public event Action? ArtChanged;
    /// <summary>The cover belongs to the song that plays. Also when it is the same as before, as within an album.</summary>
    public event Action? ArtSettled;
    public event Action? StateChanged;
    public event Action? DurationChanged;

    /// <summary>Like IsPlaying, but ignores pauses shorter than half a second, which players make between songs.</summary>
    public bool SteadyPlaying { get; private set; }
    public event Action? SteadyChanged;
    DispatcherTimer? _pause;

    void Steady(bool playing)
    {
        _pause?.Stop();
        if (playing == SteadyPlaying) return;
        if (playing) { SteadyPlaying = true; SteadyChanged?.Invoke(); return; }
        _pause ??= new DispatcherTimer(TimeSpan.FromSeconds(0.5), DispatcherPriority.Normal, (_, _) =>
        {
            _pause!.Stop();
            SteadyPlaying = false;
            SteadyChanged?.Invoke();
        }, Dispatcher.CurrentDispatcher);
        _pause.Start();
    }

    /// <summary>Whether the player lets others move the song position.</summary>
    public bool CanSeek { get; private set; }
    /// <summary>Jumps forwards or backwards within the song.</summary>
    public void SeekBy(double seconds)
    {
        if (!CanSeek || Track is null) return;
        double to = Math.Max(0, Position + seconds);
        SeekTo(Duration > 0 ? Math.Min(to, Math.Max(0, Duration - 1)) : to);
    }
    protected virtual void SeekTo(double seconds) { }
    public abstract Volume Volume { get; }

    public abstract Task StartAsync();
    /// <summary>Presses Play in a player that Windows knows, whichever one is shown. False when it isn't there.</summary>
    public virtual Task<bool> PlayAsync(string app) => Task.FromResult(false);
    /// <summary>Presses Pause there. False when it isn't there.</summary>
    public virtual Task<bool> PauseAsync(string app) => Task.FromResult(false);
    public abstract void PlayPause();
    public abstract void Next();
    public abstract void Previous();
    /// <summary>Reconnects after sleep.</summary>
    public virtual void Reconnect() { }

    protected void SetTrack(Track? track) { Track = track; TrackChanged?.Invoke(); }
    protected void SetArt(Artwork? art) { Art = art; ArtChanged?.Invoke(); if (art is not null) ArtSettled?.Invoke(); }
    protected void KeepArt() { if (Art is not null) ArtSettled?.Invoke(); }

    /// <summary>The song shown was chosen here, and the player has not confirmed it yet.</summary>
    public virtual bool Guessing => false;
    /// <summary>Shows a song that was just asked for, without waiting for the player.</summary>
    /// <param name="cover">A small one will do; the player's own replaces it.</param>
    /// <param name="passing">Titles that the player goes through on its way there.</param>
    public virtual void Expect(string title, string artist, BitmapSource? cover, IReadOnlyList<string>? passing = null) { }
    /// <summary>It will not come after all.</summary>
    public virtual void Unexpect() { }

    protected void SetPlaying(bool playing)
    {
        if (playing == Clock.Playing) return;
        Clock.SetPlaying(playing);
        StateChanged?.Invoke();
        Steady(playing);
    }

    protected void SetCanSeek(bool can)
    {
        if (can == CanSeek) return;
        CanSeek = can;
        StateChanged?.Invoke();
    }

    protected void SetDuration(double seconds)
    {
        if (Math.Abs(seconds - Clock.Duration) < 0.5) return;
        Clock.Duration = seconds;
        DurationChanged?.Invoke();
    }
}

/// <param name="In">Seconds until the change begins.</param>
public sealed record UpNext(string Title, string Artist, BitmapSource? Cover, double In);

/// <summary>Album art plus everything derived from it, computed once per song.</summary>
public sealed record Artwork(BitmapSource Image, BitmapSource Blurred, ColorPair Colors);
