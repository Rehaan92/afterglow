using System.Windows.Media;

namespace Afterglow.Views;

/// <summary>The picture beside a word: a colour emoji for now; matching icons join in Core/IconShapes.cs.</summary>
static class IconArt
{
    /// <summary>Null while an emoji is still being drawn.</summary>
    public static ImageSource? Get(string icon, Color color) => EmojiArt.Get(icon);
}
