using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>Shows the right scene for the moment: the chosen lyrics style, the title of the song, or a resting note.</summary>
sealed class LyricsStage : Canvas
{
    /// <summary>Words start moving slightly early so they have arrived when they are sung.</summary>
    public const double Lead = 0.10;
    /// <summary>Gaps longer than this show the song title (intro) or a resting note.</summary>
    const double LongGap = 4;

    /// <summary>What is on the stage: nothing, a phrase (Index), a sky of stars or a wheel (first word), a conversation, the title card or the resting note.</summary>
    readonly record struct Scene(char Kind, int Index);
    static readonly Scene Empty = new(' ', 0), Title_ = new('T', 0), Rest = new('R', 0);

    LyricScene? _current, _leaving;
    double _leaveStart, _leavingFrom, _colorTime;
    Color _color;
    Scene _scene;
    LyricsTimeline? _lyrics;
    Track? _track;
    LyricsStyle _style;
    StarPlan? _plan;
    WheelPlan? _wheel;
    ChatPlan? _chat;
    PosterPlan? _poster;
    StageLayout? _layout;

    /// <summary>Asked for again after every Reset.</summary>
    public required Func<StageLayout> Layout_ { get; init; }
    /// <summary>Whether the words are over a picture, which needs lighter colours.</summary>
    public bool OnPicture { get; set; }
    /// <summary>The words of a new song wait until the last ones of the old song have gone.</summary>
    public bool Gently { get; set; }
    bool _waits;
    /// <summary>Only the lyrics themselves: no title card and no resting note.</summary>
    public bool Bare { get; init; }

    public bool Leaving => _leaving is not null;
    public LyricScene? Current => _current;
    internal double? PhraseStart => _scene.Kind == 'P' ? _lyrics!.Phrases[_scene.Index].Start : null;

    public void SetLyrics(LyricsTimeline? lyrics)
    {
        (_lyrics, _plan, _wheel, _chat, _poster) = (lyrics, null, null, null, null);
        // Still fading out from a moment ago: it goes on doing that.
        if (Gently && _waits && _leaving is not null && _current is null) return;
        Swap(Empty);
        _waits = Gently;
    }

    /// <summary>Plans everything again for another size, font or style.</summary>
    public void Reset()
    {
        (_layout, _plan, _wheel, _chat, _poster) = (null, null, null, null, null);
        _scene = new Scene('?', 0);
    }

    /// <summary>The same, for a change the user is trying out: what is on screen is replaced at once, at the same moment of the song.</summary>
    public void Relay()
    {
        Reset();
        _relaid = true;
    }
    bool _relaid;
    double _idle, _last = double.NaN;

    /// <summary>Drops everything at once.</summary>
    public void Clear()
    {
        if (_scene.Kind == ' ' && _leaving is null) return;
        Swap(Empty);
        Swap(Empty);              // twice also drops what was fading out
    }

    /// <param name="open">The lyrics page is showing, so a song without lyrics shows its title.</param>
    public void Update(double t, Track? track, LyricsStyle style, ColorFade colors, bool open, bool drawing)
    {
        double now = MediaSource.Now();
        t += Lead;
        if (style != _style) { _style = style; Reset(); }
        _track = track;
        _layout ??= Layout_();
        if (_layout.Width <= 0) return;
        if (_leaving is null || !drawing) _waits = false;
        var next = _waits ? Empty : Choose(t, open);
        if (next != _scene) Swap(next);
        // The time since the last swap drives the fade-out, so finish it at once if nothing will redraw.
        AnimateLeaving(drawing ? (now - _leaveStart) / (_leaving?.ExitTime ?? 1) : 1);

        // A new colour means redrawing the letters, so take a dozen steps per fade rather than sixty.
        var pair = colors.Current;
        if (!colors.Active || now - _colorTime > 0.08) (_color, _colorTime) = (OnPicture ? Palette.OnPicture(pair.A) : Palette.ForText(pair.A), now);
        // While a paused song needs no frames, floating things stand still, and carry on from there.
        if (now - _last > 0.5) _idle += now - _last;
        _last = now;
        _current?.Update(new Moment(t, now - _idle, _color, pair, drawing));
    }

