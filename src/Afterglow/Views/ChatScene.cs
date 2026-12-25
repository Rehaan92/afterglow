using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Afterglow.Core;

namespace Afterglow.Views;

/// <summary>The Chat style: every line is a message that is written as it is sung. The whole song is one scene.</summary>
sealed class ChatScene : LyricScene
{
    const double ArriveTime = 0.34, GrowTime = 0.20, RippleTime = 0.55;
    /// <summary>Bubbles that stay readable.</summary>
    const int Visible = 3;

    readonly ChatPlan _plan;
    readonly StageLayout _l;
    readonly double _u, _left, _right, _bottom, _dpi;
    readonly Dictionary<int, Node> _nodes = [];
    Color _color;
    Paints _paints = new(default, default, default, default, Brushes.Black, Brushes.Black);

    sealed record Paints(Color Accent, Color OnAccent, Color Tint, Color OnTint, Brush AccentBrush, Brush TintBrush);

    sealed class Node
    {
        public required ChatPlan.Bubble Bubble;
        public required double Size, PadX, PadY, RowHeight;
        public readonly Canvas Box = new() { Visibility = Visibility.Hidden };
        public readonly Shape Shape = new();
        public readonly Canvas Text = new();
        public readonly TranslateTransform TextAt = new();
        public readonly List<WordVisual> Words = [];
        /// <summary>Inner size of the bubble once each word is in it.</summary>
        public readonly List<(double Width, double Height)> Steps = [];
        public bool RightToLeft;
        public MapCard? Map;
        public double MapWidth, MapHeight;
        public readonly MatrixTransform Place = new();
        public Rect Where;
        public double Opacity;
    }

    public ChatScene(ChatPlan plan, StageLayout layout)
    {
        (_plan, _l, _u) = (plan, layout, layout.Unit);
        _dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double column = Math.Min(layout.Free.Width, 1180 * _u);
        _left = layout.Free.X + (layout.Free.Width - column) / 2;
        _right = _left + column;
        // Above the controls, which appear when the mouse moves
        _bottom = Math.Min(layout.Free.Bottom, layout.Taken.Count > 2 ? layout.Taken[2].Y : double.PositiveInfinity) - 16 * _u;
    }

    public static double EndOf(ChatPlan plan) => plan.Bubbles[^1].Words.LastOrDefault()?.End + 6 ?? 0;

    internal override IEnumerable<(int Index, Rect Where, double Opacity)> Shown => _nodes.Where(n => n.Value.Opacity > 0.02).Select(n => (n.Key, n.Value.Where, n.Value.Opacity));

    public override void Update(in Moment m)
    {
        double t = m.T;
        if (m.Color != _color) Recolor(m.Color);
        int index = Math.Max(0, _plan.IndexAt(t));
        // Typing dots go by quickly, so they don't count towards the bubbles that stay.
        int first = index, last = Math.Min(_plan.Bubbles.Count - 1, index + 1);
        for (int kept = 0; first > 0 && kept <= Visible; first--) if (_plan.Bubbles[first].Kind != BubbleKind.Typing) kept++;
        foreach (int i in _nodes.Keys.Where(i => i < first || i > last).ToList()) { Children.Remove(_nodes[i].Box); _nodes.Remove(i); }
        for (int i = first; i <= last; i++) if (!_nodes.ContainsKey(i)) Children.Add((_nodes[i] = Build(i)).Box);

        double y = _bottom, rank = 0;
        for (int i = last; i >= first; i--)
        {
            var n = _nodes[i];
            double here = Smooth((t - n.Bubble.Start) / ArriveTime) * (1 - Smooth((t - n.Bubble.End) / 0.2));
            double height = Move(n, t, y, here, rank);
            y -= here * (height + 18 * _u);
            rank += here;
        }
    }

