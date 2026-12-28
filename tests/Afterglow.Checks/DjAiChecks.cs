using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Afterglow.Core;
using Afterglow.Dj;
using Afterglow.Services;

/// <summary>Smart AI against a pretend server, and the voice. Nothing goes over the internet and nothing is heard.</summary>
static partial class DjChecks
{
    sealed class PretendAi(Func<string, (HttpStatusCode, string)> answer, int wait = 0) : HttpMessageHandler
    {
        public string Sent = "", Head = "", Where = ""; public int Count;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken stop)
        {
            Count++;
            (Sent, Head, Where) = (await r.Content!.ReadAsStringAsync(stop), r.Headers.ToString(), r.RequestUri!.ToString());
            if (wait > 0) await Task.Delay(wait, stop);
            var (code, text) = answer(Sent);
            if (code == 0) throw new HttpRequestException("no internet");
            return new HttpResponseMessage(code) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        }
    }

    static string Says(object inner, string stop = "end_turn") => JsonSerializer.Serialize(new { stop_reason = stop, content = new object[] { new { type = "thinking", thinking = "" }, new { type = "text", text = inner as string ?? JsonSerializer.Serialize(inner) } } });

    /// <summary>The real speakers get three seconds of pure silence, while the PC is kept busy.</summary>
    public static void SpeakerOut(Action<string, bool, string> check)
    {
        long frames = 0; double longest = 0; long last = 0; int calls = 0;
        using var o = new Speaker();
        o.Start(b =>
        {
            b.Clear();
            long now = Stopwatch.GetTimestamp();
            if (calls++ > 3) longest = Math.Max(longest, Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
            last = now; Interlocked.Add(ref frames, b.Length / 2);
        });
        Thread.Sleep(600);
        long from = Interlocked.Read(ref frames); var w = Stopwatch.StartNew(); bool busy = true;
        var load = Enumerable.Range(0, Environment.ProcessorCount / 2).Select(_ => { var t = new Thread(() => { double x = 1; while (Volatile.Read(ref busy)) x = Math.Sin(x) + new byte[2000].Length; }) { IsBackground = true, Priority = ThreadPriority.BelowNormal }; t.Start(); return t; }).ToList();
        Thread.Sleep(3000);
        double rate = (Interlocked.Read(ref frames) - from) / w.Elapsed.TotalSeconds;
        busy = false;
        check("the real speakers are fed steadily, also when the PC is busy", o.Trouble is null && Math.Abs(rate / Pcm.Rate - 1) < 0.05 && longest < 125, $"{rate:0} samples a second, longest wait {longest:0} ms, ran dry {o.Gaps} times, {o.Trouble}");
        o.Stop();
    }

    /// <summary>Thousands of songs in the library and all of them in the queue.</summary>
    public static async Task LargeAsync(Action<string, bool, string> check)
    {
        var r = new Random(4);
        DjSong Song(int i)
        {
            var f = new SongFacts { Duration = 200, End = 200, Energy = r.NextDouble(), BeatClarity = 0.8, Key = r.Next(12), Minor = r.Next(2) == 0 };
            f.SetBeat(80 + r.NextDouble() * 90, 0.2);
            return new DjSong { Id = "s" + i, Title = "Title " + i, Artist = "Artist " + r.Next(400), Path = $@"X:\none\{i}.mp3", Facts = f };
        }
        var songs = Enumerable.Range(0, 5000).Select(Song).ToList();
        using var rig = new Rig("large");
        double Time(Action a) { var w = Stopwatch.StartNew(); a(); return w.Elapsed.TotalMilliseconds; }
        double add = Time(() => rig.Dj.Add(songs)), change = Time(rig.Dj.ChangeNext), more = Time(rig.Dj.MoreEnergy), order = Time(() => rig.Dj.SettingsChanged(true)), move = Time(() => rig.Dj.Move(rig.Dj.Queue[4000], 0));
        check("5000 songs in the queue stay quick", new[] { add, change, more, order, move }.Max() < 1000 && rig.Dj.Queue.Count == 5000, $"add {add:0}, change {change:0}, more energy {more:0}, new order {order:0}, move {move:0} ms");
        await Task.Yield();
    }

    public static async Task AiAsync(Action<string, bool, string> check)
    {
        DjSong Song(string t, string a, double bpm) { var f = new SongFacts { Duration = 200, End = 200, Energy = 0.55 }; f.SetBeat(bpm, 0.2); return new DjSong { Id = "id-" + t, Title = t, Artist = a, Path = $@"C:\Users\somebody\Music\secret folder\{t}.mp3", Facts = f }; }
        var songs = Enumerable.Range(0, 30).Select(i => Song("Title " + i, "Artist " + i % 7, 90 + i)).ToList();
        string dir = Temp("ai"); const string key = "pretend-key-for-checks-0123456789";
        var good = new PretendAi(_ => (HttpStatusCode.OK, Says(new { songs = new object[] { new { id = 4, why = "similar speed, calmer" }, new { id = 4, why = "twice" }, new { id = 999, why = "not there" }, new { id = -1, why = "the one that plays" }, new { id = 1, why = "a very long reason that goes on and on and on, far beyond what fits on the screen" } }, note = "Calmer from here." })));
        using (var ai = new SmartAi(dir, good))
        {
            var none = await ai.AskAsync("calmer", songs[0], songs.Take(5), songs);
            check("without a key nothing is sent", none.Problem is not null && good.Count == 0, none.Problem ?? "");
            check("nonsense is not taken as a key", ai.SetKey("hello") is not null && !ai.HasKey, "");
            check("a key is kept", ai.SetKey("  " + key + "\n") is null && ai.HasKey, "");
            var got = await ai.AskAsync("make it calmer", songs[0], songs.Take(5), songs);
            // The queue without the song that plays: 0 = Title 1, 4 is the first one of the library
            check("songs come back in order; unknown and repeated ones are left out", got.Problem is null && got.Songs.Select(s => s.Song.Title).SequenceEqual(["Title 5", "Title 2"]) && got.Songs[1].Reason.Length <= 60 && got.Note == "Calmer from here.", string.Join(", ", got.Songs));
            check("it goes to the right address with the key only in the header", good.Where == "https://api.anthropic.com/v1/messages" && good.Head.Contains("x-api-key: " + key) && !good.Sent.Contains(key), good.Where);
            string sent = JsonDocument.Parse(good.Sent).RootElement.GetProperty("messages")[0].GetProperty("content").GetString()!;
            check("only title, artist, BPM, key and energy are sent, no paths or ids", sent.Contains("[0,\"Title 1\",\"Artist 1\",91,") && !good.Sent.Contains("Users") && !good.Sent.Contains("secret") && !good.Sent.Contains(".mp3") && !good.Sent.Contains("id-Title") && !good.Sent.Contains(Environment.UserName), sent[..Math.Min(sent.Length, 230)]);
        }
        byte[] file = File.ReadAllBytes(Path.Combine(dir, "ai.bin"));
        check("the key on the disk is encrypted", !Encoding.UTF8.GetString(file).Contains("pretend") && !Encoding.Unicode.GetString(file).Contains("pretend"), $"{file.Length} bytes");
        using (var again = new SmartAi(dir, good)) { bool there = again.HasKey; again.Forget(); check("it is there again after a restart, until it is removed", there && !again.HasKey && !File.Exists(Path.Combine(dir, "ai.bin")), ""); }

        async Task Bad(string name, PretendAi net, string part, double most = 1)
        {
            using var ai = new SmartAi(null, net) { Patience = TimeSpan.FromSeconds(0.5) };
            ai.SetKey(key);
            var w = Stopwatch.StartNew();
            var got = await ai.AskAsync("make it calmer", null, [], songs);
            check(name, got.Problem?.Contains(part) == true && got.Songs.Count == 0 && w.Elapsed.TotalSeconds < most, $"{got.Problem} after {w.Elapsed.TotalSeconds:0.00} s");
        }
        await Bad("a slow AI is given up", new PretendAi(_ => (HttpStatusCode.OK, ""), 20000), "too long");
        await Bad("no internet", new PretendAi(_ => (0, "")), "internet");
        await Bad("a wrong key", new PretendAi(_ => (HttpStatusCode.Unauthorized, "{}")), "not accepted");
        await Bad("busy", new PretendAi(_ => ((HttpStatusCode)529, "{}")), "busy");
        await Bad("rubbish", new PretendAi(_ => (HttpStatusCode.OK, "<html>")), "could not be used");
        await Bad("an answer that was cut off", new PretendAi(_ => (HttpStatusCode.OK, Says("{\"songs\":[", "max_tokens"))), "could not be used");
        await Bad("a refusal", new PretendAi(_ => (HttpStatusCode.OK, Says("", "refusal"))), "could not be used");
        var s = new DjSettings();
        bool calm = SmartAi.Offline("Make it calmer", s, out double push) && push < 0, party = SmartAi.Offline("time to PARTY", s, out _) && s.Mood == Mood.Party, what = !SmartAi.Offline("what is the capital of France", s, out _);
        check("offline, the same words still do something", calm && party && what, "");

        // The voice: made by Windows, straight into memory
        check("Windows has a voice", Voice.Available, "");
        var clock = Stopwatch.StartNew();
        var said = await Voice.SayAsync("Up next: Copper Sky, by Tin Harbour.");
        check("a line is spoken into memory", said is { Length: > Pcm.Rate } && said.Max(Math.Abs) is > 0.2f and <= 0.86f && Math.Abs(said[0]) < 0.01f && Math.Abs(said[^1]) < 0.01f, $"{(said?.Length ?? 0) / (double)Pcm.Rate:0.0} s of speech in {clock.ElapsedMilliseconds} ms");
        check("broken sound is no line", Voice.FromWave([1, 2, 3]) is null && Voice.FromWave(new byte[2000]) is null, "");

        using var rig = new Rig("voice");
        var titles = MadeSong.Mixed.Take(4).ToList();
        Parallel.ForEach(titles, x => rig.File(x.Title, x.Artist, x.Make()));
        await rig.Scan();
        (rig.Settings.Voice, rig.Settings.Beats) = (true, 8);
        var lines = new List<string>(); rig.Dj.Speak = async t => { lines.Add(t); return await Voice.SayAsync(t); };
        rig.Dj.Add(rig.Library.Songs);
        rig.Dj.Play();
        // Three changes, with the time in each song when the voice was heard
        var over = new List<string>(); int spoken = 0; bool was = false;
        for (int i = 0; i < 9000 && rig.Songs.Count < 4; i++)
        {
            await rig.Play(0.05);
            bool now = rig.Dj.Mixer.Speaking;
            if (now && !was) spoken++;
            was = now;
            if (!now || rig.Dj.Current is not { } c) continue;
            var m = rig.Dj.Mixer.Now;
            for (int d = 0; d < 2; d++) if (m.Playing(d) && rig.Dj.Mixer.Song(d) is { } on && on.Facts.Sung(m.Position(d) - 0.05, m.Position(d)) > 0.02) over.Add($"{on.Song.Title} at {m.Position(d):0.0}");
        }
        check("the voice says the next title, never while somebody sings", spoken >= 1 && over.Count == 0 && lines.All(l => titles.Any(t => l.Contains(t.Title))), $"{spoken} of {lines.Count} lines: {string.Join(" | ", lines)}; over singing: {string.Join(", ", over.Take(3))}");
        check("no clipping and no gap with the voice", rig.Out.Peak <= 1 && rig.Out.Silence < 0.3, $"peak {rig.Out.Peak:0.00}, longest silence {rig.Out.Silence:0.00} s");
        Directory.Delete(dir, true);
    }
}
