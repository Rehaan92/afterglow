using System.Text.Json.Serialization;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Dj;

/// <summary>How the pictures get from one Spotify song to the next. The sound only ever pauses in between.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))] public enum HopKind { Auto, StarJump, Ripples, Curtain, Turntable, Mosaic, Glide }

public static class Hops
{
    public static readonly HopKind[] Real = [HopKind.StarJump, HopKind.Ripples, HopKind.Curtain, HopKind.Turntable, HopKind.Mosaic, HopKind.Glide];
    public static string Name(this HopKind k) => k switch { HopKind.Auto => "DJ\u2019s choice", HopKind.StarJump => "Star jump", HopKind.Curtain => "Light curtain", _ => k.ToString() };

    /// <summary>Lively ones for lively songs, quiet ones for quiet songs, and never the same twice in a row.</summary>
    public static HopKind Fitting(SpotifyCard? next, HopKind before, Random dice)
    {
        bool lively = next is { Energy: >= 4 } || next is { Energy: 0 } && (next.Vibes & (Vibe.Party | Vibe.Hype)) != 0, calm = !lively && (next is { Energy: 1 or 2 } || next is not null && (next.Vibes & (Vibe.Chill | Vibe.Sad | Vibe.LateNight)) != 0);
        HopKind[] fit = lively ? [HopKind.StarJump, HopKind.Curtain, HopKind.Mosaic] : calm ? [HopKind.Ripples, HopKind.Turntable, HopKind.Glide] : Real;
        fit = [.. fit.Where(k => k != before)];
        return fit[dice.Next(fit.Length)];
    }
}

/// <summary>A change of songs on Spotify, for the pictures.</summary>
/// <param name="At">When it began.</param>
/// <param name="Next">Null while nobody knows what comes.</param>
/// <param name="Landed">When the next song reached its key part, or null until then.</param>
public sealed record Hop(HopKind Kind, double At, Track? Next, Artwork? Art, Artwork? Old, double? Landed)
{
    /// <summary>The pictures take at least this long to come, and this long to go.</summary>
    public const double In = 0.8, Out = 1.1;
    /// <summary>0 to 1 and back to 0.</summary>
    public double Strength(double now)
    {
        double up = Math.Clamp((now - At) / In, 0, 1);
        return Landed is { } l ? Math.Min(up, 1 - Math.Clamp((now - Math.Max(l, At + In)) / Out, 0, 1)) : up;
    }
    public bool Over(double now) => Landed is { } l && now > Math.Max(l, At + In) + Out;
}
