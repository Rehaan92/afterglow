using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Afterglow.Core;
using Afterglow.Dj;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>
/// The pictures between two Spotify songs. They come up while the first song ends, go on for as long as Spotify needs, and leave when the
/// next one is at its key part. Slow and without flashes. Nothing is drawn in between.
/// </summary>
sealed class HopView : FrameworkElement
{
    static readonly Typeface Bold = new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), Half = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    readonly (double Angle, double At, double Pace, double Wide)[] _stars;
    Hop? _hop;
    ColorPair _colors = ColorPair.Default;
    double _strength, _time, _unit = 1;
    (string, double, double) _madeFor;
    FormattedText? _head, _title, _artist;

    public HopView()
    {
        IsHitTestVisible = false;
        var r = new Random(9);
        _stars = [.. Enumerable.Range(0, 150).Select(_ => (r.NextDouble() * 2 * Math.PI, r.NextDouble(), 0.6 + r.NextDouble(), r.NextDouble()))];
    }

    internal double Strength => _strength;
    internal HopKind? Kind => _hop?.Kind;

    public void Update(Hop? hop, ColorPair colors, double unit, double dt)
    {
        double now = MediaSource.Now(), s = hop?.Strength(now) ?? 0;
        // After a stand-in or a change of screens it may begin in the middle, but it never jumps.
        s = Math.Clamp(s, _strength - dt / 0.3, _strength + dt / 0.3);
        if (s <= 0 && _strength <= 0) { _hop = null; return; }
        if (hop is not null) { if (_hop?.At != hop.At && _strength <= 0) _time = 0; _hop = hop; }
        (_strength, _colors, _unit, _time) = (Math.Max(0, s), colors, unit, _time + dt);
        InvalidateVisual();
    }

    static double Ease(double x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }
    static Color C(Color c, double alpha, double light = 0) => Color.FromArgb((byte)(255 * Math.Clamp(alpha, 0, 1)), Up(c.R, light), Up(c.G, light), Up(c.B, light));
    static byte Up(byte v, double light) => (byte)Math.Clamp(light >= 0 ? v + (255 - v) * light : v * (1 + light), 0, 255);
    static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    Color Mix(double t, double alpha, double light = 0) => C(Palette.Lerp(_colors.A, _colors.B, Math.Clamp(t, 0, 1)), alpha, light);

    protected override void OnRender(DrawingContext dc)
    {
        if (_strength <= 0.002 || _hop is not { } hop || ActualWidth <= 0) return;
        double w = ActualWidth, h = ActualHeight, s = Ease(_strength);
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
        dc.DrawRectangle(B(Color.FromArgb((byte)(s * (hop.Kind == HopKind.Glide ? 176 : 158)), 6, 5, 12)), null, new Rect(0, 0, w, h));
        switch (hop.Kind)
        {
            case HopKind.StarJump: Stars(dc, w, h, s); break;
            case HopKind.Curtain: Curtain(dc, w, h, s, hop.Landed is not null); break;
            case HopKind.Mosaic: Mosaic(dc, w, h, s, hop.Landed is not null); break;
            case HopKind.Glide: Glide(dc, w, h, s); break;
            default: Ripples(dc, w, h, s); break;
        }
        Card(dc, w, h, s, hop);
        dc.Pop();
    }

    void Stars(DrawingContext dc, double w, double h, double s)
    {
        double far = Math.Sqrt(w * w + h * h) / 2;
        var middle = new Point(w / 2, h / 2);
        foreach (var (angle, at, pace, wide) in _stars)
        {
            double z = (at + _time * pace * 0.55) % 1, near = z * z, shine = s * Math.Min(1, z * 2.4) * Math.Min(1, (1 - z) * 5);
            if (shine < 0.05) continue;
            var way = new Vector(Math.Cos(angle), Math.Sin(angle));
            var pen = new Pen(B(Mix(wide, shine * 0.9, 0.55)), (0.8 + near * 3.2) * _unit) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            pen.Freeze();
            dc.DrawLine(pen, middle + way * far * (0.1 + near), middle + way * far * (0.1 + near + near * s * 0.3 + 0.004));
        }
    }

    void Ripples(DrawingContext dc, double w, double h, double s)
    {
        double far = Math.Sqrt(w * w + h * h) / 2;
        for (int i = 0; i < 7; i++)
        {
            double z = (i / 7.0 + _time * 0.21) % 1, shine = s * Math.Min(1, z * 5) * (1 - z);
            var pen = new Pen(B(Mix(i / 6.0, shine * 0.75, 0.15)), (3 + 26 * z) * _unit);
            pen.Freeze();
            double r = (0.14 + 0.95 * z) * far;
            dc.DrawEllipse(null, pen, new Point(w / 2, h / 2), r, r);
        }
    }

    /// <summary>Tall bands of light, which fall into place one after the other and leave the same way.</summary>
    void Curtain(DrawingContext dc, double w, double h, double s, bool leaving)
    {
        const int many = 14;
        for (int i = 0; i < many; i++)
        {
            double late = Math.Abs(i - (many - 1) / 2.0) / (many / 2.0) * 0.45, t = Ease((_strength - (leaving ? 0.45 - late : late)) / 0.55), sway = 0.08 * Math.Sin(_time * 1.3 + i * 0.8);
            if (t <= 0) continue;
            double tall = h * t;
            var brush = new LinearGradientBrush(Mix(i / (many - 1.0), 0.15 + 0.45 * t, -0.35 + sway), Mix(1 - i / (many - 1.0), 0.6 + 0.3 * t, -0.15 + sway), 90);
            brush.Freeze();
            dc.DrawRectangle(brush, null, i % 2 == 0 ^ leaving ? new Rect(i * w / many, 0, w / many + 1, tall) : new Rect(i * w / many, h - tall, w / many + 1, tall));
        }
    }

    void Mosaic(DrawingContext dc, double w, double h, double s, bool leaving)
    {
        int across = w >= h ? 16 : 9, down = w >= h ? 9 : 16;
        double x = w / across, y = h / down;
        for (int i = 0; i < across; i++)
            for (int k = 0; k < down; k++)
            {
                double way = (i + k) / (double)(across + down - 2), late = (leaving ? 1 - way : way) * 0.55, t = Ease((_strength - late) / 0.45);
                if (t <= 0) continue;
                double light = -0.35 + 0.16 * Math.Sin(_time * 1.7 + i * 0.7 + k * 1.1), size = 0.5 * (1 - t);
                dc.DrawRoundedRectangle(B(Mix(way, 0.86 * t, light)), null, new Rect((i + size) * x + 1, (k + size) * y + 1, Math.Max(0, x * t - 2), Math.Max(0, y * t - 2)), 8 * _unit, 8 * _unit);
            }
    }

    void Glide(DrawingContext dc, double w, double h, double s)
    {
        for (int i = 0; i < 2; i++)
        {
            double x = w * (0.5 + (i == 0 ? -1 : 1) * 0.26 * Math.Cos(_time * 0.6 + i)), r = Math.Max(w, h) * 0.5;
            var brush = new RadialGradientBrush(Mix(i, 0.5 * s), Mix(i, 0));
            brush.Freeze();
            dc.DrawEllipse(brush, null, new Point(x, h * (0.5 + 0.12 * Math.Sin(_time * 0.7 + i * 2))), r, r);
        }
    }

    /// <summary>The next cover with its title. Until the new cover is there, the one before stays.</summary>
    void Card(DrawingContext dc, double w, double h, double s, Hop hop)
    {
        double u = _unit, side = Math.Min(300 * u, Math.Min(w, h) * 0.36), up = 70 * u;
        double turn = Ease(Math.Clamp((_time - 0.35) / 0.7, 0, 1));
        var cover = (hop.Art is not null && turn > 0.5 ? hop.Art : hop.Old ?? hop.Art)?.Image;
        // From far away in front, as if it came along.
        double size = side * (hop.Kind == HopKind.StarJump ? 0.55 + 0.45 * s : 0.86 + 0.14 * s) * (hop.Art is not null && hop.Old is not null && hop.Kind != HopKind.Turntable ? 0.9 + 0.1 * Math.Abs(1 - 2 * turn) : 1);
        var at = new Point(w / 2, h / 2 - up);
        dc.PushOpacity(s);
        // Dark behind the words, whatever the colours are
        var shade = new RadialGradientBrush(Color.FromArgb(190, 6, 5, 12), Color.FromArgb(0, 6, 5, 12));
        shade.Freeze();
        dc.DrawEllipse(shade, null, new Point(w / 2, h / 2 + 90 * u), Math.Min(w * 0.6, 720 * u), 440 * u);
        if (hop.Kind == HopKind.Turntable) Record(dc, at, side * 0.62, cover);
        else if (cover is not null)
        {
            double flat = hop.Art is not null && hop.Old is not null ? Math.Max(0.04, Math.Abs(1 - 2 * turn)) : 1;
            var box = new Rect(at.X - size * flat / 2, at.Y - size / 2, size * flat, size);
            dc.DrawRoundedRectangle(B(Mix(0.5, 0.35)), null, Rect.Inflate(box, 10 * u, 10 * u), 26 * u, 26 * u);
            dc.PushClip(new RectangleGeometry(box, 18 * u, 18 * u));
            dc.DrawImage(cover, box);
            dc.Pop();
        }
        Words(hop, w * 0.84, u);
        double y = at.Y + side / 2 + (hop.Kind == HopKind.Turntable ? 0.12 * side : 0) + 34 * u;
        foreach (var t in new[] { _head!, _title!, _artist })
        {
            if (t is null) continue;
            dc.DrawText(t, new Point(w / 2 - t.MaxTextWidth / 2, y));
            y += t.Height + 4 * u;
        }
        dc.Pop();
    }

    void Words(Hop hop, double wide, double u)
    {
        string title = hop.Next?.Title ?? "The next song", artist = hop.Next?.Artist ?? "";
        if (_madeFor == (title + "|" + artist, wide, u)) return;
        _madeFor = (title + "|" + artist, wide, u);
        FormattedText Line(string text, Typeface face, double size, byte strength) => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, Math.Max(9, size * u), B(Color.FromArgb(strength, 255, 255, 255)), 1)
            { TextAlignment = TextAlignment.Center, MaxTextWidth = wide, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        (_head, _title, _artist) = (Line("UP NEXT", Half, 16, 0xB4), Line(title, Bold, 44, 0xFF), artist.Length > 0 ? Line(artist, Half, 23, 0xD2) : null);
    }

    /// <summary>A record that turns, with the cover in its middle.</summary>
    void Record(DrawingContext dc, Point at, double r, ImageSource? cover)
    {
        dc.DrawEllipse(B(Color.FromRgb(16, 15, 21)), null, at, r, r);
        for (int i = 0; i < 6; i++)
        {
            var groove = new Pen(B(Color.FromArgb(26, 255, 255, 255)), 1);
            groove.Freeze();
            double g = r * (0.58 + i * 0.07);
            dc.DrawEllipse(null, groove, at, g, g);
        }
        dc.PushTransform(new RotateTransform(_time * 95 % 360, at.X, at.Y));
        foreach (int way in new[] { 0, 180 })
        {
            // Light on the grooves, which shows that it turns
            var shine = new StreamGeometry();
            using (var c = shine.Open())
            {
                Point On(double angle, double far) { double a = (angle + way) * Math.PI / 180; return new(at.X + Math.Cos(a) * far, at.Y + Math.Sin(a) * far); }
                c.BeginFigure(On(-12, r * 0.55), true, true);
                c.LineTo(On(-9, r * 0.98), false, false);
                c.ArcTo(On(9, r * 0.98), new Size(r * 0.98, r * 0.98), 0, false, SweepDirection.Clockwise, false, false);
                c.LineTo(On(12, r * 0.55), false, false);
            }
            shine.Freeze();
            dc.DrawGeometry(B(Mix(way / 180.0, 0.26, 0.4)), null, shine);
        }
        double label = r * 0.52;
        if (cover is null) dc.DrawEllipse(B(Mix(0.5, 1)), null, at, label, label);
        else
        {
            var paint = new ImageBrush(cover) { Stretch = System.Windows.Media.Stretch.UniformToFill };
            dc.DrawEllipse(paint, null, at, label, label);
        }
        dc.Pop();
        dc.DrawEllipse(B(Color.FromRgb(16, 15, 21)), null, at, r * 0.035, r * 0.035);
    }
}
