using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;
using Afterglow.Core;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>The colour filters of the space backgrounds, worked out by the graphics card (see Assets/sky/grade.hlsl).</summary>
sealed class GradeEffect : ShaderEffect
{
    static readonly PixelShader Shader = Make();
    static PixelShader Make() { var p = new PixelShader { UriSource = new Uri("pack://application:,,,/Afterglow;component/Assets/sky/grade.ps") }; p.Freeze(); return p; }

    static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(GradeEffect), 0);
    static readonly DependencyProperty[] Values = [.. Enumerable.Range(0, 4).Select(i => DependencyProperty.Register("C" + i, typeof(Point4D), typeof(GradeEffect), new UIPropertyMetadata(default(Point4D), PixelShaderConstantCallback(i))))];

    public GradeEffect()
    {
        PixelShader = Shader;
        UpdateShaderValue(InputProperty);
        foreach (var v in Values) UpdateShaderValue(v);
    }

    public void Set(SpaceFilter filter, double strength, double brightness, ColorPair album)
    {
        static Point4D C(Color c, double w) => new(c.R / 255.0, c.G / 255.0, c.B / 255.0, w);
        static Point4D T(double r, double g, double b, double w) => new(r, g, b, w);
        Color a = Color.FromRgb(255, 0, 150), b = Color.FromRgb(120, 245, 255);
        if (filter == SpaceFilter.AlbumColours) (a, b) = (album.A, Palette.Lerp(album.B, Colors.White, 0.5));
        // saturation, contrast, lifted blacks, share of the two colours; then the tint
        var (look, tint) = filter switch
        {
            SpaceFilter.BlackAndWhite => (T(0, 1.12, 0, 0), T(1, 1, 1, strength)),
            SpaceFilter.AlbumColours => (T(1, 1.06, 0, 0.88), T(1, 1, 1, strength)),
            SpaceFilter.Neon => (T(2, 1.3, 0, 0.62), T(1.05, 0.95, 1.15, strength)),
            SpaceFilter.Warm => (T(1.08, 1.02, 0, 0), T(1.16, 0.97, 0.7, strength)),
            SpaceFilter.Cold => (T(0.85, 1.04, 0, 0), T(0.72, 0.95, 1.24, strength)),
            SpaceFilter.Vintage => (T(0.5, 0.88, 0.028, 0), T(1.12, 0.98, 0.76, strength)),
            _ => (T(1, 1, 0, 0), T(1, 1, 1, 0)),
        };
        Point4D[] now = [look, tint, C(a, brightness), C(b, 0)];
        for (int i = 0; i < 4; i++) if ((Point4D)GetValue(Values[i]) != now[i]) SetValue(Values[i], now[i]);
    }
}
