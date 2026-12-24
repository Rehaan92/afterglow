using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Afterglow.Core;

namespace Afterglow.Services;

/// <summary>Two made-up songs, used by "Afterglow.exe --demo" to show every feature without a player.</summary>
public sealed class DemoMedia : MediaSource
{
    const double Length = 48;
    int _index;
    readonly DispatcherTimer _loop;

    static readonly (Track Track, double Hue1, double Hue2)[] Songs =
    [
        (new("Paper Lanterns", "The Demo Lights", "Quiet Harbour", "demo"), 330, 25),
        (new("Glass Tide", "Northbound Demo", "Low Water", "demo"), 190, 260),
    ];

    /// <summary>Original demo text, written for this app.</summary>
    public const string Lyrics = """
        [00:03.00]Afterglow is warming up the room
        [00:07.00]A paper plane goes sailing past the moon
        [00:11.50]Every window hums a different tune
        [00:16.00]And my heart keeps time beneath the neon
        [00:21.00]
        [00:28.00]Hold the light a little longer
        [00:31.50]You and I and all the colours
        [00:35.50]Slowly turning into morning
        [00:40.00]
        """;

    public DemoMedia() => _loop = new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background,
        (_, _) => { if (Position >= Length - 0.2) Next(); }, Dispatcher.CurrentDispatcher);

    public override Task StartAsync()
    {
        Show(0);
        SetCanSeek(true);
        SetPlaying(true);
        _loop.Start();
        return Task.CompletedTask;
    }

    public override Volume Volume { get; } = new DemoVolume();
    protected override void SeekTo(double seconds) => Seek(seconds);
    public void Seek(double seconds) => Clock.Reset(seconds);
    public override void PlayPause() => SetPlaying(!IsPlaying);
    public override void Next() => Show((_index + 1) % Songs.Length);
    public override void Previous() => Show((_index + Songs.Length - 1) % Songs.Length);

    void Show(int index)
    {
        _index = index;
        Clock.Reset();
        SetDuration(Length);
        var (track, h1, h2) = Songs[index];
        SetTrack(track);
        SetArt(ArtworkLoader.FromBitmap(Draw(h1, h2)));
    }

    static BitmapSource Draw(double h1, double h2)
    {
        const int n = 600;
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            var sky = new LinearGradientBrush(Palette.FromHsv(h1, 0.75, 0.35), Palette.FromHsv(h2, 0.8, 0.95), 80);
            dc.DrawRectangle(sky, null, new Rect(0, 0, n, n));
            for (int i = 6; i >= 0; i--)
                dc.DrawEllipse(new SolidColorBrush(Palette.FromHsv(h2, 0.55 - i * 0.05, 1)) { Opacity = i == 0 ? 1 : 0.13 }, null,
                    new Point(n * 0.5, n * 0.44), 95 + i * 32, 95 + i * 32);
            for (int i = 0; i < 4; i++)
            {
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    double y = n * (0.62 + i * 0.1);
                    c.BeginFigure(new Point(0, n), true, true);
                    c.LineTo(new Point(0, y), false, false);
                    c.BezierTo(new Point(n * 0.3, y - 70 + i * 40), new Point(n * 0.6, y + 80 - i * 30), new Point(n, y - 20), false, true);
                    c.LineTo(new Point(n, n), false, false);
                }
                dc.DrawGeometry(new SolidColorBrush(Palette.FromHsv(h1, 0.8, 0.6 - i * 0.13)) { Opacity = 0.85 }, null, g);
            }
        }
        var bmp = new RenderTargetBitmap(n, n, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        bmp.Freeze();
        return bmp;
    }
}
