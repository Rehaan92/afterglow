using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Afterglow.Services;

namespace Afterglow.Views;

/// <summary>Who made the pictures of space, and under which licence.</summary>
public sealed class CreditsWindow : Window
{
    static CreditsWindow? _open;

    public static void Open(Window? owner)
    {
        if (_open is null)
        {
            _open = new CreditsWindow { Owner = owner };
            if (LyricsWindow.Quiet) _open.ShowActivated = false;
            _open.Closed += (_, _) => _open = null;
            _open.Show();
        }
        if (!LyricsWindow.Quiet) _open.Activate();
    }

    CreditsWindow()
    {
        (Title, Width, Height, Topmost, ShowInTaskbar, WindowStartupLocation) = ("Afterglow: picture credits", 640, 560, true, false, WindowStartupLocation.CenterOwner);
        Background = new SolidColorBrush(Color.FromRgb(0x13, 0x12, 0x19));
        SourceInitialized += (_, _) => Native.DarkFrame(this);
        // A text box, so that the addresses can be copied.
        Content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new TextBox { Text = Sky.Credits, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = Brushes.White, FontSize = 13, Margin = new Thickness(22, 16, 22, 20) },
        };
    }
}
