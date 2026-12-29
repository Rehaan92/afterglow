using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using Windows.Media.Control;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

/// <summary>
/// What the real Spotify on this PC lets another program do, through Windows' media controls and ordinary song links only. Never part of
/// the other checks: it changes what plays. Spotify is muted while it runs, and gets its sound back at the end.
/// </summary>
static class LiveSpotify
{
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint window, out uint pid);

    static readonly (string Id, string Title)[] Links = [("4uLU6hMCjMI75M1A2tKUQC", "Never Gonna Give You Up"), ("11dFghVXANMlKmJXsNCbNl", "Cut To The Feeling"), ("3n3Ppam7vgaVa1iaRUc9Lp", "Mr. Brightside")];

    static GlobalSystemMediaTransportControlsSession? _s;
    static GlobalSystemMediaTransportControlsSessionManager _m = null!;
    static GlobalSystemMediaTransportControlsSession? Player => _m.GetSessions().FirstOrDefault(s => s.SourceAppUserModelId.Contains("spotify", StringComparison.OrdinalIgnoreCase));
    static bool Playing => _s?.GetPlaybackInfo()?.PlaybackStatus == Status.Playing;
    static async Task<string> Title() { try { return (await _s!.TryGetMediaPropertiesAsync())?.Title ?? ""; } catch (Exception ex) when (ex is COMException or UnauthorizedAccessException) { return ""; } }
    static double Position()
    {
        var t = _s!.GetTimelineProperties();
        return (t.Position - t.StartTime).TotalSeconds + (Playing ? (DateTimeOffset.UtcNow - t.LastUpdatedTime).TotalSeconds : 0);
    }

    static async Task<int?> Until(Func<Task<bool>> done, double seconds)
    {
        var w = Stopwatch.StartNew();
        while (w.Elapsed.TotalSeconds < seconds) { if (await done()) return (int)w.ElapsedMilliseconds; await Task.Delay(25); }
        return null;
    }
    static Task<int?> Until(Func<bool> done, double seconds) => Until(() => Task.FromResult(done()), seconds);

    static bool SpotifyInFront() { GetWindowThreadProcessId(GetForegroundWindow(), out uint pid); try { using var p = Process.GetProcessById((int)pid); return p.ProcessName.Equals("Spotify", StringComparison.OrdinalIgnoreCase); } catch (ArgumentException) { return false; } }

    // Whether each of Spotify's sounds was muted before.
    static readonly ConcurrentDictionary<string, bool> Was = [];
    static void Mute(bool back)
    {
        using var devices = new MMDeviceEnumerator();
        using var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        var all = device.AudioSessionManager.Sessions;
        for (int i = 0; i < all.Count; i++)
        {
            using var s = all[i];
            try
            {
                using var p = Process.GetProcessById((int)s.GetProcessID);
                if (!p.ProcessName.Equals("Spotify", StringComparison.OrdinalIgnoreCase)) continue;
                if (back) { if (Was.TryGetValue(s.GetSessionIdentifier, out bool was)) s.SimpleAudioVolume.Mute = was; continue; }
                Was.TryAdd(s.GetSessionIdentifier, s.SimpleAudioVolume.Mute);
                if (!s.SimpleAudioVolume.Mute) s.SimpleAudioVolume.Mute = true;
            }
            catch (Exception ex) when (ex is COMException or ArgumentException or InvalidOperationException) { }
        }
    }

    /// <summary>Song links in different states and spellings.</summary>
    static async Task Ways()
    {
        string exe = Process.GetProcessesByName("Spotify").Select(p => { try { return p.MainModule?.FileName; } catch (System.ComponentModel.Win32Exception) { return null; } }).First(p => p is not null)!;
        void Open(string link) => Process.Start(new ProcessStartInfo(link) { UseShellExecute = true })?.Dispose();
        var ways = new (string Name, bool Pause, Action<string> Go)[]
        {
            ("paused, spotify:track", true, id => Open("spotify:track:" + id)),
            ("paused, spotify:track", true, id => Open("spotify:track:" + id)),
            ("paused, spotify:track", true, id => Open("spotify:track:" + id)),
            ("paused, with a time", true, id => Open($"spotify:track:{id}#0:50")),
            ("playing, with a time", false, id => Open($"spotify:track:{id}#0:50")),
            ("playing, :play", false, id => Open($"spotify:track:{id}:play")),
            ("playing, --uri", false, id => Process.Start(new ProcessStartInfo(exe, "--uri=spotify:track:" + id) { UseShellExecute = false })?.Dispose()),
            ("playing, twice", false, id => { Open("spotify:track:" + id); Thread.Sleep(700); Open("spotify:track:" + id); }),
        };
        int n = 0;
        foreach (var (name, pause, go) in ways)
        {
            var (id, title) = Links[n++ % 3];
            if (pause) { await _s!.TryPauseAsync(); await Until(() => !Playing, 3); await Task.Delay(300); }
            else { await _s!.TryPlayAsync(); await Until(() => Playing, 3); }
            bool before = SpotifyInFront();
            go(id);
            var t = await Until(async () => (await Title()).StartsWith(title, StringComparison.OrdinalIgnoreCase) && Playing, 6);
            bool loaded = t is null && (await Title()).StartsWith(title, StringComparison.OrdinalIgnoreCase);
            Console.WriteLine($"       {name}: {(t is { } v ? $"plays after {v} ms, at {Position():0} s" : loaded ? "is there but does not play" : Playing ? "the old song goes on" : "nothing happens")}{(!before && SpotifyInFront() ? ", window came to the front" : "")}");
            await Task.Delay(400);
        }
    }

    /// <summary>What a DJ would do between two songs: pause, open the link, jump to the key part. And the same with Spotify's own next song.</summary>
    static async Task Changes(Action<string, bool, string> check)
    {
        async Task<string?> There(double to)
        {
            await _s!.TryChangePlaybackPositionAsync((long)(to * TimeSpan.TicksPerSecond));
            if (await Until(() => Playing && Math.Abs(Position() - to) < 1.5, 3) is null) return "no jump";
            return null;
        }
        async Task<bool> Stays(double from) { await Task.Delay(1300); return Playing && Position() > from + 0.8 && Position() < from + 5; }
        var links = new List<string>(); int good = 0, fronts = 0;
        await _s!.TryPlayAsync(); await Until(() => Playing, 3);
        for (int i = 0; i < 8; i++)
        {
            var (id, title) = Links[i % 3];
            double to = 40 + i * 5;
            bool before = SpotifyInFront();
            var w = Stopwatch.StartNew();
            await _s.TryPauseAsync(); await Until(() => !Playing, 2);
            Process.Start(new ProcessStartInfo("spotify:track:" + id) { UseShellExecute = true })?.Dispose();
            var t = await Until(async () => Playing && (await Title()).StartsWith(title, StringComparison.OrdinalIgnoreCase), 7);
            string? wrong = t is null ? "did not play" : await There(to);
            long all = w.ElapsedMilliseconds;
            if (wrong is null && !(await Stays(to) && (await Title()).StartsWith(title, StringComparison.OrdinalIgnoreCase))) wrong = "did not stay";
            if (wrong is null) good++;
            if (!before && SpotifyInFront()) fronts++;
            links.Add(wrong ?? $"{all} ms");
        }
        check("pause, link, key part", good == 8, $"{good} of 8: {string.Join(", ", links)}; window came to the front {fronts} times");
        var next = new List<string>(); good = 0;
        for (int i = 0; i < 5; i++)
        {
            string was = await Title();
            var w = Stopwatch.StartNew();
            await _s.TrySkipNextAsync();
            var t = await Until(async () => await Title() is { Length: > 0 } n && n != was, 5);
            string? wrong = t is null ? "did not change" : await There(45);
            long all = w.ElapsedMilliseconds;
            if (wrong is null && !await Stays(45)) wrong = "did not stay";
            if (wrong is null) good++;
            next.Add(wrong ?? $"{all} ms");
        }
        check("next song in Spotify's queue, key part", good == 5, $"{good} of 5: {string.Join(", ", next)}");
    }

    /// <summary>The DJ takes over the song that is there. Leaves the queue alone, and puts the song back to where it was.</summary>
    static async Task Queue(Action<string, bool, string> check)
    {
        var system = new Afterglow.Services.SystemMedia();
        await system.StartAsync();
        await Until(() => system.Track is not null, 4);
        string title = await Title(); double from = Position();
        var media = new Afterglow.Dj.MediaSwitch(system);
        var links = new List<string>();
        var deck = new Afterglow.Dj.SpotifyDeck(system, media, new Afterglow.Dj.SongBook(null), new Afterglow.Dj.DjSettings(), l => { links.Add(l); return false; }, null);
        await deck.StartQueueAsync();
        await Until(() => Playing, 4);
        await Task.Delay(4000);
        double now = Position();
        check("following the queue goes on with the song that is there", deck.Mode == Afterglow.Dj.DeckMode.Queue && await Title() == title && links.Count == 0 && now > from && now < from + 12, $"from {from:0.0} to {now:0.0} s, {deck.Note}");
        deck.Leave();
        await _s!.TryPauseAsync(); await Until(() => !Playing, 3);
        await _s.TryChangePlaybackPositionAsync((long)(from * TimeSpan.TicksPerSecond));
    }

    public static async Task RunAsync(Action<string, bool, string> check, bool ways = false, bool changes = false, bool queue = false)
    {
        _m = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        _s = Player;
        if (_s is null) { check("Spotify is there", false, "open Spotify and play something once"); return; }
        bool wasPlaying = Playing, on = true;
        var quiet = Task.Run(async () => { while (Volatile.Read(ref on)) { try { Mute(false); } catch (COMException) { } await Task.Delay(100); } });
        string Ms(int? t) => t is { } v ? $"{v} ms" : "never";
        try
        {
            await Task.Delay(300);
            var c = _s.GetPlaybackInfo().Controls;
            Console.WriteLine($"       was {(wasPlaying ? "playing" : "paused")}; it says it can: play {c.IsPlayEnabled || c.IsPauseEnabled}, next {c.IsNextEnabled}, jump {c.IsPlaybackPositionEnabled}");

            if (queue) { if (wasPlaying) Console.WriteLine("       not tried: the user is listening"); else await Queue(check); return; }
            if (ways) { await Ways(); return; }
            if (changes) { await Changes(check); return; }

            // ---- play and pause ----
            var times = new List<int?>();
            if (Playing) { await _s.TryPauseAsync(); await Until(() => !Playing, 3); }
            for (int i = 0; i < 3; i++)
            {
                await Task.Delay(400); await _s.TryPlayAsync(); times.Add(await Until(() => Playing, 4));
                await Task.Delay(400); await _s.TryPauseAsync(); times.Add(await Until(() => !Playing, 4));
            }
            check("play and pause", times.All(t => t is not null), string.Join(", ", times.Select(Ms)));

            // ---- jumping ----
            await _s.TryPlayAsync(); await Until(() => Playing, 4);
            var jumps = new List<string>(); int good = 0;
            foreach (double to in new[] { 60.0, 95, 30, 75 })
            {
                await _s.TryChangePlaybackPositionAsync((long)(to * TimeSpan.TicksPerSecond));
                var t = await Until(() => Math.Abs(Position() - to) < 1.5, 3);
                await Task.Delay(1200);
                double now = Position();
                bool ok = t is not null && now > to + 0.4 && now < to + 5;
                if (ok) good++;
                jumps.Add($"to {to:0} s: {Ms(t)}, then at {now:0.0}");
            }
            check("jumping to a time", good == 4, string.Join("; ", jumps));

            // ---- skip ----
            var skips = new List<int?>();
            for (int i = 0; i < 2; i++) { string was = await Title(); await _s.TrySkipNextAsync(); skips.Add(await Until(async () => await Title() is { Length: > 0 } t && t != was, 5)); await Task.Delay(500); }
            check("skip", skips.All(t => t is not null), string.Join(", ", skips.Select(Ms)));

            // ---- song links ----
            var opened = new List<string>(); int plays = 0, fronts = 0, starts = 0;
            for (int i = 0; i < 5; i++)
            {
                var (id, title) = Links[i % 3];
                bool paused = i == 3;
                if (paused) { await _s.TryPauseAsync(); await Until(() => !Playing, 3); }
                bool before = SpotifyInFront();
                Process.Start(new ProcessStartInfo("spotify:track:" + id) { UseShellExecute = true })?.Dispose();
                var t = await Until(async () => (await Title()).StartsWith(title, StringComparison.OrdinalIgnoreCase) && Playing, 7);
                if (t is not null) plays++;
                bool front = !before && SpotifyInFront();
                if (front) fronts++;
                string extra = "";
                if (t is not null)
                {
                    // Straight on to the key part
                    await _s.TryChangePlaybackPositionAsync(50 * TimeSpan.TicksPerSecond);
                    var j = await Until(() => Math.Abs(Position() - 50) < 1.5, 3);
                    await Task.Delay(900);
                    bool there = j is not null && Position() is > 50 and < 54 && (await Title()).StartsWith(title, StringComparison.OrdinalIgnoreCase);
                    if (there) starts++;
                    extra = $", at its key part after {Ms(there ? t + j : null)}";
                }
                opened.Add($"{(paused ? "while paused " : "")}{Ms(t)}{extra}{(front ? ", window came to the front" : before ? ", was in front already" : "")}");
                await Task.Delay(500);
            }
            check("opening a song link plays it", plays == 5, $"{plays} of 5: {string.Join("; ", opened)}");
            check("a link, then straight to the key part", starts == 5, $"{starts} of 5");
            Console.WriteLine($"       Spotify's window came to the front {fronts} times");
        }
        finally
        {
            if (!wasPlaying) await _s.TryPauseAsync();
            await Task.Delay(400);
            Volatile.Write(ref on, false);
            await quiet;
            Mute(true);
            Console.WriteLine($"       sound given back to {Was.Count} of Spotify's outputs");
        }
    }
}