    Scene Choose(double t, bool open)
    {
        if (_track is null || _lyrics is null) return open && !Bare ? Title_ : Empty;
        switch (_style)
        {
            case LyricsStyle.Constellation:
                _plan ??= PlanStars();
                int word = _plan.IndexAt(t);
                if (word >= 0 && t < StarField.EndOf(_plan, word)) return new Scene('S', _plan.SectionOf(word).From);
                break;
            case LyricsStyle.Fisheye:
                _wheel ??= new WheelPlan(_lyrics);
                int chunk = _wheel.IndexAt(t);
                if (chunk >= 0 && t < FisheyeScene.EndOf(_wheel, chunk)) return new Scene('F', _wheel.SectionOf(chunk).From);
                break;
            case LyricsStyle.Poster:
                _poster ??= new PosterPlan(_lyrics);
                if (_poster.Find(t) is >= 0 and int block) return new Scene('O', block);
                break;
            case LyricsStyle.Chat:
                _chat ??= new ChatPlan(_lyrics, Bare ? "" : _track.Title, Bare ? "" : _track.Artist);
                if (t < ChatScene.EndOf(_chat)) return new Scene('C', 0);
                break;
            default:
                if (_lyrics.Find(t) is >= 0 and int i) return new Scene('P', i);
                break;
        }
        if (Bare) return Empty;
        double next = _lyrics.NextStart(t);
        if (t < _lyrics.Phrases[0].Start) return next > 1.5 && next - t > 0.5 ? Title_ : Empty;
        if (double.IsInfinity(next)) return Title_;
        // Short gaps stay dark; long instrumental parts get a resting note.
        int before = -1;
        for (int k = 0; k < _lyrics.Phrases.Count && _lyrics.Phrases[k].Start <= t; k++) before = k;
        double end = _lyrics.Phrases[before].End;
        return next - end > LongGap && next - t > 0.5 ? Rest : Empty;
    }

    /// <summary>Words stay clear of the clock, the controls and the glowing edge.</summary>
    StarPlan PlanStars()
    {
        var l = _layout!;
        double edge = 34 * l.Unit, drift = StarField.DriftLimit * l.Unit + 2;
        return new StarPlan(_lyrics!, l.Moved ? l.Free : new Rect(edge, edge, l.Width - edge * 2, l.Height - edge * 2), [.. l.Taken.Select(r => Rect.Inflate(r, drift, drift))],
            190 * l.Unit * l.TextSize, s => WordArt.Measure(l.Face, s));
    }

    void Swap(Scene next)
    {
        if (_leaving is not null) Children.Remove(_leaving);
        bool relaid = _relaid;
        _relaid = false;
        if (relaid && _current is not null) { Children.Remove(_current); _current = null; }
        _leaving = _current;
        _leavingFrom = _leaving?.Opacity ?? 1;
        _leaveStart = MediaSource.Now();
        _scene = next;
        _current = _layout is null || _layout.Width <= 0 ? null : next.Kind switch
        {
            'P' => new FocusScene(_layout, _lyrics!.Phrases[next.Index]),
            'S' => new StarField(_plan!, next.Index, _layout),
            'F' => new FisheyeScene(_wheel!, next.Index, _layout),
            'C' => new ChatScene(_chat!, _layout),
            'O' => new PosterScene(_poster![next.Index], _layout),
            'T' => new CardScene(_layout, _track?.Title ?? "Nothing playing", _track?.Artist ?? "", relaid),
            'R' => new CardScene(_layout, null, "", relaid),
            _ => null,
        };
        if (_current is not null) Children.Add(_current);
    }

    void AnimateLeaving(double p)
    {
        if (_leaving is null) return;
        if (p >= 1)
        {
            Children.Remove(_leaving);
            _leaving = null;
            return;
        }
        _leaving.Opacity = _leavingFrom * (1 - p);
        if (_leaving.Lifts) _leaving.RenderTransform = new TranslateTransform(0, -p * p * 60 * (_layout?.Unit ?? 1));
    }
}
