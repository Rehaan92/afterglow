using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Threading;
using Afterglow.Core;
using Afterglow.Dj;
using Afterglow.Services;
using NAudio.MediaFoundation;
using NAudio.Wave;

/// <summary>Music files, the library, the picker and whole sets, all without a sound.</summary>
static partial class DjChecks
{
    /// <summary>Speakers that play as fast as they are told to, and remember what matters.</summary>
    sealed class Pump : IOutput
    {
        Fill? _fill; readonly float[] _b = new float[441 * 2];
        public long Heard { get; private set; }
        public string? Trouble => null;
        /// <summary>The longest silence so far, in seconds, the largest jump and the loudest sample.</summary>
        public double Silence, Jump, JumpAt; public float Peak; double _quiet; readonly float[] _last = new float[4];
        public readonly List<double> Loud = []; double _sum; int _n;
        public void Start(Fill fill) => _fill = fill;
        public void Stop() => _fill = null;
        public void Dispose() { }
        public void Play(double seconds)
        {
            for (int k = (int)Math.Round(seconds * 100); k > 0 && _fill is { } f; k--)
            {
                f(_b);
                double e = 0;
                for (int i = 0; i < _b.Length; i++)
                {
                    float v = _b[i];
                    Peak = Math.Max(Peak, Math.Abs(v));
                    e += v * v;
                }
                _sum += e; if ((_n += 441) >= Pcm.Rate) { Loud.Add(10 * Math.Log10(_sum / _n / 2 + 1e-9)); (_sum, _n) = (0, 0); }
                _quiet = Math.Sqrt(e / _b.Length) < 0.002 ? _quiet + 0.01 : 0;
                Silence = Math.Max(Silence, _quiet);
                Heard += 441;
            }
        }
    }

    static string Temp(string name) { string d = Path.Combine(Path.GetTempPath(), "afterglow-checks", name + "-" + Environment.ProcessId); Directory.CreateDirectory(d); return d; }

    static void Encode(Pcm p, string path)
    {
        var bytes = new byte[p.Frames * 4];
        Buffer.BlockCopy(p.Data, 0, bytes, 0, bytes.Length);
        var wave = new RawSourceWaveStream(new MemoryStream(bytes), new WaveFormat(Pcm.Rate, 16, 2));
        MediaFoundationApi.Startup();
        switch (Path.GetExtension(path))
        {
            case ".mp3": MediaFoundationEncoder.EncodeToMp3(wave, path, 192000); break;
            case ".m4a": MediaFoundationEncoder.EncodeToAac(wave, path, 192000); break;
            case ".flac":
                File.WriteAllBytes(path, Flac(p));
                break;
            default: WaveFileWriter.CreateWaveFile(path, wave); break;
        }
    }

    /// <summary>The simplest FLAC there is: whole samples, nothing made smaller.</summary>
    static byte[] Flac(Pcm p)
    {
        var o = new List<byte>(p.Frames * 3);
        ulong bits = 0; int have = 0; const int block = 4096;
        void Put(uint v, int n) { bits = bits << n | v & (uint)((1UL << n) - 1); have += n; while (have >= 8) { have -= 8; o.Add((byte)(bits >> have)); } }
        o.AddRange("fLaC"u8.ToArray());
        Put(1, 1); Put(0, 7); Put(34, 24); Put(block, 16); Put(block, 16); Put(0, 24); Put(0, 24); Put(Pcm.Rate, 20); Put(1, 3); Put(15, 5); Put(0, 4); Put((uint)p.Frames, 32);
        for (int i = 0; i < 16; i++) Put(0, 8);
        for (int f = 0; f * block < p.Frames; f++)
        {
            int n = Math.Min(block, p.Frames - f * block), start = o.Count;
            Put(0xFFF8, 16); Put(7, 4); Put(9, 4); Put(1, 4); Put(4, 3); Put(0, 1);
            if (f < 0x80) Put((uint)f, 8); else if (f < 0x800) { Put((uint)(0xC0 | f >> 6), 8); Put((uint)(0x80 | f & 63), 8); } else { Put((uint)(0xE0 | f >> 12), 8); Put((uint)(0x80 | f >> 6 & 63), 8); Put((uint)(0x80 | f & 63), 8); }
            Put((uint)n - 1, 16);
            int c8 = 0; for (int i = start; i < o.Count; i++) { c8 ^= o[i]; for (int k = 0; k < 8; k++) c8 = (c8 & 128) != 0 ? c8 << 1 ^ 7 : c8 << 1; c8 &= 255; } Put((uint)c8, 8);
            for (int ch = 0; ch < 2; ch++) { Put(2, 8); for (int i = 0; i < n; i++) Put((uint)(ushort)p.Data[(f * block + i) * 2 + ch], 16); }
            int c16 = 0; for (int i = start; i < o.Count; i++) { c16 ^= o[i] << 8; for (int k = 0; k < 8; k++) c16 = (c16 & 0x8000) != 0 ? c16 << 1 ^ 0x8005 : c16 << 1; c16 &= 0xFFFF; } Put((uint)c16, 16);
        }
        return [.. o];
    }

