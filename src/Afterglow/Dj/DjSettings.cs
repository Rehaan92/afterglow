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

    internal void Clamp()
    {
        Beats = Beats <= 5 ? 4 : Beats <= 11 ? 8 : Beats <= 23 ? 16 : 32;
        Adventure = Math.Clamp(Adventure, 0, 1);
        Volume = Math.Clamp(Volume, 0, 1);
        if (!Enum.IsDefined(Mode)) Mode = PickMode.Smart;
        if (!Enum.IsDefined(Mood)) Mood = Mood.Surprise;
        if (!Enum.IsDefined(Plan)) Plan = EnergyPlan.Steady;
        if (!Enum.IsDefined(Transition)) Transition = TransitionKind.Auto;
    }
}
