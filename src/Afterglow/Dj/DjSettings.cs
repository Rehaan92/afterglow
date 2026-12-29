namespace Afterglow.Dj;

/// <summary>What the user has chosen for DJ Mode. Saved with the other settings.</summary>
public sealed class DjSettings
{
    public PickMode Mode { get; set; } = PickMode.Smart;
    public Mood Mood { get; set; } = Mood.Surprise;
    public EnergyPlan Plan { get; set; } = EnergyPlan.Steady;
    public TransitionKind Transition { get; set; } = TransitionKind.Auto;
    /// <summary>4, 8, 16 or 32.</summary>
    public int Beats { get; set; } = 16;
    public double Adventure { get; set; } = 0.4;            // 0..1
    public bool Highlights { get; set; }
    public double Volume { get; set; } = 0.85;              // 0..1
    /// <summary>A voice says the next title now and then.</summary>
    public bool Voice { get; set; }
    /// <summary>Requests in words go to Claude, with the user's own key.</summary>
    public bool SmartAi { get; set; }
    /// <summary>For the random DJ on Spotify: names from DjLanguage.All. None means every language.</summary>
    public List<string> Languages { get; set; } = [];
    public SpotifyMix SpotifyMix { get; set; } = SpotifyMix.Both;

    // ---- the DJ for Spotify ----

    /// <summary>The set that was played last.</summary>
    public string SpotifySet { get; set; } = "";
    /// <summary>How long a key part is, in seconds. 0 plays whole songs.</summary>
    public int KeySeconds { get; set; } = 45;
    /// <summary>What the songs should be like. None goes by the time of day.</summary>
    public Vibe SpotifyMood { get; set; }
    public HopKind Hop { get; set; } = HopKind.Auto;

    internal void Clamp()
    {
        SpotifySet ??= "";
        KeySeconds = KeySeconds <= 0 ? 0 : KeySeconds < 38 ? 30 : KeySeconds < 60 ? 45 : 75;
        if (SpotifyMood != Vibe.None && !SpotifyBrain.All.Contains(SpotifyMood)) SpotifyMood = Vibe.None;
        if (!Enum.IsDefined(Hop)) Hop = HopKind.Auto;
        Beats = Beats <= 5 ? 4 : Beats <= 11 ? 8 : Beats <= 23 ? 16 : 32;
        Adventure = Math.Clamp(Adventure, 0, 1);
        Volume = Math.Clamp(Volume, 0, 1);
        Languages = [.. (Languages ?? []).Where(n => DjLanguage.All.Any(l => l.Name == n)).Distinct()];
        if (!Enum.IsDefined(SpotifyMix)) SpotifyMix = SpotifyMix.Both;
        if (!Enum.IsDefined(Mode)) Mode = PickMode.Smart;
        if (!Enum.IsDefined(Mood)) Mood = Mood.Surprise;
        if (!Enum.IsDefined(Plan)) Plan = EnergyPlan.Steady;
        if (!Enum.IsDefined(Transition)) Transition = TransitionKind.Auto;
    }
}
