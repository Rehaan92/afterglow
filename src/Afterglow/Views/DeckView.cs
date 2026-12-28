using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Afterglow.Core;
using Afterglow.Dj;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>The sound around the needle. It moves from right to left, and the needle stands in the middle.</summary>
sealed class WaveView : FrameworkElement
{
    const double Seconds = 8, Step = 0.03;
    static readonly Pen Needle = Line(Color.FromRgb(255, 255, 255), 2), Beat = Line(Color.FromArgb(38, 255, 255, 255), 1), Bar = Line(Color.FromArgb(100, 255, 255, 255), 1);
    static readonly Brush Sung = Solid(Color.FromArgb(150, 255, 255, 255)), Change = Solid(Color.FromArgb(34, 255, 255, 255)), Back = Solid(Color.FromArgb(0x12, 255, 255, 255));
    LoadedSong? _song;
    double _at;
    Span? _mix;
    Brush _deep = Brushes.White, _light = Brushes.White;

    public WaveView() => (ClipToBounds, IsHitTestVisible) = (true, false);

    static Pen Line(Color c, double w) { var p = new Pen(Solid(c), w); p.Freeze(); return p; }
    static Brush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public void Colour(Color c)
    {
        _deep = Solid(c);
        _light = Solid(Color.FromRgb((byte)(c.R + (255 - c.R) * 0.65), (byte)(c.G + (255 - c.G) * 0.65), (byte)(c.B + (255 - c.B) * 0.65)));
        InvalidateVisual();
    }

    /// <param name="mix">The part of the song in which it is mixed with the other one.</param>
    public void Show(LoadedSong? song, double at, Span? mix)
    {
        if (song == _song && at == _at && mix == _mix) return;
        (_song, _at, _mix) = (song, at, mix);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, half = Seconds / 2, wide = w / Seconds, middle = (h - 5) / 2;
        dc.DrawRoundedRectangle(Back, null, new Rect(0, 0, w, h), 8, 8);
        if (_song is not { Detail: { } d } s || w < 10) return;
        double X(double t) => (t - _at + half) * wide;
        if (_mix is { } m && m.To > _at - half && m.From < _at + half) dc.DrawRectangle(Change, null, new Rect(new Point(Math.Max(0, X(m.From)), 0), new Point(Math.Min(w, X(m.To)), h)));
        if (s.Facts.HasBeat)
        {
            double from = Math.Ceiling(s.Facts.BeatAt(Math.Max(s.Facts.Start, _at - half))), to = s.Facts.BeatAt(Math.Min(s.End, _at + half));
            for (double b = from; b <= to && b < from + 60; b++) { double x = Math.Round(X(s.Facts.TimeOf(b))) + 0.5; dc.DrawLine(b % 4 == 0 ? Bar : Beat, new Point(x, 0), new Point(x, h - 5)); }
        }
        // The columns belong to moments of the song and not to places on the screen, so they don't flicker while they move.
        StreamGeometry deep = new(), light = new();
        using (var a = deep.Open()) using (var b = light.Open())
        {
            int first = Math.Max(0, (int)((_at - half) / Step)), last = (int)((_at + half) / Step), count = d.Length / 3;
            for (int i = first; i <= last; i++)
            {
                int from = (int)(i * Step * 100), low = 0, mid = 0, high = 0;
                if (from >= count) break;
                for (int k = from; k < Math.Min(count, from + 3); k++) (low, mid, high) = (Math.Max(low, d[k * 3]), Math.Max(mid, d[k * 3 + 1]), Math.Max(high, d[k * 3 + 2]));
                double x = X(i * Step), wideness = Step * wide * 0.7;
                Column(a, x, wideness, middle, Math.Max(1, Math.Max(low, mid * 0.8) / 255.0 * middle * 0.96));
                Column(b, x, wideness, middle, Math.Max(high * 0.75, mid * 0.45) / 255.0 * middle * 0.9);
            }
        }
        deep.Freeze();
        light.Freeze();
        dc.DrawGeometry(_deep, null, deep);
        dc.DrawGeometry(_light, null, light);
        foreach (var v in s.Facts.Voice)
        {
            if (v.To < _at - half) continue;
            if (v.From > _at + half) break;
            dc.DrawRectangle(Sung, null, new Rect(new Point(Math.Max(0, X(v.From)), h - 3), new Point(Math.Min(w, X(v.To)), h - 1)));
        }
        dc.DrawLine(Needle, new Point(w / 2, 0), new Point(w / 2, h));
    }

    static void Column(StreamGeometryContext g, double x, double w, double middle, double high)
    {
        g.BeginFigure(new Point(x, middle - high), true, true);
        g.LineTo(new Point(x + w, middle - high), false, false);
        g.LineTo(new Point(x + w, middle + high), false, false);
        g.LineTo(new Point(x, middle + high), false, false);
    }
}

