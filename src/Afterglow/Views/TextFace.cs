using System.Windows;
using System.Windows.Media;

namespace Afterglow.Views;

/// <summary>
/// A font for the lyrics. All of them come with Windows 10 and 11. Letters are outlined with a round-jointed pen of
/// their own colour, which thickens them and rounds their corners; how much depends on the font.
/// </summary>
/// <param name="Outline">Width of that pen, in letter sizes.</param>
/// <param name="Space">Extra room between letters, in letter sizes.</param>
public sealed record TextFace(string Name, string Family, FontWeight Weight, FontStretch Stretch, double Outline, double Space)
{
    public static readonly IReadOnlyList<TextFace> All =
    [
        new("Rounded", "Segoe UI", FontWeights.Bold, FontStretches.Normal, 0.062, 0.04),
        new("Poster", "Impact", FontWeights.Normal, FontStretches.Normal, 0.006, 0.02),
        new("Road sign", "Bahnschrift", FontWeights.SemiBold, FontStretches.Condensed, 0.02, 0.025),
        new("Storybook", "Georgia", FontWeights.Bold, FontStretches.Normal, 0.016, 0.01),
        new("Handwritten", "Segoe Print", FontWeights.Bold, FontStretches.Normal, 0.02, 0),
        new("Typewriter", "Consolas", FontWeights.Bold, FontStretches.Normal, 0.02, 0),
    ];

    /// <summary>A saved choice; anything unknown is the first font.</summary>
    public static TextFace Find(string? name) => All.FirstOrDefault(f => f.Name == name) ?? All[0];

    public Typeface Typeface { get; } = new(new FontFamily(Family), FontStyles.Normal, Weight, Stretch);

    /// <summary>Font size at which its capitals are as tall as Segoe UI's, so that changing the font keeps the layout.</summary>
    public double Fit => _fit ??= Typeface.TryGetGlyphTypeface(out var g) && g.CapsHeight > 0.3 ? 0.7 / g.CapsHeight : 1;
    double? _fit;
}
