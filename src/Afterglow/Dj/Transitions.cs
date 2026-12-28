using System.Text.Json.Serialization;

namespace Afterglow.Dj;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TransitionKind { Auto, SmoothFade, BeatMatch, BassSwap, FilterSweep, EchoOut, LoopAndBuild, QuickCut }

/// <summary>One change from a song to the next, worked out in advance. Its times are places in the songs; it runs in beats.</summary>
public sealed record MixPlan(LoadedSong From, LoadedSong To, TransitionKind Kind)
{
    /// <summary>Where in the first song it begins, and where the second one comes in, in seconds.</summary>
    public double StartA { get; init; }
    public double StartB { get; init; }
    public double Beats { get; init; }
    /// <summary>The moment the new song takes over: its lyrics are shown from here on.</summary>
    public double Main { get; init; }
    /// <summary>The second song waits this many beats.</summary>
    public double DelayB { get; init; }
    /// <summary>Both run on the same beat.</summary>
    public bool Synced { get; init; }
    /// <summary>The speed of the second song for each speed of the first.</summary>
    public double Ratio { get; init; } = 1;
    /// <summary>Beats of the first song for one of the second.</summary>
    public double Fold { get; init; } = 1;
    /// <summary>Seconds for one beat of the first song at its own speed.</summary>
    public double BeatA { get; init; } = 0.5;
    public double EchoBeats { get; init; } = 0.75;
    public double LoopBeats { get; init; }
    /// <summary>The first song comes towards the second one before the change, so that neither has to change much.</summary>
    public double RateA { get; init; } = 1;
    public double RampFrom { get; init; }
    /// <summary>Both would sing at the same time, so the voices are kept apart with the middle control.</summary>
    public bool VoicesApart { get; init; }
    /// <summary>The user did not want to hear the rest of the song.</summary>
    public bool Jump { get; init; }
    /// <summary>The user is mixing.</summary>
    [JsonIgnore] public bool ByUser => Beats >= 10000;

    /// <summary>Seconds that are heard while it runs.</summary>
    public double Seconds => Beats * BeatA / RateA;

    public double LoopAt(double beats)
    {
        double part = beats / Math.Max(1, DelayB);
        return Math.Max(0.25, LoopBeats / (part < 0.5 ? 1 : part < 0.75 ? 2 : part < 0.875 ? 4 : 8));
    }

    static double S(double x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }

    /// <summary>Where the controls are at a beat.</summary>
    /// <param name="cross">0 is the first song alone, 1 the second.</param>
    public void At(double beat, out double cross, out Knobs a, out Knobs b)
    {
        (a, b) = (Knobs.Open, Knobs.Open);
        double all = Math.Max(0.1, Beats), t = beat / all;
        // The bass changes hands at the main moment, so there is never more than one.
        double hand = S((beat - Main) / (Kind == TransitionKind.BassSwap ? 0.25 : 1) + 0.5);
        switch (Kind)
        {
            case TransitionKind.QuickCut:
                cross = Math.Clamp(beat / 0.04, 0, 1);
                return;
            case TransitionKind.EchoOut:
                cross = Math.Clamp((beat - Main) / 0.04, 0, 1);
                a.Echo = beat < Main ? S((beat - Main + 1.5) / 0.7) : 0;
                a.Filter = 0.42 * S((beat - Main + 3) / 3);
                return;
            case TransitionKind.LoopAndBuild:
                double up = Math.Clamp(beat / Math.Max(1, DelayB), 0, 1);
                cross = Math.Clamp((beat - Main) / 0.04, 0, 1);
                a.Filter = 0.6 * up * up;
                a.Low = 1 - S((up - 0.45) / 0.3);
                a.Echo = beat < Main ? 0.55 * S((beat - Main + 1) / 0.6) : 0;
                return;
            case TransitionKind.BassSwap:
                cross = 0.5 * S(t / 0.375) + 0.5 * S((t - 0.625) / 0.375);
                break;
            case TransitionKind.FilterSweep:
                cross = S(t);
                a.Filter = 0.8 * S(t / 0.95);
                b.Filter = -0.8 * (1 - S(beat / Math.Max(1, Main)));
                break;
            default:
                cross = S(t);
                break;
        }
        (a.Low, b.Low) = (1 - hand, hand);
        if (!VoicesApart) return;
        double voice = S((beat - Main) / Math.Min(1, all / 8) + 0.5);
        (a.Mid, b.Mid) = (1 - 0.92 * voice, 0.08 + 0.92 * voice);
    }

    /// <summary>What is heard of both voices at a beat, 0..1 each: the middle control and the faders together.</summary>
    internal (double A, double B) Voices(double beat)
    {
        At(beat, out double x, out var a, out var b);
        return (Math.Cos(x * Math.PI / 2) * a.Mid * a.Volume, beat < DelayB ? 0 : Math.Sin(x * Math.PI / 2) * b.Mid * b.Volume);
    }