/// <summary>The whole song in one line, with the part that has been heard. A click goes to another place.</summary>
sealed class SongLineView : FrameworkElement
{
    static readonly Brush Rest = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)), Back = new SolidColorBrush(Color.FromArgb(1, 255, 255, 255));
    Geometry? _shape;
    (LoadedSong?, byte[]?, double) _of;
    LoadedSong? _song;
    double _share;
    Brush _heard = Brushes.White;
    public event Action<double>? Clicked;

    public void Colour(Color c) { _heard = new SolidColorBrush(c); _heard.Freeze(); InvalidateVisual(); }
    public void Show(LoadedSong? song, double at)
    {
        double share = song is null ? 0 : Math.Round(Math.Clamp(at / Math.Max(1, song.Pcm.Seconds), 0, 1) * ActualWidth) / Math.Max(1, ActualWidth);
        if (song == _song && share == _share) return;
        (_song, _share) = (song, share);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Back, null, new Rect(0, 0, w, h));
        if (_song is not { } s || s.Facts.Shape.Length < 3 || w < 10) return;
        if (_of != (s, s.Facts.Shape, w))
        {
            _of = (s, s.Facts.Shape, w);
            var g = new StreamGeometry();
            using (var c = g.Open())
                for (double x = 0; x < w; x += 3)
                {
                    int i = Math.Min(s.Facts.Shape.Length / 3 - 1, (int)(x / w * (s.Facts.Shape.Length / 3))) * 3;
                    double high = Math.Max(1.5, Math.Max(s.Facts.Shape[i], s.Facts.Shape[i + 1]) / 255.0 * h);
                    c.BeginFigure(new Point(x, h - high), true, true);
                    c.LineTo(new Point(x + 2, h - high), false, false);
                    c.LineTo(new Point(x + 2, h), false, false);
                    c.LineTo(new Point(x, h), false, false);
                }
            g.Freeze();
            _shape = g;
        }
        dc.DrawGeometry(Rest, null, _shape);
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w * _share, h)));
        dc.DrawGeometry(_heard, null, _shape);
        dc.Pop();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { if (_song is not null) Clicked?.Invoke(e.GetPosition(this).X / Math.Max(1, ActualWidth) * _song.Pcm.Seconds); e.Handled = true; }
}

/// <summary>One of the two decks: the record, what is on it, and its sound.</summary>
sealed class DeckView : Border
{
    readonly RotateTransform _turn = new();
    readonly System.Windows.Shapes.Ellipse _label;
    readonly TextBlock _title, _artist, _state, _key, _left, _none;
    readonly DockPanel _facts;
    readonly DjPlayer _player;
    readonly int _deck;
    LoadedSong? _song;
    Artwork? _art;
    double _angle;

    public WaveView Wave { get; } = new() { Height = 74, Margin = new Thickness(0, 10, 0, 0) };
    public SongLineView Whole { get; } = new() { Height = 22, Margin = new Thickness(0, 6, 0, 0), Cursor = Cursors.Hand, ToolTip = "Click to jump there" };
    public Button Speed { get; }
    public string TitleText => _title.Text;
    public string LeftText => _left.Text;
    public string KeyText => _key.Text;
    public string StateText => _state.Text;
    public double Angle => _angle;
    public LoadedSong? Song => _song;
    /// <summary>The user wants to correct the speed.</summary>
    public event Action<DeckView>? Correct;

