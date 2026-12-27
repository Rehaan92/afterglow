using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media;
using Windows.Media.Playback;
using Windows.Storage.Streams;

/// <summary>Plays a generated kick-drum loop, very quietly, and announces it to Windows like a music app.</summary>
sealed class FakePlayer : IDisposable
{
    public const string Title = "Test Signal", Artist = "Afterglow Checks";
    readonly Windows.Media.Playback.MediaPlayer _player = new() { Volume = 0.04 };

    public double Position => _player.PlaybackSession.Position.TotalSeconds;

    public async Task StartAsync()
    {
        var item = new MediaPlaybackItem(Windows.Media.Core.MediaSource.CreateFromStream(await ToStream(Wave(60)), "audio/wav"));
        var p = item.GetDisplayProperties();
        p.Type = MediaPlaybackType.Music;
        p.MusicProperties.Title = Title;
        p.MusicProperties.Artist = Artist;
        p.MusicProperties.AlbumTitle = "Bench";
        p.Thumbnail = RandomAccessStreamReference.CreateFromStream(await ToStream(Cover()));
        item.ApplyDisplayProperties(p);
        _player.Source = item;
        _player.Play();
    }

    /// <summary>What it plays gets another name, as if the next song had begun.</summary>
    public void Rename(string title)
    {
        var item = (MediaPlaybackItem)_player.Source;
        var p = item.GetDisplayProperties();
        p.MusicProperties.Title = title;
        item.ApplyDisplayProperties(p);
    }

    public static async Task RunAsync(int seconds)
    {
        using var p = new FakePlayer();
        await p.StartAsync();
        await Task.Delay(seconds * 1000);
    }

    static async Task<IRandomAccessStream> ToStream(byte[] data)
    {
        var s = new InMemoryRandomAccessStream();
        await s.WriteAsync(data.AsBuffer());
        s.Seek(0);
        return s;
    }

    static byte[] Wave(int seconds)
    {
        const int rate = 44100;
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        int bytes = rate * seconds * 2;
        w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(bytes);
        for (int i = 0; i < rate * seconds; i++)
        {
            double t = i / (double)rate, beat = t % 0.6;
            w.Write((short)(26000 * Math.Exp(-beat * 18) * Math.Sin(2 * Math.PI * 62 * beat)));
        }
        return ms.ToArray();
    }

    static byte[] Cover()
    {
        var px = new byte[200 * 200 * 4];
        for (int i = 0; i < 200 * 200; i++)
        {
            bool top = i < 200 * 110;
            px[i * 4] = (byte)(top ? 60 : 220); px[i * 4 + 1] = (byte)(top ? 90 : 160); px[i * 4 + 2] = (byte)(top ? 240 : 20); px[i * 4 + 3] = 255;
        }
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(200, 200, 96, 96, PixelFormats.Bgra32, null, px, 800)));
        var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    public void Dispose() => _player.Dispose();
}