    /// <summary>Seconds in which two people can be heard singing at once.</summary>
    public double Clash()
    {
        var (fa, fb) = (From.Facts, To.Facts);
        double step = 0.25, sum = 0, beatB = Synced ? fb.Beat : BeatA * RateB / RateA;
        for (double x = 0; x < Beats; x += step)
        {
            double ta = LoopBeats > 0 && x < DelayB ? StartA + x % LoopBeats * BeatA : StartA + x * BeatA, tb = StartB + (x - DelayB) / (Synced ? Fold : 1) * beatB;
            if (fa.Sung(ta, ta + step * BeatA) <= 0 || x < DelayB || fb.Sung(tb, tb + step * beatB) <= 0) continue;
            var (va, vb) = Voices(x);
            // Anything 12 dB below the other is in the background.
            if (Math.Min(va, vb) > 0.25 * Math.Max(va, vb)) sum += step * BeatA;
        }
        return sum;
    }

    public double RateB => Synced ? Math.Clamp(Ratio * RateA, 1 - Tempo.Most, 1 + Tempo.Most) : 1;

    // ---- without a plan ----

    /// <summary>The first song has ended already, so the next one simply starts.</summary>
    public static MixPlan Straight(LoadedSong a, LoadedSong b, double at) => new(a, b, TransitionKind.QuickCut) { StartA = at, StartB = Entry(b), Beats = 1, BeatA = 0.3 };

    /// <summary>For the user's own hands: on the same beat if they fit.</summary>
    public static MixPlan ByHand(LoadedSong a, LoadedSong b, double rateA)
    {
        double r = Tempo.Ratio(a.Facts.Bpm, b.Facts.Bpm, out double fold);
        bool fits = a.Facts.HasBeat && b.Facts.HasBeat && Math.Abs(r * rateA - 1) <= Tempo.Most;
        return new(a, b, TransitionKind.BeatMatch) { Synced = fits, Ratio = fits ? r : 1, Fold = fold, BeatA = a.Facts.HasBeat ? a.Facts.Beat : 0.5, StartB = fits ? Planner.FirstBar(b.Facts) : Entry(b), RateA = rateA };
    }

    static double Entry(LoadedSong b) => b.Facts.Start;
}

/// <summary>What the user likes.</summary>
/// <param name="Beats">4, 8, 16 or 32.</param>
/// <param name="Adventure">0 careful .. 1 daring.</param>
/// <param name="Highlights">Only the best part of each song.</param>
/// <param name="Last">The change before this one, so that not all are alike.</param>
public sealed record MixWish(TransitionKind Kind = TransitionKind.Auto, int Beats = 16, double Adventure = 0.4, bool Highlights = false, TransitionKind Last = TransitionKind.Auto);

/// <summary>Decides how one song becomes the next.</summary>
public static class Planner
{
    /// <summary>How long a song plays when only highlights are wanted.</summary>
    const double HighlightSeconds = 55;

    public static string Name(this TransitionKind k) => k switch
    {
        TransitionKind.SmoothFade => "Smooth Fade", TransitionKind.BeatMatch => "Beat Match", TransitionKind.BassSwap => "Bass Swap", TransitionKind.FilterSweep => "Filter Sweep",
        TransitionKind.EchoOut => "Echo Out", TransitionKind.LoopAndBuild => "Loop and Build", TransitionKind.QuickCut => "Quick Cut", _ => "Auto",
    };

    /// <summary>The first bar that is heard whole.</summary>
    public static double FirstBar(SongFacts f)
    {
        if (!f.HasBeat) return f.Start;
        double beat = Math.Ceiling((f.BeatAt(f.Start) - 0.3) / 4) * 4;
        return f.TimeOf(beat);
    }

    static bool Beaty(SongFacts f) => f.HasBeat && f.BeatClarity >= 0.3;

    /// <summary>Whether two songs can run on one beat, and how.</summary>
    /// <param name="ramp">There is time for the first song to come towards the second one.</param>
    static bool Fits(SongFacts a, SongFacts b, double rate, bool ramp, out double ratio, out double fold, out double rateA)
    {
        rateA = rate;
        ratio = Tempo.Ratio(a.Bpm, b.Bpm, out fold);
        if (!Beaty(a) || !Beaty(b)) return false;
        const double most = Tempo.Most - 0.003;                          // a little is left for keeping them together
        if (Math.Abs(ratio * rate - 1) <= most) return true;
        if (!ramp) return false;
        double half = 1 / Math.Sqrt(ratio);
        rateA = half;
        return Math.Abs(half - 1) <= most && Math.Abs(ratio * half - 1) <= most;
    }

