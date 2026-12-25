using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Afterglow.Core;

namespace Afterglow.Views;

/// <summary>
/// One part of a song in the Constellation style: words light up across the screen, each beside a small star,
/// with a thin line from star to star. Everything follows from the song time, so seeking and pausing just work.
/// </summary>
sealed class StarField : LyricScene
{
    const double ShrinkTime = 0.50, FadeTime = 0.8, EnterTime = 0.38, LineTime = 0.45, Stay = 0.8, ClearTime = 1.5;

    readonly StarPlan _plan;
    readonly int _from, _to;
    readonly double _unit;
    readonly TextFace _face;
    readonly Canvas _lines = new(), _stars = new();
    readonly Dictionary<int, Node> _nodes = [];
    readonly SolidColorBrush _lineBrush = new();
    Color _color;
    ImageSource? _spark;

    sealed class Node
    {
        public required StarPlan.Star Star;
        public required WordVisual Word;
        public required Canvas Box;
        public required Image Light;
        public Rectangle? Line;
        public readonly MatrixTransform Place = new(), LightPlace = new(), LinePlace = new();
        public Point At;                // where the star is right now
        public double Scale = 1, Shown;
        public bool HasEmoji;
    }

    public StarField(StarPlan plan, int index, StageLayout layout)
    {
        (_plan, _unit, _face) = (plan, layout.Unit, layout.Face);
        (_from, _to) = plan.SectionOf(index);
        Children.Add(_lines);
        Children.Add(_stars);
    }

    /// <summary>When the last word has been up long enough and has faded.</summary>
    internal override double ExitTime => 0.75;
    internal override bool Lifts => false;

    public static double EndOf(StarPlan plan, int index) => plan[plan.SectionOf(index).To - 1].End + Stay + ClearTime;

    internal override IEnumerable<(int Index, Rect Where, double Opacity)> Shown => _nodes.Where(n => n.Value.Shown > 0.01).Select(n =>
        (n.Key, n.Value.Box.RenderTransform.TransformBounds(n.Value.Star.Big), n.Value.Shown));

    public override void Update(in Moment m)
    {
        var (t, color) = (m.T, m.Color);
        if (color != _color || _spark is null)
        {
            _color = color;
            _spark = Spark(color);
            _lineBrush.Color = Palette.Lerp(color, Colors.White, 0.25);
            foreach (var n in _nodes.Values) (n.HasEmoji, n.Light.Source) = (false, _spark);
        }
        int index = Math.Clamp(_plan.IndexAt(t), _from, _to - 1);
        int first = Math.Max(_from, index - StarPlan.Keep - 1), last = Math.Min(_to - 1, index + 2);      // the next two are prepared early, which spreads the work out
        foreach (int i in _nodes.Keys.Where(i => i < first || i > last).ToList()) Remove(i);
        for (int i = first; i <= last; i++) if (!_nodes.ContainsKey(i)) _nodes[i] = Build(i);

        Opacity = 1 - Smooth((t - _plan[_to - 1].End - Stay) / ClearTime);
        for (int i = first; i <= last; i++) Move(i, index, t);
        for (int i = first; i <= last; i++) DrawLine(i, t);
    }

    double Start(int i) => i < _to ? _plan[i].Start : double.PositiveInfinity;

    void Move(int i, int index, double t)
    {
        var n = _nodes[i];
        var s = n.Star;
        double age = t - s.Word.Start;
        if (age <= 0) { n.Shown = 0; n.Box.Visibility = Visibility.Hidden; return; }

        // Tiny before the second word after it arrives, which is what the plan counts on
        double shrink = i + 1 >= _to ? 0 : Smooth((t - Start(i + 1)) / Math.Min(ShrinkTime, Math.Max(0.05, Start(i + 1 + StarPlan.StillBig) - Start(i + 1))));
        double fade = 1;
        if (s.FadesAt < _to)
        {
            // A word whose place is needed is gone in time; the others leave as the next one arrives.
            double at = Start(s.FadesAt), length = Math.Min(FadeTime, Math.Max(0.05, Start(s.FadesAt + 1) - at));
            fade = s.FadesAt < i + StarPlan.Keep ? 1 - Smooth((t - at + 0.3) / 0.3) : 1 - Smooth((t - at) / length);
        }
        // Later words push it further back.
        double rank = i < index ? index - 1 - i + Smooth((t - Start(index)) / ShrinkTime) : 0;
        double dim = rank <= 1 ? 1 - 0.26 * rank : 0.74 - 0.40 * (rank - 1) / (StarPlan.Keep - 1);
        double p = Math.Min(1, age / EnterTime), ease = 1 - Math.Pow(1 - p, 3);
        n.Shown = Math.Min(1, p * 2.2) * fade * dim;
        n.Box.Visibility = n.Shown > 0 ? Visibility.Visible : Visibility.Hidden;
        n.Box.Opacity = n.Shown;
        if (n.Shown <= 0) return;

        n.Scale = (1 + (StarPlan.Small - 1) * shrink) * (0.7 + 0.3 * ease);
        // Each star floats on its own, less than the space kept between words; the whole sky drifts together.
        double wander = 0.035 * s.Size, phase = i * 2.4;
        n.At = new Point(
            s.At.X + wander * Math.Sin(t * 0.5 + phase) + DriftLimit * _unit * Math.Sin(t * 0.13),
            s.At.Y + wander * Math.Cos(t * 0.43 + phase * 1.7) + DriftLimit * _unit * Math.Cos(t * 0.17));
        n.Place.Matrix = new Matrix(n.Scale, 0, 0, n.Scale, n.At.X - s.At.X * n.Scale, n.At.Y - s.At.Y * n.Scale);
        n.Word.SetBlur((1 - ease) * s.Size * 0.22);
        n.Word.Paint(_color, 1 - shrink);

        if (!n.HasEmoji && s.Word.Icon is { } emoji && IconArt.Get(emoji, _color) is { } picture) (n.HasEmoji, n.Light.Source) = (true, picture);
        double pop = WordVisual.Spring(age - LyricsStage.Lead);
        double twinkle = n.HasEmoji ? 1 : 1 + 0.16 * Math.Sin(t * 2.1 + phase * 3) * Math.Sin(t * 0.9 + phase);
        double turn = n.HasEmoji ? 0 : 0.12 * Math.Sin(t * 0.7 + phase);
        double k = pop * twinkle, c = Math.Cos(turn) * k, d = Math.Sin(turn) * k;
        // Small words keep a slightly larger star, or it would be lost.
        double keep = 1 + 0.75 * shrink;
        n.LightPlace.Matrix = new Matrix(c * keep, d * keep, -d * keep, c * keep, 0, 0);
        n.Light.Opacity = n.HasEmoji ? 1 : Math.Clamp(0.82 + 0.18 * Math.Sin(t * 2.7 + phase * 5), 0, 1);
    }