    static byte[] Big(int v) { var b = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(b, v); return b; }
    static byte[] Join(params byte[][] parts) => [.. parts.SelectMany(p => p)];
    static byte[] Id3(string title, string artist, byte[] cover)
    {
        byte[] Frame(string id, byte[] body) => Join(Encoding.ASCII.GetBytes(id), Big(body.Length), [0, 0], body);
        byte[] Text(string s) => Join([1, 0xFF, 0xFE], Encoding.Unicode.GetBytes(s));
        var all = Join(Frame("TIT2", Text(title)), Frame("TPE1", Text(artist)), Frame("TCON", Text("(17)")), Frame("TYER", Text("1994")), Frame("APIC", Join([0], Encoding.ASCII.GetBytes("image/png\0"), [3, 0], cover)), new byte[64]);
        int n = all.Length;
        return Join(Encoding.ASCII.GetBytes("ID3"), [3, 0, 0, (byte)(n >> 21 & 127), (byte)(n >> 14 & 127), (byte)(n >> 7 & 127), (byte)(n & 127)], all);
    }

    public static async Task FilesAsync(Action<string, bool, string> check)
    {
        string dir = Temp("files");
        try
        {
            var song = Named("Paper Engine");
            var pcm = song.Make();
            // The first 40 seconds are enough here.
            var part = new Pcm(pcm.Data[..(40 * Pcm.Rate * 2)], 40 * Pcm.Rate);
            byte[] cover = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
            cover = [.. cover, .. new byte[60]];
            var loads = new List<string>(); bool all = true;
            foreach (string kind in Pcm.Kinds)
            {
                string file = Path.Combine(dir, $"03 - The Makers - Song {kind[1..]}{kind}");
                try
                {
                    Encode(part, file);
                    var got = Pcm.Load(file);
                    // Compare with the original: the encoders put a little silence before it.
                    int best = 0; double like = -1;
                    for (int lag = -200; lag < 3000; lag++) { double ab = 0, aa = 1, bb = 1; for (int i = 0; i < 3000; i++) { double a = part.Data[(20 * Pcm.Rate + i * 7) * 2], b = got.Data[(20 * Pcm.Rate + i * 7 + lag) * 2]; ab += a * b; aa += a * a; bb += b * b; } double v = ab / Math.Sqrt(aa * bb); if (v > like) (like, best) = (v, lag); }
                    all &= like > 0.97 && Math.Abs(got.Seconds - 40) < 0.3;
                    loads.Add($"{kind} {got.Seconds:0.00} s, like {like:0.000}, {best} samples late");
                }
                catch (Exception ex) { all = false; loads.Add($"{kind}: {ex.GetType().Name} {ex.Message}"); }
            }
            check("MP3, M4A, FLAC and WAV are unpacked as they were", all, string.Join("; ", loads));

            string mp3 = Path.Combine(dir, "Song mp3.mp3"), plain = Path.Combine(dir, "03 - The Makers - Song mp3.mp3");
            File.WriteAllBytes(mp3, Join(Id3("Zażółć 夜", "The Mäkers", cover), File.ReadAllBytes(plain)));
            var t = Tags.Read(mp3);
            check("an MP3 tells its title, artist and cover", t.Title == "Zażółć 夜" && t.Artist == "The Mäkers" && t.Cover?.Length == cover.Length && Pcm.Load(mp3).Seconds > 39, $"{t.Title}, {t.Artist}, {t.Cover?.Length}");
            check("an MP3 tells its genre and year, also as an old number", t.Genre == "Rock" && t.Year == 1994 && Tags.Genre("(4)Disco") == "Disco Disco" && Tags.Genre("80s Pop") == "80s Pop" && Tags.Genre("7") == "Hip-Hop" && Tags.Year("2003-05-01") == 2003, $"{t.Genre} {t.Year}");
            t = Tags.Read(plain);
            check("without details the file name helps", t.Title == "Song mp3" && t.Artist == "The Makers" && t.Cover is null, $"{t.Title}, {t.Artist}");
            File.WriteAllText(Path.ChangeExtension(plain, ".lrc"), "[00:01.00]One\n[00:03.00]Two");
            check("lyrics beside the song are found", Tags.Read(plain).Lrc?.Contains("Two") == true, "");

            byte[] Little(int v) => BitConverter.GetBytes(v);
            byte[] Said(string s) { var u = Encoding.UTF8.GetBytes(s); return Join(Little(u.Length), u); }
            var words = Join(Said("test"), Little(6), Said("GENRE=Pop"), Said("Genre=Soul"), Said("DATE=2012-03-04"), Said("TITLE=Flac Title"), Said("artist=Flac Artist"), Said("LYRICS=[00:01.00]La\n[00:02.00]Le"));
            var mime = Encoding.ASCII.GetBytes("image/png");
            var picture = Join(Big(3), Big(mime.Length), mime, Big(0), Big(1), Big(1), Big(24), Big(0), Big(cover.Length), cover);
            byte[] Block(int kind, bool last, byte[] body) => Join([(byte)(kind | (last ? 128 : 0)), (byte)(body.Length >> 16), (byte)(body.Length >> 8), (byte)body.Length], body);
            string flac = Path.Combine(dir, "x.flac");
            File.WriteAllBytes(flac, Join(Encoding.ASCII.GetBytes("fLaC"), Block(0, false, new byte[34]), Block(4, false, words), Block(6, true, picture)));
            t = Tags.Read(flac);
            check("a FLAC tells its title, artist, cover and lyrics", t.Title == "Flac Title" && t.Artist == "Flac Artist" && t.Cover?.Length == cover.Length && t.Lrc?.Contains("Le") == true && t.Genre == "Pop, Soul" && t.Year == 2012, $"{t.Genre} {t.Year}, {t.Title}, {t.Artist}, {t.Cover?.Length}");

            byte[] Atom(string name, params byte[][] body) { var b = Join(body); return Join(Big(b.Length + 8), Encoding.Latin1.GetBytes(name), b); }
            byte[] Data(int kind, byte[] body) => Atom("data", Big(kind), Big(0), body);
            string m4a = Path.Combine(dir, "x.m4a");
            File.WriteAllBytes(m4a, Join(Atom("ftyp", Encoding.ASCII.GetBytes("M4A "), Big(0)), Atom("mdat", new byte[500]), Atom("moov", Atom("udta", Atom("meta", Big(0), Atom("ilst", Atom("\u00A9nam", Data(1, Encoding.UTF8.GetBytes("Four Title"))), Atom("\u00A9ART", Data(1, Encoding.UTF8.GetBytes("Four Artist"))), Atom("gnre", Data(0, [0, 9])), Atom("\u00A9day", Data(1, Encoding.UTF8.GetBytes("1987"))), Atom("covr", Data(14, cover))))))));
            t = Tags.Read(m4a);
            check("an M4A tells its title, artist and cover", t.Title == "Four Title" && t.Artist == "Four Artist" && t.Cover?.Length == cover.Length && t.Genre == "Jazz" && t.Year == 1987, $"{t.Genre} {t.Year}, {t.Title}, {t.Artist}, {t.Cover?.Length}");

            // Damaged files: whatever is in them, nothing may break.
            var random = new Random(5); int broken = 0; string bad = Path.Combine(dir, "bad.bin");
            foreach (string file in new[] { mp3, flac, m4a, Path.Combine(dir, "03 - The Makers - Song wav.wav") })
            {
                var head = File.ReadAllBytes(file).Take(4000).ToArray();
                for (int i = 0; i < 150; i++)
                {
                    var b = head.ToArray();
                    for (int k = 0; k < 12; k++) b[random.Next(Math.Min(b.Length, 300))] = (byte)random.Next(256);
                    File.WriteAllBytes(bad, b[..random.Next(1, b.Length)]);
                    try { Tags.Read(bad); } catch (Exception) { broken++; }
                }
            }
            check("600 damaged files are read without trouble", broken == 0, $"{broken}");
            File.Delete(bad);

            // The library
            File.WriteAllBytes(Path.Combine(dir, "nothing.mp3"), new byte[5000]);
            File.Delete(flac); File.Delete(m4a);
            string data = Temp("files-data");
            var lib = new Library(data, null);
            int scanned = 0; lib.Scanned += _ => scanned++;
            await lib.AddFolderAsync(dir);
            var watch = Stopwatch.StartNew();
            while (lib.Waiting > 0 && watch.Elapsed.TotalSeconds < 30) await Task.Delay(20);
            check("a folder is searched and every song scanned", lib.Songs.Count == 6 && scanned == 5 && lib.Songs.Count(s => s.Problem is not null) == 1 && lib.Songs.All(s => s.Problem is not null || Math.Abs(s.Facts!.Bpm - 124) < 0.2), $"{lib.Songs.Count} songs, {scanned} scanned in {watch.Elapsed.TotalSeconds:0.0} s: {string.Join(", ", lib.Songs.Select(s => s.Problem ?? $"{s.Facts!.Bpm:0.0}"))}");
            var fix = lib.Songs.First(s => s.Facts is not null);
            var facts = fix.Facts!.Copy(); facts.SetBeat(62, 0.5); lib.SetFacts(fix, facts);
            lib.Close();
            var again = new Library(data, null); scanned = 0; again.Scanned += _ => scanned++;
            await again.OpenAsync();
            check("the next time everything is known already, a corrected speed too", scanned == 0 && again.Songs.Count == 6 && Math.Abs(again.Find(fix.Id)!.Facts!.Bpm - 62) < 0.01 && again.Find(fix.Id)!.Facts!.ByHand, $"{scanned}, {again.Find(fix.Id)?.Facts?.Bpm:0.0}");
            File.Delete(plain);
            await again.RefreshAsync();
            check("a song that was deleted leaves the list", again.Songs.Count == 5, $"{again.Songs.Count}");
            again.RemoveFolder(dir);
            check("a folder can be taken off, and its files stay", again.Songs.Count == 0 && File.Exists(mp3), "");
            again.Close();
            Directory.Delete(data, true);
        }
        finally { Directory.Delete(dir, true); }
    }