    /// <param name="now">Where the first song is.</param>
    /// <param name="rate">How fast it plays.</param>
    /// <param name="entered">Where it came in, for highlights.</param>
    /// <param name="soon">The user wants the change now: at the next good moment.</param>
    public static MixPlan Plan(LoadedSong a, LoadedSong b, double now, double rate, MixWish wish, bool soon = false, double entered = 0)
    {
        var (fa, fb) = (a.Facts, b.Facts);
        double end = a.End;
        if (wish.Highlights && !soon) end = Math.Min(end, Math.Max(entered + HighlightSeconds, now + 14));
        double left = end - now;
        if (left < 0.4) return MixPlan.Straight(a, b, Math.Max(now, end));

        // By then it is back at its own speed, or at least closer to it.
        double later = soon ? 0 : Math.Max(0, left - 20) * 0.0025, then = rate > 1 ? Math.Max(1, rate - later) : Math.Min(1, rate + later);
        bool fits = Fits(fa, fb, then, !soon && left > 24 && then == 1, out double ratio, out double fold, out double rateA);
        double beatA = Beaty(fa) ? fa.BeatNear(Math.Max(now, end - 20)) : 0.5, beatB = Beaty(fb) ? fb.Beat : 0.5;

        // Neither song may be mostly transition.
        int beats = Math.Clamp(wish.Beats, 4, 32);
        double room = Math.Min(left * (soon ? 0.9 : 0.6), (fb.End - fb.Start) * 0.35);
        while (beats > 4 && beats * beatA > room) beats /= 2;

        var kinds = new List<(TransitionKind Kind, double Like)>();
        double keys = Keys.Match(fa, fb), dare = wish.Adventure;
        bool Free(TransitionKind k) => wish.Kind == TransitionKind.Auto || wish.Kind == k;
        if (fits)
        {
            double clashing = (1 - keys) * Math.Min(1, beats / 16.0);
            foreach (var (k, like) in new[]
            {
                (TransitionKind.BassSwap, 0.95 - 0.9 * clashing), (TransitionKind.BeatMatch, 0.85 - 0.9 * clashing), (TransitionKind.FilterSweep, 0.62 + 0.25 * dare - 0.4 * clashing),
                (TransitionKind.LoopAndBuild, 0.28 + 0.62 * dare + (fb.Energy > fa.Energy + 0.04 ? 0.15 : 0)), (TransitionKind.QuickCut, 0.22 + 0.55 * dare), (TransitionKind.EchoOut, 0.42 + 0.2 * dare), (TransitionKind.SmoothFade, 0.15),
            }) if (Free(k)) kinds.Add((k, like));
        }
        else
        {
            // Songs that don't fit together are not laid over each other for long.
            bool cut = Beaty(fa) && Beaty(fb);
            if (Beaty(fa) && wish.Kind != TransitionKind.SmoothFade) kinds.Add((TransitionKind.EchoOut, 0.8));
            if (wish.Kind != TransitionKind.EchoOut || !Beaty(fa)) kinds.Add((TransitionKind.SmoothFade, Beaty(fa) ? 0.42 : 0.8));
            if (cut && wish.Kind == TransitionKind.Auto && dare > 0.6) kinds.Add((TransitionKind.QuickCut, 0.35 + 0.5 * dare));
        }

        MixPlan? best = null; double top = double.MinValue;
        foreach (var (kind, like) in kinds)
        {
            // Shorter when two voices would get in each other's way
            // Two beats that don't fit are not laid over each other for long.
            int from = kind is TransitionKind.QuickCut or TransitionKind.EchoOut ? 4 : !fits && Beaty(fa) && Beaty(fb) ? Math.Min(8, beats) : beats;
            for (int n = from, tries = 0; n >= 4 && tries < 3; n /= 2, tries++)
            {
                foreach (double at in Starts(kind, n))
                {
                    var p = Make(kind, n, at);
                    double value = like + Judge(p) - 0.10 * tries + 0.14 * Chance(a.Song.Id + b.Song.Id + kind) - (wish.Kind == TransitionKind.Auto && kind == wish.Last ? 0.28 : 0);
                    if (value > top) (top, best) = (value, p);
                }
                if (kind is TransitionKind.QuickCut or TransitionKind.EchoOut) break;
            }
        }
        if (best is null) return MixPlan.Straight(a, b, end);
        // If they still sing together, the voices are kept apart.
        return best.Clash() > 0.4 ? best with { VoicesApart = true } : best;

        // The places where it may begin: with a phrase of the first song, as late as it still fits
        IEnumerable<double> Starts(TransitionKind kind, int n)
        {
            double length = Length(kind, n) * beatA, first = now + (soon ? 0.12 : Math.Min(1.2, left * 0.2)), last = end - (kind is TransitionKind.QuickCut ? 0 : kind == TransitionKind.EchoOut ? 4 * beatA : length);
            if (soon) last = Math.Min(last, now + Math.Max(9, 16 * beatA));
            if (!Beaty(fa) || last < first) { yield return Math.Max(now + 0.05, soon ? Math.Min(first, last) : last); yield break; }
            int step = soon ? 4 : 16, many = 0;
            for (double k = Math.Floor(fa.BeatAt(last + 0.02) / step) * step; fa.TimeOf(k) >= first && many < (soon ? 12 : 7); k -= step, many++) yield return fa.TimeOf(k);
            // Too close to the end for a whole phrase: a bar, or else just any beat
            if (many == 0) for (int s = 4; s >= 1 && many == 0; s -= 3) for (double k = Math.Floor(fa.BeatAt(last + 0.02) / s) * s; fa.TimeOf(k) >= first && many < 4; k -= s, many++) yield return fa.TimeOf(k);
            if (many == 0) yield return Math.Max(now + 0.05, last);
        }

        static double Length(TransitionKind kind, int n) => kind switch { TransitionKind.QuickCut => 1, TransitionKind.EchoOut => 8, TransitionKind.LoopAndBuild => n + 2, _ => n };

        MixPlan Make(TransitionKind kind, int n, double at)
        {
            double main = kind switch { TransitionKind.QuickCut => 0, TransitionKind.EchoOut => 4, TransitionKind.LoopAndBuild => n, _ => n / 2.0 };
            double delay = kind is TransitionKind.EchoOut or TransitionKind.LoopAndBuild ? main : 0;
            bool synced = fits && kind != TransitionKind.EchoOut;
            double into = kind is TransitionKind.EchoOut or TransitionKind.SmoothFade && !fits ? fb.Start : FirstBar(fb);
            if (wish.Highlights && fb.Best.Length > 8)
            {
                // The best part begins when the song takes over.
                double lead = (main - delay) / (synced ? fold : 1);
                into = Beaty(fb) ? Math.Max(FirstBar(fb), fb.TimeOf(Math.Round(fb.BeatAt(fb.Best.From) / 4) * 4 - lead)) : Math.Max(fb.Start, fb.Best.From - lead * beatA);
                if (fb.End - into < 12) into = FirstBar(fb);
            }
            double r = synced ? rateA : then;
            return new MixPlan(a, b, kind)
            {
                StartA = at, StartB = into, Beats = Length(kind, n), Main = main, DelayB = delay, Synced = synced, Ratio = synced ? ratio : 1, Fold = synced ? fold : 1, BeatA = beatA,
                LoopBeats = kind == TransitionKind.LoopAndBuild ? n / 4.0 : 0, RateA = synced && rateA != then ? rateA : 1, RampFrom = at - 14,
                EchoBeats = beatA > 0.62 ? 0.5 : 0.75,
            };
        }

        double Judge(MixPlan p)
        {
            double length = p.Beats * beatA, over = p.StartA + (p.Kind == TransitionKind.LoopAndBuild ? 0 : p.Kind == TransitionKind.EchoOut ? p.Main * beatA : length), value = 0;
            // What is cut off of the first song, and how long the user has to wait
            value -= soon ? 0.05 * (p.StartA - now) : 0.022 * Math.Max(0, end - over);
            if (Beaty(fa))
            {
                double k = fa.BeatAt(p.StartA);
                bool On(int n) => Math.Abs(k / n - Math.Round(k / n)) * n < 0.05;
                value += On(32) ? 0.22 : On(16) ? 0.14 : On(8) ? 0.05 : On(4) ? 0 : -0.3;
                if (!soon && p.StartA >= fa.OutroStart - 0.5) value += 0.12;
            }
            // Two voices at once, a line that is cut off, and a word that a loop would repeat
            value -= 0.35 * p.Clash();
            double mainA = p.StartA + p.Main * beatA;
            if (p.Kind != TransitionKind.LoopAndBuild && fa.Voice.Any(v => v.From < mainA - 0.3 && v.To > mainA + 0.6)) value -= 0.22;
            if (p.LoopBeats > 0) value -= 0.10 * fa.Sung(p.StartA, p.StartA + p.LoopBeats * beatA);
            return value;
        }
    }

    /// <summary>0..1, always the same for the same text.</summary>
    internal static double Chance(string text)
    {
        uint h = 2166136261;
        foreach (char c in text) h = (h ^ c) * 16777619;
        h ^= h >> 15; h *= 0x85EBCA6B; h ^= h >> 13;
        return h / (double)uint.MaxValue;
    }
}