    /// <summary>How far the whole sky drifts, on a 1080-high screen.</summary>
    public const double DriftLimit = 9;

    void DrawLine(int i, double t)
    {
        var n = _nodes[i];
        if (n.Line is null) return;
        double p = Smooth((t - n.Star.Word.Start) / LineTime);
        if (p <= 0 || !_nodes.TryGetValue(i - 1, out var before) || before.Shown <= 0 || n.Shown <= 0) { n.Line.Visibility = Visibility.Hidden; return; }
        var way = n.At - before.At;
        double length = way.Length, a = before.Star.Size * before.Scale * 0.42, b = n.Star.Size * n.Scale * 0.42;
        if (length <= a + b + 1) { n.Line.Visibility = Visibility.Hidden; return; }
        way /= length;
        double reach = (length - a - b) * p, thick = Math.Max(1, 1.7 * _unit);
        var from = before.At + way * a;
        n.LinePlace.Matrix = new Matrix(way.X * reach, way.Y * reach, -way.Y * thick, way.X * thick, from.X + way.Y * thick / 2, from.Y - way.X * thick / 2);
        n.Line.Opacity = 0.75 * Math.Min(1, Math.Min(before.Shown, n.Shown) * 1.2);
        n.Line.Visibility = Visibility.Visible;
    }

    Node Build(int i)
    {
        var s = _plan.At(i);
        var word = new WordVisual(s.Word.Text, s.Size, _face, light: WordLight.Bright);
        var light = new Image { Width = s.Size * 0.9, Height = s.Size * 0.9, Source = _spark, RenderTransformOrigin = new Point(0.5, 0.5) };
        var n = new Node { Star = s, Word = word, Light = light, Box = new Canvas { Visibility = Visibility.Hidden } };
        SetLeft(word, s.At.X + s.Size * 0.5);
        SetTop(word, s.At.Y - word.Middle);
        SetLeft(light, s.At.X - s.Size * 0.45);
        SetTop(light, s.At.Y - s.Size * 0.45);
        light.RenderTransform = n.LightPlace;
        n.Box.RenderTransform = n.Place;
        n.Box.Children.Add(light);
        n.Box.Children.Add(word);
        _stars.Children.Add(n.Box);
        if (!s.First)
        {
            n.Line = new Rectangle { Width = 1, Height = 1, Fill = _lineBrush, RenderTransform = n.LinePlace, Visibility = Visibility.Hidden };
            _lines.Children.Add(n.Line);
        }
        return n;
    }

    void Remove(int i)
    {
        var n = _nodes[i];
        _stars.Children.Remove(n.Box);
        if (n.Line is not null) _lines.Children.Remove(n.Line);
        _nodes.Remove(i);
    }

    /// <summary>A four-point star in a soft glow, drawn once per colour.</summary>
    static BitmapSource Spark(Color color)
    {
        const int size = 128;
        const double m = size / 2.0, tip = m * 0.86, waist = m * 0.11;
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            Color A(byte a) => Color.FromArgb(a, color.R, color.G, color.B);
            dc.DrawEllipse(new RadialGradientBrush([new(A(150), 0), new(A(60), 0.35), new(A(14), 0.7), new(A(0), 1)]), null, new Point(m, m), m, m);
            var shape = new StreamGeometry();
            using (var g = shape.Open())
            {
                g.BeginFigure(new Point(m, m - tip), true, true);
                for (int k = 1; k <= 4; k++)
                {
                    double a = k * Math.PI / 2, b = a - Math.PI / 4;
                    g.QuadraticBezierTo(new Point(m + Math.Sin(b) * waist, m - Math.Cos(b) * waist), new Point(m + Math.Sin(a) * tip, m - Math.Cos(a) * tip), true, true);
                }
            }
            dc.DrawGeometry(new SolidColorBrush(Palette.Lerp(color, Colors.White, 0.75)), null, shape);
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(v);
        bitmap.Freeze();
        return bitmap;
    }
}
