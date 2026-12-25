using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>
/// Full-colour emoji pictures. WPF itself draws emojis in one colour, so Emoji.Wpf reads the colour layers
/// from Windows' own emoji font. That takes a second the first time, so it all happens on a thread of its own.
/// </summary>
public static class EmojiArt
{
    const int Pixels = 224;
    static readonly ConcurrentDictionary<string, ImageSource> Ready = new();
    static readonly Lazy<Dispatcher> Painter = new(() =>
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var t = new Thread(() => { ready.SetResult(Dispatcher.CurrentDispatcher); Dispatcher.Run(); }) { IsBackground = true, Name = "Emojis", Priority = ThreadPriority.BelowNormal };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return ready.Task.Result;
    });
    static Emoji.Wpf.EmojiTypeface? _font;

    /// <summary>The user's own list, once they have asked to edit it.</summary>
    public static string UserFile { get; } = Path.Combine(Log.DataFolder, "emojis.json");

    /// <summary>Draws something on the background thread.</summary>
    public static Task<T> Paint<T>(Func<T> work) => Painter.Value.InvokeAsync(work, DispatcherPriority.Normal).Task;

    static string BuiltIn()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("emojis.json")!;
        return new StreamReader(s).ReadToEnd();
    }

    /// <summary>Reads the emoji list. A mistake in the user's copy falls back to the built-in one.</summary>
    public static Task<EmojiBook> LoadBook() => Painter.Value.InvokeAsync(() =>
    {
        _font ??= new Emoji.Wpf.EmojiTypeface();
        try { if (File.Exists(UserFile)) return EmojiBook.Parse(File.ReadAllText(UserFile), _font.CanRender); }
        catch (Exception ex) { Log.Write("emojis.json has a mistake, so the built-in list is used: " + ex.Message); }
        return EmojiBook.Parse(BuiltIn(), _font.CanRender);
    }, DispatcherPriority.Background).Task;

    public static void EnsureUserFile()
    {
        if (File.Exists(UserFile)) return;
        Directory.CreateDirectory(Log.DataFolder);
        File.WriteAllText(UserFile, BuiltIn());
    }

    /// <summary>Draws the emojis of a song in advance and forgets those of the last one.</summary>
    public static void Prepare(IEnumerable<string> emojis)
    {
        var wanted = emojis.Where(e => e[0] != IconShapes.Mark).Distinct().ToList();
        foreach (var old in Ready.Keys.Except(wanted)) Ready.TryRemove(old, out _);
        foreach (var e in wanted) if (!Ready.ContainsKey(e)) Painter.Value.BeginInvoke(() => { try { Ready[e] = Draw(e); } catch (Exception ex) { Log.Write("Emoji", ex); } }, DispatcherPriority.Background);
    }

    /// <summary>The picture, or null while it is still being drawn.</summary>
    public static ImageSource? Get(string emoji) => Ready.GetValueOrDefault(emoji);

    static ImageSource Draw(string emoji)
    {
        var holder = new Image();
        Emoji.Wpf.Image.SetSource(holder, emoji);
        var source = holder.Source;
        double edge = Pixels * 0.05, side = Pixels - edge * 2, fit = side / Math.Max(source.Width, source.Height);
        var box = new Rect((Pixels - source.Width * fit) / 2, (Pixels - source.Height * fit) / 2, source.Width * fit, source.Height * fit);
        var plain = Render(dc => dc.DrawImage(source, box));
        // The font leaves an empty border around every emoji, so look where it really is and fill the picture with that.
        var ink = Ink(plain);
        if (ink.Width > 0 && Math.Max(ink.Width, ink.Height) < side * 0.98)
        {
            double k = side / Math.Max(ink.Width, ink.Height);
            box = new Rect((box.X - ink.X - ink.Width / 2) * k + Pixels / 2.0, (box.Y - ink.Y - ink.Height / 2) * k + Pixels / 2.0, box.Width * k, box.Height * k);
            plain = Render(dc => dc.DrawImage(source, box));
        }

        // Black hearts and grey notes would vanish on a dark screen, so dark emojis get a light rim.
        var px = new byte[Pixels * Pixels * 4];
        plain.CopyPixels(px, Pixels * 4, 0);
        double light = 0, area = 1;
        for (int i = 0; i < px.Length; i += 4) { light += 0.114 * px[i] + 0.587 * px[i + 1] + 0.299 * px[i + 2]; area += px[i + 3] / 255.0; }
        if (light / area > 95) return plain;
        var rim = Render(dc =>
        {
            for (int k = 0; k < 16; k++)
            {
                double a = k * Math.PI / 8, r = edge * 0.8;
                dc.PushOpacityMask(new ImageBrush(plain) { Viewport = new Rect(Math.Cos(a) * r, Math.Sin(a) * r, Pixels, Pixels), ViewportUnits = BrushMappingMode.Absolute });
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xE8, 0xE8, 0xF0)), null, new Rect(0, 0, Pixels, Pixels));
                dc.Pop();
            }
            dc.DrawImage(plain, new Rect(0, 0, Pixels, Pixels));
        });
        return rim;
    }

    static Rect Ink(BitmapSource picture)
    {
        var px = new byte[Pixels * Pixels * 4];
        picture.CopyPixels(px, Pixels * 4, 0);
        int l = Pixels, t = Pixels, r = -1, b = -1;
        for (int y = 0; y < Pixels; y++)
            for (int x = 0; x < Pixels; x++)
                if (px[(y * Pixels + x) * 4 + 3] > 20) { l = Math.Min(l, x); r = Math.Max(r, x); t = Math.Min(t, y); b = Math.Max(b, y); }
        return r < 0 ? new Rect() : new Rect(l, t, r - l + 1, b - t + 1);
    }

    static RenderTargetBitmap Render(Action<DrawingContext> draw)
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen()) draw(dc);
        var b = new RenderTargetBitmap(Pixels, Pixels, 96, 96, PixelFormats.Pbgra32);
        b.Render(v);
        b.Freeze();
        return b;
    }
}