    static DjSong Paper(string title, string artist, double bpm, int key, bool minor, double energy, double voice = 0.5) => new() { Id = title, Title = title, Artist = artist, Path = title + ".wav", Facts = new SongFacts { Version = 1, Duration = 200, End = 200, Bpm = bpm, BeatClarity = bpm > 0 ? 1 : 0, Key = key, Minor = minor, KeyClarity = 1, Energy = energy, Brightness = energy, Voice = [new Span(20, 20 + 160 * voice)] } };

    public static void Pick(Action<string, bool, string> check)
    {
        var r = new Random(11);
        var songs = Enumerable.Range(0, 60).Select(i => { double e = r.NextDouble(); return Paper("Song " + i, "Artist " + i % 12, i % 15 == 14 ? 0 : 70 + 100 * (0.6 * e + 0.4 * r.NextDouble()), r.Next(12), r.Next(2) == 0, e, r.NextDouble()); }).ToList();
        List<QueueItem> Queue(IEnumerable<DjSong> s) => [.. s.Select(x => new QueueItem(x))];
        // A whole set: always the first of the order.
        List<DjSong> Set(PickWish w, int n, List<QueueItem>? from = null)
        {
            var q = from ?? Queue(songs); var done = new List<DjSong>(); DjSong? now = null;
            while (done.Count < n && q.Count > 0) { q = Picker.Order(now, q, w with { Played = done.Count }); now = q[0].Song; done.Add(now); q.RemoveAt(0); }
            return done;
        }
        var plain = Set(new PickWish(Adventure: 0), 40);
        double Off(IList<DjSong> l) => l.Zip(l.Skip(1)).Count(p => p.First.Facts!.HasBeat && p.Second.Facts!.HasBeat && Math.Abs(Tempo.Ratio(p.First.Facts!.Bpm, p.Second.Facts!.Bpm, out _) - 1) <= 0.06) / (l.Count - 1.0);
        double Fit(IList<DjSong> l) => l.Zip(l.Skip(1)).Average(p => Keys.Match(p.First.Facts!, p.Second.Facts!));
        check("songs that follow each other fit much better than by chance", Off(plain) > 0.75 && Fit(plain) > 0.7 && Off(songs) < 0.45, $"speed {Off(plain):0.00} instead of {Off(songs):0.00}, key {Fit(plain):0.00} instead of {Fit(songs):0.00}");
        check("never the same artist twice in a row", plain.Zip(plain.Skip(1)).All(p => p.First.Artist != p.Second.Artist), "");
        double Mean(IEnumerable<DjSong> l) => l.Average(s => s.Facts!.Energy);
        var moods = Enum.GetValues<Mood>().Select(m => (m, Set(new PickWish(Mood: m), 12))).ToDictionary(x => x.m, x => x.Item2);
        check("moods sound different", Mean(moods[Mood.Workout]) > Mean(moods[Mood.Party]) && Mean(moods[Mood.Party]) > Mean(moods[Mood.Chill]) + 0.2 && Mean(moods[Mood.Focus]) < 0.5, string.Join(", ", moods.Select(m => $"{m.Key.Name()} {Mean(m.Value):0.00} at {m.Value.Where(s => s.Facts!.HasBeat).Average(s => s.Facts!.Bpm):0}")));
        var some = songs.Take(24).ToList();
        var up = Set(new PickWish(Plan: EnergyPlan.BuildUp), 24, Queue(some)); var down = Set(new PickWish(Plan: EnergyPlan.CoolDown), 24, Queue(some)); var wave = Set(new PickWish(Plan: EnergyPlan.Wave), 24);
        check("a set builds up or cools down", Mean(up.Take(8)) + 0.1 < Mean(up.Skip(8).Take(8)) && Mean(down.Take(8)) > Mean(down.Skip(8).Take(8)) + 0.1, $"{Mean(up.Take(8)):0.00} {Mean(up.Skip(8).Take(8)):0.00} {Mean(up.Skip(16)):0.00}; {Mean(down.Take(8)):0.00} {Mean(down.Skip(8).Take(8)):0.00} {Mean(down.Skip(16)):0.00}");
        check("a wave goes up and down", Enumerable.Range(0, 3).All(i => Mean(wave.Skip(i * 6 + 1).Take(2)) > Mean(wave.Skip(i * 6 + 4).Take(2)) + 0.1), string.Join(" ", wave.Select(s => $"{s.Facts!.Energy:0.0}")));
        var now = songs[3];
        double E(double nudge) => Picker.Order(now, Queue(songs), new PickWish(Nudge: nudge)).Take(5).Average(q => q.Song.Facts!.Energy);
        check("more energy and less energy", E(0.5) > E(0) + 0.08 && E(-0.5) < E(0) - 0.05, $"{E(-0.5):0.00} {E(0):0.00} {E(0.5):0.00}");
        var q2 = Queue(songs); q2[2].Locked = true; q2[7].Locked = true; var two = q2[2].Song; var seven = q2[7].Song;
        var o = Picker.Order(now, q2, new PickWish());
        check("locked songs keep their places", o[2].Song == two && o[7].Song == seven && o.Count == songs.Count && o.Select(x => x.Song).Distinct().Count() == songs.Count, "");
        var keep = Picker.Order(now, Queue(songs), new PickWish(PickMode.Keep));
        check("Keep My Order keeps the order", keep.Select(x => x.Song).SequenceEqual(songs), "");
        check("each of the next five has a reason", o.Take(5).All(x => x.Reason.Length is > 5 and < 60), string.Join("; ", o.Take(5).Select(x => x.Reason)));
        var recent = new List<string>(); DjSong? last = null; int twice = 0;
        for (int i = 0; i < 90; i++) { var s = Picker.More(last, songs, [], recent, new PickWish(PickMode.Endless, Played: i), 1)[0]; if (recent.TakeLast(20).Contains(s.Id) || last?.Artist == s.Artist) twice++; recent.Add(s.Id); last = s; }
        check("Endless goes on for 90 songs without repeating soon", twice == 0, $"{twice}, {recent.Distinct().Count()} different ones");
        var fresh = new DjSong { Id = "new", Title = "new", Artist = "new", Path = "x" };
        check("a song that is not scanned yet comes later, not never", Picker.Order(now, [new QueueItem(fresh), .. Queue(songs.Take(3))], new PickWish()) is var n2 && n2[0].Song != fresh && n2.Any(x => x.Song == fresh) && Picker.Order(null, [new QueueItem(fresh)], new PickWish())[0].Song == fresh, "");
        var watch = Stopwatch.StartNew();
        var many = Enumerable.Range(0, 5000).Select(i => Paper("M" + i, "A" + i % 300, 80 + i % 90, i % 12, i % 2 == 0, i % 100 / 100.0)).ToList();
        Picker.Order(now, Queue(many.Take(400)), new PickWish()); double t1 = watch.Elapsed.TotalMilliseconds; watch.Restart();
        Picker.More(now, many, [], [], new PickWish(PickMode.Endless), 5);
        check("quick with many songs", t1 < 250 && watch.ElapsedMilliseconds < 250, $"400 in the queue: {t1:0} ms, 5000 in the library: {watch.ElapsedMilliseconds} ms");
    }