    /// <summary>Places one bubble with its bottom at y, and returns its height.</summary>
    double Move(Node n, double t, double bottom, double here, double rank)
    {
        var b = n.Bubble;
        if (here <= 0) { n.Box.Visibility = Visibility.Hidden; n.Opacity = 0; return 0; }
        double width = n.MapWidth, height = 0, before = 0, tall = 0;
        for (int k = 0; k < n.Steps.Count; k++)
        {
            // Each word stretches the bubble from the size it had to the size it needs.
            double grown = k == 0 ? 1 : Ease((t - b.Words[k].Start) / GrowTime);
            if (grown <= 0) break;
            width = Math.Max(width, 0) + (Math.Max(n.Steps[k].Width, n.MapWidth) - Math.Max(before, n.MapWidth)) * grown;
            height += (n.Steps[k].Height - tall) * grown;
            (before, tall) = n.Steps[k];
        }
        if (b.Kind == BubbleKind.Typing) (width, height) = (96 * _u, 34 * _u);
        double w = width + n.PadX * 2, h = height + n.PadY * 2 + n.MapHeight;
        double top = bottom - h, x = b.Right ? _right - w : _left;

        double alpha = Math.Min(1, here * 1.6) * (rank <= 1 ? 1 - 0.12 * rank : 0.88 - 0.88 * Smooth((rank - 1) / (Visible - 1.0) * 0.98) * (rank < 2 ? 0.45 : 1));
        // Whatever reaches the clock is gone by then.
        alpha *= Smooth((top - _l.Free.Y) / (46 * _u));
        n.Opacity = alpha;
        n.Box.Visibility = alpha > 0.004 ? Visibility.Visible : Visibility.Hidden;
        if (alpha <= 0.004) return h;
        n.Box.Opacity = alpha;
        // A new bubble grows out of its tail, exactly as fast as the others make room.
        double pop = here, cx = b.Right ? w : 0;
        n.Where = new Rect(x + cx * (1 - pop), top + h * (1 - pop), w * pop, h * pop);
        n.Place.Matrix = new Matrix(pop, 0, 0, pop, x + cx * (1 - pop), top + h * (1 - pop));

        int current = -1;
        for (int k = 0; k < b.Words.Count && b.Words[k].Start <= t; k++) current = k;
        double ripple = current >= 0 ? (t - b.Words[current].Start) / RippleTime : 1;
        var (accent, _, tint, _, accentBrush, tintBrush) = _paints;
        n.Shape.Show(w, h, Math.Min(34 * _u, h / 2), b.Right, b.Right ? accentBrush : tintBrush, b.Right ? accent : Palette.Lerp(tint, Colors.White, 0.35), ripple, _u);
        n.Map?.Update(t - b.Start);

        n.TextAt.X = n.RightToLeft ? w - n.PadX : n.PadX;
        n.TextAt.Y = n.PadY + n.MapHeight;
        if (b.Kind == BubbleKind.Typing)
        {
            for (int k = 0; k < 3; k++)
            {
                double wave = Math.Max(0, Math.Sin(t * 5.2 - k * 0.9));
                ((TranslateTransform)n.Text.Children[k].RenderTransform).Y = -wave * 11 * _u;
                n.Text.Children[k].Opacity = 0.45 + 0.55 * wave;
            }
            return h;
        }
        var ink = b.Right ? _paints.OnAccent : _paints.OnTint;
        for (int k = 0; k < n.Words.Count; k++)
        {
            double age = t - b.Words[k].Start;
            var v = n.Words[k];
            if (age <= 0) { v.Opacity = 0; continue; }
            v.Paint(ink, 0);
            // The newest word arrives a little larger and settles.
            double settle = 1 - Math.Pow(1 - Math.Clamp(age / 0.26, 0, 1), 3);
            v.Opacity = Math.Min(1, age / 0.08);
            v.Zoom = b.Kind is BubbleKind.Title or BubbleKind.Artist ? 1 : 1.24 - 0.24 * settle;
            v.Pop(age - LyricsStage.Lead);
        }
        return h;
    }

    static double Ease(double x) { x = Math.Clamp(x, 0, 1); return 1 - (1 - x) * (1 - x) * (1 - x); }

    Node Build(int i)
    {
        var b = _plan.Bubbles[i];
        bool small = b.Kind is BubbleKind.Title or BubbleKind.Artist;
        double size = (small ? 40 : 64) * _u * _l.TextSize;
        double limit = (_right - _left) * (_l.Width < _l.Height ? 0.80 : 0.66);
        const double Row = 1.22;
        List<WordVisual> words = [];
        List<Point> places = [];
        List<(double, double)> steps = [];
        bool rtl = b.Words.Any(w => w.Text.Any(WordArt.IsRtl));
        double gap = 0;
        for (int attempt = 0; attempt < 14; attempt++)
        {
            (words, places, steps) = ([], [], []);
            // Words carry room for a highlight, which a bubble has no use for.
            gap = size * 0.17;
            double x = 0, widest = 0;
            int row = 0;
            foreach (var w in b.Words)
            {
                var v = new WordVisual(w.Text, size, _l.Face, w.Icon, maxWidth: 0, light: WordLight.None, shadow: false);
                double wide = v.Width - gap * (w.Icon is null ? 2 : 1), space = x > 0 && w.SpaceBefore ? size * 0.26 : 0;
                if (x > 0 && x + space + wide > limit) { row++; x = space = 0; }
                x += space;
                places.Add(new Point(rtl ? -x - v.Width + gap : x - gap, row * size * Row - size * 0.16));
                x += wide;
                widest = Math.Max(widest, x);
                words.Add(v);
                steps.Add((widest, (row + 1) * size * Row));
            }
            if (widest <= limit && row <= 2) break;
            size *= widest > limit ? Math.Max(0.5, limit / widest * 0.99) : 0.88;
        }
        var n = new Node { Bubble = b, Size = size, PadX = (small ? 26 : 34) * _u, PadY = (small ? 14 : 18) * _u, RowHeight = size * Row, RightToLeft = rtl };
        n.Words.AddRange(words);
        n.Steps.AddRange(steps);
        n.Box.RenderTransform = n.Place;
        n.Text.RenderTransform = n.TextAt;
        n.Box.Children.Add(n.Shape);
        if (b.Kind == BubbleKind.Map)
        {
            n.MapWidth = Math.Min(limit, 470 * _u);
            n.MapHeight = 236 * _u;
            double edge = 12 * _u;
            // Exactly as wide as the finished bubble, so that the card is there from the first word.
            double wide = Math.Max(n.MapWidth, steps[^1].Item1);
            n.MapWidth = wide;
            n.Map = new MapCard(b.Place!, wide + n.PadX * 2 - edge * 2, n.MapHeight - edge, _u, _l.Face, _dpi);
            SetLeft(n.Map, edge);
            SetTop(n.Map, edge);
            n.Box.Children.Add(n.Map);
        }
        n.Box.Children.Add(n.Text);
        if (b.Kind == BubbleKind.Typing)
            for (int k = 0; k < 3; k++)
            {
                var dot = new System.Windows.Shapes.Ellipse { Width = 20 * _u, Height = 20 * _u, RenderTransform = new TranslateTransform() };
                SetLeft(dot, (4 + k * 34) * _u);
                SetTop(dot, 9 * _u);
                n.Text.Children.Add(dot);
            }
        for (int k = 0; k < words.Count; k++)
        {
            SetLeft(words[k], places[k].X);
            SetTop(words[k], places[k].Y);
            words[k].Opacity = 0;
            n.Text.Children.Add(words[k]);
        }
        Tint(n);
        return n;
    }