    public DeckView(DjPlayer player, int deck, FrameworkElement styles)
    {
        (_player, _deck) = (player, deck);
        (Background, CornerRadius, Padding) = (new SolidColorBrush(Color.FromArgb(0x0F, 255, 255, 255)), new CornerRadius(16), new Thickness(14));
        FontFamily display = (FontFamily)styles.FindResource("DisplayFont");
        TextBlock Text(double size, byte strength, FontWeight weight) => new() { FontSize = size, FontWeight = weight, FontFamily = display, Foreground = new SolidColorBrush(Color.FromArgb(strength, 255, 255, 255)), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };

        // The record, with the cover as its label
        const double side = 104;
        _label = new() { Width = side * 0.80, Height = side * 0.80, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(_label, BitmapScalingMode.HighQuality);
        var record = new Grid { Width = side, Height = side, RenderTransform = _turn, RenderTransformOrigin = new Point(0.5, 0.5) };
        record.Children.Add(new System.Windows.Shapes.Ellipse { Fill = new SolidColorBrush(Color.FromRgb(10, 10, 14)), Stroke = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)), StrokeThickness = 1 });
        record.Children.Add(_label);
        record.Children.Add(new System.Windows.Shapes.Ellipse { Width = 12, Height = 12, Fill = new SolidColorBrush(Color.FromRgb(19, 18, 25)), Stroke = new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), StrokeThickness = 1.5 });

        (_title, _artist, _state) = (Text(18, 0xFF, FontWeights.SemiBold), Text(13.5, 0xC0, FontWeights.Normal), Text(11, 0xB0, FontWeights.SemiBold));
        (_key, _left, _none) = (Text(14, 0xE8, FontWeights.SemiBold), Text(20, 0xFF, FontWeights.SemiBold), Text(14, 0x90, FontWeights.Normal));
        _left.Typography.NumeralAlignment = FontNumeralAlignment.Tabular;
        Speed = new Button { Style = (Style)styles.FindResource("GlassButton"), Height = 28, Padding = new Thickness(12, 0, 12, 0), MinWidth = 86, ToolTip = "Wrong speed? Click to correct it or to tap the beat" };
        Speed.Click += (_, _) => Correct?.Invoke(this);
        _key.Margin = new Thickness(14, 0, 0, 0);
        _key.TextTrimming = TextTrimming.CharacterEllipsis;
        _key.ToolTip = "The musical key. Neighbouring numbers go well together.";
        DockPanel.SetDock(Speed, Dock.Left);
        _facts = new DockPanel { Margin = new Thickness(0, 10, 0, 0), Children = { Speed, _key } };
        var words = new StackPanel { Margin = new Thickness(16, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _state, _title, _artist, _facts } };
        _left.VerticalAlignment = VerticalAlignment.Top;
        var top = new DockPanel();
        DockPanel.SetDock(record, Dock.Left);
        DockPanel.SetDock(_left, Dock.Right);
        top.Children.Add(record);
        top.Children.Add(_left);
        top.Children.Add(words);
        Child = new StackPanel { Children = { top, Wave, Whole } };
        Whole.Clicked += t => { if (_song is not null && _song == _player.Current) _player.Seek(t); };
        AutomationProperties.SetName(Speed, $"Speed of deck {"AB"[deck]}");
        Colour(ColorPair.Default);
        Show(null);
    }

    void Colour(ColorPair colours)
    {
        var c = Palette.ForText(_deck == 0 ? colours.A : colours.B);
        Wave.Colour(c);
        Whole.Colour(c);
    }

    void Show(LoadedSong? song)
    {
        _song = song;
        Title();
        Paint();
    }

    void Title()
    {
        _title.Text = _song?.Song.Title ?? $"Deck {"AB"[_deck]}";
        _title.ToolTip = _song?.Song.Title;
        _artist.Text = _song?.Song.Artist ?? "Empty";
        _facts.Visibility = _song is null ? Visibility.Hidden : Visibility.Visible;
        _left.Visibility = _song is null ? Visibility.Hidden : Visibility.Visible;
        if (_song is null) _state.Text = "";
    }

    void Paint()
    {
        _art = _song?.Art;
        _label.Fill = _art is null ? new SolidColorBrush(Color.FromRgb(46, 44, 56)) : new ImageBrush(_art.Image) { Stretch = System.Windows.Media.Stretch.UniformToFill };
        Colour(_art?.Colors ?? ColorPair.Default);
    }

    /// <summary>With every picture.</summary>
    public void Frame(in MixMoment m, double dt)
    {
        var song = _player.Mixer.Song(_deck);
        if (song != _song) Show(song);
        else if (song?.Art != _art) Paint();
        bool plays = m.Playing(_deck) && !m.Paused;
        double at = song is null ? 0 : m.Position(_deck), rate = m.Rate(_deck);
        // A record makes 33 turns a minute.
        if (plays) { _angle = (_angle + dt * 200 * rate) % 360; _turn.Angle = _angle; }
        Span? mix = null;
        var plan = m.Plan ?? _player.Mixer.Armed;
        if (song is not null && plan is not null && !plan.ByUser && plan.Seconds > 0)
            mix = plan.From == song ? new Span(plan.StartA, plan.StartA + plan.Seconds) : plan.To == song ? new Span(plan.StartB, plan.StartB + plan.Seconds) : null;
        Wave.Show(song, at, mix);
        Whole.Show(song, at);
    }

    /// <summary>The words and numbers, a few times a second.</summary>
    public void Words(in MixMoment m)
    {
        if (_song is not { } s) return;
        double at = m.Position(_deck), rate = m.Rate(_deck), left = Math.Max(0, (s.End - at) / Math.Max(0.5, rate)), speed = (rate - 1) * 100;
        Set(_left, "-" + Time(left));
        Set(_key, $"{s.Facts.Camelot}  {s.Facts.KeyName}");
        string bpm = s.Facts.HasBeat ? $"{s.Facts.Bpm * rate:0.0} BPM" : "No beat";
        if (s.Facts.HasBeat && Math.Abs(speed) >= 0.05) bpm += $"  {speed:+0.0;-0.0}%";
        if (Speed.Content as string != bpm) Speed.Content = bpm;
        bool other = m.Playing(1 - _deck) && !m.Paused, me = m.Playing(_deck);
        Set(_state, m.Paused && _deck == m.Main ? "PAUSED" : me && other ? "MIXING" : me ? "PLAYING" : "NEXT");
    }

    static void Set(TextBlock t, string s) { if (t.Text != s) t.Text = s; }
    public static string Time(double s) => $"{(int)s / 60}:{(int)s % 60:00}";
}