    // ---- whole sets ----

    sealed class Rig : IDisposable
    {
        public readonly string Dir, Data;
        public readonly Library Library; public readonly DjPlayer Dj; public readonly Pump Out = new(); public readonly DjSettings Settings = new();
        public readonly List<string> Notes = [], Songs = []; public readonly List<MixPlan> Plans = [];
        public double Fastest;
        public Rig(string name)
        {
            (Dir, Data) = (Temp(name), Temp(name + "-data"));
            Library = new Library(Data, null);
            Dj = new DjPlayer(Library, Settings, Out, Data, false);
            Dj.Note += Notes.Add;
            Dj.MixStarted += Plans.Add;
            Dj.CurrentChanged += () => Songs.Add(Dj.Current?.Song.Title ?? "-");
        }
        public void File(string title, string artist, Pcm p) => WaveFileWriter.CreateWaveFile(System.IO.Path.Combine(Dir, $"{artist} - {title}.wav"), new RawSourceWaveStream(new MemoryStream(System.Runtime.InteropServices.MemoryMarshal.AsBytes(p.Data.AsSpan(0, p.Frames * 2)).ToArray()), new WaveFormat(Pcm.Rate, 16, 2)));
        public async Task Scan() { await Library.AddFolderAsync(Dir); var w = Stopwatch.StartNew(); while (Library.Waiting > 0 && w.Elapsed.TotalSeconds < 40) await Task.Delay(15); }
        public DjSong Song(string title) => Library.Songs.First(s => s.Title == title);
        /// <summary>Plays on. While a song is being read, time runs as it does in a room, so that reading has to be quick enough.</summary>
        public async Task Play(double seconds, Func<bool>? until = null)
        {
            var real = new Stopwatch();
            for (double t = 0; t < seconds && until?.Invoke() != true; t += 0.05)
            {
                bool wait = Dj.Loading;
                if (wait) real.Restart();
                Out.Play(0.05);
                Dj.Tick();
                if (Dj.Audible is var m) Fastest = Math.Max(Fastest, Math.Max(Math.Abs(m.RateA - 1), Math.Abs(m.RateB - 1)));
                if (wait) while (real.Elapsed.TotalSeconds < 0.05 && Dj.Loading) await Task.Delay(1);
                else if ((int)(t * 20) % 40 == 0) await Dispatcher.Yield(DispatcherPriority.Background);
            }
        }
        public void Dispose() { Dj.Dispose(); Library.Close(); try { Directory.Delete(Dir, true); Directory.Delete(Data, true); } catch (IOException) { } }
    }