    void Recolor(Color c)
    {
        _color = c;
        var (h, s, _) = Palette.ToHsv(c.R, c.G, c.B);
        var tint = Palette.FromHsv(h, Math.Min(s, 0.62), 0.27);
        static Brush Solid(Color x) { var b = new SolidColorBrush(x); b.Freeze(); return b; }
        _paints = new(c, Color.FromRgb(0x10, 0x0D, 0x14), tint, Palette.Lerp(Colors.White, c, 0.10), Solid(c), Solid(tint));
        foreach (var n in _nodes.Values) Tint(n);
    }

    void Tint(Node n)
    {
        n.Map?.Paint(_paints.Accent, _paints.Tint, _paints.OnAccent);
        if (n.Bubble.Kind != BubbleKind.Typing) return;
        foreach (System.Windows.Shapes.Ellipse dot in n.Text.Children) dot.Fill = new SolidColorBrush(n.Bubble.Right ? _paints.OnAccent : _paints.OnTint);
    }

    /// <summary>The bubble itself, its tail, and the ring that runs outwards with every word.</summary>
    sealed class Shape : FrameworkElement
    {
        readonly DrawingVisual _ring = new(), _body = new();
        (double, double, Brush?) _drawn;
        bool _ringed;

        public Shape() { AddVisualChild(_ring); AddVisualChild(_body); }

        public void Show(double w, double h, double round, bool right, Brush brush, Color line, double ripple, double u)
        {
            if (_drawn != (w, h, brush))
            {
                _drawn = (w, h, brush);
                using var dc = _body.RenderOpen();
                dc.DrawRoundedRectangle(brush, null, new Rect(0, 0, w, h), round, round);
                var tail = new StreamGeometry();
                double X(double x) => right ? w - x : x;
                using (var g = tail.Open())
                {
                    g.BeginFigure(new Point(X(1), h - 34 * u), true, true);
                    g.QuadraticBezierTo(new Point(X(1), h - 8 * u), new Point(X(-15 * u), h - 1 * u), true, true);
                    g.QuadraticBezierTo(new Point(X(10 * u), h + 3 * u), new Point(X(30 * u), h - 4 * u), true, true);
                }
                tail.Freeze();
                dc.DrawGeometry(brush, null, tail);
            }
            bool ring = ripple is > 0 and < 1;
            if (!ring && !_ringed) return;
            _ringed = ring;
            using var rc = _ring.RenderOpen();
            if (!ring) return;
            // Two rings, one behind the other, thin out as they run.
            foreach (double lag in new[] { 0.0, 0.22 })
            {
                double p = (ripple - lag) / (1 - lag);
                if (p <= 0) continue;
                double reach = Ease(p) * 26 * u, fade = (1 - p) * (1 - p) * (lag > 0 ? 0.28 : 0.5);
                var pen = new Pen(new SolidColorBrush(Color.FromArgb((byte)(fade * 255), line.R, line.G, line.B)), (3.2 - 1.8 * p) * u);
                pen.Freeze();
                rc.DrawRoundedRectangle(null, pen, Rect.Inflate(new Rect(0, 0, w, h), reach, reach), round + reach, round + reach);
            }
        }

        protected override int VisualChildrenCount => 2;
        protected override Visual GetVisualChild(int index) => index == 0 ? _ring : _body;
    }
}