    public static async Task SetAsync(Action<string, bool, string> check)
    {
        using var rig = new Rig("set");
        var dj = rig.Dj;
        Parallel.ForEach(MadeSong.Mixed.Take(9), new ParallelOptions { MaxDegreeOfParallelism = 4 }, s => rig.File(s.Title, s.Artist, s.Make()));
        await rig.Scan();
        check("nine songs are ready", rig.Library.Songs.Count == 9 && rig.Library.Waiting == 0, $"{rig.Library.Songs.Count}");
        dj.Add(rig.Library.Songs.Take(6));
        check("the next five have reasons", dj.Queue.Take(5).All(q => q.Reason.Length > 3), string.Join("; ", dj.Queue.Select(q => q.Reason)));
        string first = dj.Queue[0].Song.Title;
        dj.Play();
        await rig.Play(3, () => dj.Current is not null && dj.NextUp is not null);
        check("it plays, and the next song is ready at once", dj.Current?.Song.Title == first && dj.NextUp?.Song == dj.Queue[0].Song && dj.Mixer.Armed is not null, $"{dj.Position:0.0}");
        await rig.Play(8);
        string next = dj.Queue[0].Song.Title;
        dj.ChangeNext();
        string other = dj.Queue[0].Song.Title;
        await rig.Play(2, () => dj.NextUp is not null);
        check("Change Next Song brings another one", other != next && dj.NextUp?.Song.Title == other && dj.Mixer.Armed?.To.Song.Title == other, $"{next} -> {other}");
        dj.UndoPick();
        await rig.Play(2, () => dj.NextUp?.Song.Title == next);
        check("Undo Pick brings the first one back", dj.Queue[0].Song.Title == next && dj.NextUp?.Song.Title == next, "");
        double before = dj.Position;
        dj.MixNow();
        double wait = (dj.Mixer.Armed!.StartA - before);
        await rig.Play(14, () => dj.Mixing);
        check("Mix Now changes at the next good moment", dj.Mixing && wait is > 0 and < 10, $"after {wait:0.0} s, {rig.Plans.LastOrDefault()?.Kind.Name()} on beat {rig.Plans.Last().From.Facts.BeatAt(rig.Plans.Last().StartA):0.00}");
        await rig.Play(0.6);
        dj.Skip();
        await rig.Play(0.6);
        check("Skip during a change ends it at once", !dj.Mixing && dj.Current?.Song.Title == next, $"{dj.Current?.Song.Title}");
        for (int i = 0; i < 3; i++) { dj.Skip(); await rig.Play(0.3); await rig.Play(3, () => dj.NextUp is not null && !dj.Mixing); }
        check("three quick skips arrive three songs later", rig.Songs.Distinct().Count() == 5, string.Join(", ", rig.Songs));
        await rig.Play(3);
        var there = dj.Current!; double at = dj.Position;
        dj.Pause(); await rig.Play(1); double paused = dj.Position; dj.Play(); await rig.Play(1);
        check("pause and play go on where it was", paused - at < 0.1 && dj.Position - paused is > 0.7 and < 1.1 && dj.Current == there, $"{at:0.00} {paused:0.00} {dj.Position:0.00}");
        rig.Settings.Mode = PickMode.Endless; dj.SettingsChanged();
        check("Endless fills the queue", dj.Queue.Count == 5 && dj.Queue.Any(q => q.Added), $"{dj.Queue.Count}");
        await rig.Play(2, () => dj.NextUp is not null);
        double was = dj.Position;
        dj.Preview();
        check("a preview pauses the set", dj.Previewing && dj.Mixer.Paused, "");
        await rig.Play(60, () => !dj.Previewing);
        check("after the preview the set goes on where it was", !dj.Previewing && !dj.Mixer.Paused && Math.Abs(dj.Position - was) < 0.2, $"{was:0.0} {dj.Position:0.0}");
        // A set, saved and loaded
        string name = dj.SaveSet("Friday: night?");
        var order = dj.Queue.Select(q => q.Song.Title).ToList();
        dj.Clear();
        rig.Settings.Mode = PickMode.Smart;
        bool loaded = dj.LoadSet(name);
        check("a set can be saved and loaded again", loaded && dj.Queue.Select(q => q.Song.Title).SequenceEqual(order) && rig.Settings.Mode == PickMode.Endless && dj.SavedSets().SequenceEqual([name]), $"{name}: {string.Join(", ", dj.Queue.Select(q => q.Song.Title))}");
        // The user corrects the speed of the song that plays
        await rig.Play(1, () => dj.NextUp is not null);
        var facts = dj.Current!.Facts.Copy(); facts.SetBeat(facts.Bpm / 2, facts.TimeOf(0)); rig.Library.SetFacts(dj.Current.Song, facts);
        check("a corrected speed is used at once", dj.Current.Facts.ByHand && dj.Mixer.Armed is { } a && Math.Abs(a.BeatA - 60 / facts.Bpm) < 0.02, $"{dj.Current.Facts.Bpm:0.0}");
        // Taking over by hand and giving it back
        await rig.Play(1);
        dj.Mixer.SetCross(dj.CurrentDeck == 0 ? 1 : 0);
        string hand = dj.Queue[0].Song.Title;
        await rig.Play(3);
        bool over = dj.Current?.Song.Title == hand && dj.Mixer.Manual;
        dj.AiOn(); await rig.Play(3, () => dj.NextUp is not null);
        check("the crossfader can be moved by hand, and AI On takes over again", over && !dj.Mixer.Manual && dj.Mixer.Armed is not null, $"{dj.Current?.Song.Title}");
        check("the history has every song", dj.History.Count == rig.Songs.Count && dj.History[^1].How == "By hand", $"{dj.History.Count} {rig.Songs.Count}");
        check("no silence except the pause, no peak, no wrong speed", rig.Out.Silence < 1.1 && rig.Out.Peak < 0.97 && rig.Fastest <= 0.0601 && rig.Notes.Count == 0, $"{rig.Out.Silence:0.00} s, {rig.Out.Peak:0.00}, {rig.Fastest:0.000}, {string.Join(" | ", rig.Notes)}");
        dj.Stop();
        check("Stop ends it", dj.Current is null && !dj.Playing, "");
        // The queue is still there next time
        var again = new DjPlayer(rig.Library, new DjSettings { Mode = PickMode.Keep }, new Pump(), rig.Data, false);
        again.Restore();
        check("the queue is kept for next time", again.Queue.Count > 0 && again.History.Count == dj.History.Count, $"{again.Queue.Count}, {again.History.Count}");
        again.Dispose();
    }

    static Pcm Rain(int seconds)
    {
        var r = new Random(8); var d = new short[seconds * Pcm.Rate * 2]; double a = 0;
        for (int i = 0; i < d.Length; i++) { a += (r.NextDouble() * 2 - 1 - a) * 0.4; d[i] = (short)(a * 9000); }
        return new Pcm(d, d.Length / 2);
    }

    /// <summary>Songs that are hard for a DJ.</summary>
    public static async Task HardAsync(Action<string, bool, string> check)
    {
        using var rig = new Rig("hard");
        var dj = rig.Dj;
        var red = Named("Red Antenna").Make(); var slow = Named("Slow Lantern").Make();
        Pcm Cut(Pcm p, double from, double seconds) => new(p.Data.AsSpan((int)(from * Pcm.Rate) * 2, (int)(seconds * Pcm.Rate) * 2).ToArray(), (int)(seconds * Pcm.Rate));
        rig.File("Fast", "A", red); rig.File("Slow", "B", slow);
        rig.File("Two Seconds", "C", Cut(red, 40, 2)); rig.File("Five Seconds", "D", Cut(slow, 50, 5)); rig.File("Twelve Seconds", "E", Cut(red, 30, 12));
        rig.File("Rain", "F", Rain(40)); rig.File("Quarter Second", "G", Cut(red, 30, 0.7));
        File.WriteAllBytes(Path.Combine(rig.Dir, "H - Broken.mp3"), [.. Enumerable.Range(0, 9000).Select(i => (byte)(i * 7))]);
        File.WriteAllText(Path.Combine(rig.Dir, "I - Text.wav"), "This is not music.");
        await rig.Scan();
        check("damaged files get a problem, the others are scanned", rig.Library.Songs.Count(s => s.Problem is not null) == 2, string.Join("; ", rig.Library.Songs.Where(s => s.Problem is not null).Select(s => s.Title + ": " + s.Problem)));
        rig.Settings.Mode = PickMode.Keep; dj.SettingsChanged();
        // One of them breaks after its scan
        foreach (var s in rig.Library.Songs) s.Problem = null;
        dj.Add(new[] { "Fast", "Two Seconds", "Slow", "Broken", "Rain", "Five Seconds", "Text", "Twelve Seconds", "Quarter Second", "Fast" }.Distinct().Select(rig.Song));
        dj.Play();
        await rig.Play(600, () => rig.Songs.Count > 1 && rig.Songs[^1] == "-");
        check("very fast, very slow, very short, without a beat and broken: all in turn", rig.Songs.SequenceEqual(["Fast", "Two Seconds", "Slow", "Rain", "Five Seconds", "Twelve Seconds", "Quarter Second", "-"]), string.Join(", ", rig.Songs));
        Console.WriteLine("       " + string.Join("; ", rig.Plans.Select(p => $"{p.From.Song.Title} to {p.To.Song.Title}: {p.Kind.Name()}, {p.Beats:0} beats at {p.StartA:0.0} of {p.From.End:0.0}")));
        check("no gap between them", rig.Out.Silence < 0.25 && rig.Out.Peak < 0.97 && rig.Fastest <= 0.0601, $"{rig.Out.Silence:0.00} s, {rig.Out.Peak:0.00}");
        check("the user is told about broken songs", rig.Notes.Count(n => n.Contains("left out")) == 2, string.Join(" | ", rig.Notes));
        // Skipping as fast as the finger allows, at any moment
        rig.Settings.Mode = PickMode.Endless; dj.SettingsChanged(); rig.Notes.Clear();
        dj.Play();
        rig.Out.Silence = 0;
        var log = new List<string>(); var random = new Random(3); int songs = rig.Songs.Count;
        for (int i = 0; i < 70; i++)
        {
            await rig.Play(random.NextDouble() * 1.2);
            int what = random.Next(9);
            log.Add($"{i}: {what} at {rig.Out.Heard / (double)Pcm.Rate:0.0}, {dj.Current?.Song.Title} {dj.Position:0.0}, next {dj.NextUp?.Song.Title}, loading {dj.Loading}, mixing {dj.Mixing} {dj.Mixer.Mixing}, manual {dj.Mixer.Manual}, armed {dj.Mixer.Armed?.Kind}, paused {dj.Mixer.Paused}, cross {dj.Audible.Cross:0.00}, silent {rig.Out.Silence:0.0}");
            switch (what) { case 0: dj.MixNow(); break; case 1: dj.ChangeNext(); break; case 2: dj.UndoPick(); break; case 3: dj.PlayPause(); await rig.Play(0.1); if (!dj.Playing) dj.Play(); break; case 4: dj.MoreEnergy(); break; case 5: dj.Seek(random.NextDouble() * 30); break; case 6: dj.Mixer.SetCross(random.NextDouble()); await rig.Play(0.4); dj.AiOn(); break; default: dj.Skip(); break; }
        }
        await rig.Play(20);
        if (rig.Out.Silence > 0.6) foreach (string l in log.SkipWhile(l => l.EndsWith("silent 0.0")).Take(12)) Console.WriteLine("       " + l);
        check("pressing everything wildly never stops the music", dj.Playing && dj.Current is not null && rig.Songs.Count > songs + 12 && rig.Out.Silence < 0.6, $"{rig.Songs.Count - songs} songs, longest silence {rig.Out.Silence:0.00} s, {rig.Notes.Distinct().Count()} notes");
    }

    public static async Task HourAsync(Action<string, bool, string> check, int seed)
    {
        using var rig = new Rig("hour" + seed);
        var all = MadeSong.Mixed; string[] names = ["Ann", "Ben", "Cleo", "Dan"];
        Parallel.ForEach(all, new ParallelOptions { MaxDegreeOfParallelism = 4 }, s => rig.File(s.Title, s.Artist, s.Make()));
        await rig.Scan();
        rig.Settings.Mode = PickMode.Endless; rig.Settings.Plan = EnergyPlan.Wave; rig.Settings.Adventure = seed == 1 ? 0.4 : 0.9; rig.Settings.Highlights = seed == 2; rig.Dj.SettingsChanged();
        rig.Dj.Play();
        var watch = Stopwatch.StartNew();
        // Only what is counted later; the songs themselves should be forgotten.
        var kinds = new List<TransitionKind>(); double both = 0;
        rig.Dj.MixStarted += p => { kinds.Add(p.Kind); both += p.Clash(); rig.Plans.Clear(); };
        await rig.Play(3600);
        long bytes = GC.GetTotalMemory(true) >> 20;
        double usual = rig.Out.Loud.Order().ElementAt(rig.Out.Loud.Count / 2);
        check("an hour without a gap", rig.Out.Heard > 3595L * Pcm.Rate && rig.Out.Silence < 0.1 && rig.Dj.Playing, $"{rig.Out.Heard / Pcm.Rate} s, longest silence {rig.Out.Silence:0.00} s, {rig.Songs.Count} songs, in {watch.Elapsed.TotalSeconds:0} s");
        check("nothing too loud", rig.Out.Peak < 0.97 && rig.Out.Loud.Max() < usual + 6, $"peak {rig.Out.Peak:0.00}, loudest second {rig.Out.Loud.Max():0.0} dB, usually {usual:0.0} dB");
        check("speeds within 6%", rig.Fastest <= 0.0601, $"{rig.Fastest * 100:0.0}%");
        check("never the same song or artist twice in a row", rig.Songs.Zip(rig.Songs.Skip(1)).All(p => p.First != p.Second), "");
        check("memory does not grow", bytes < 420, $"{bytes} MB");
        Console.WriteLine("       " + string.Join(", ", kinds.GroupBy(k => k).OrderByDescending(g => g.Count()).Select(g => $"{g.Key.Name()} {g.Count()}")) + $"; voices at once {both:0.0} s");
    }
}
