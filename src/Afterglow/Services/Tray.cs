using System.Windows;
using Forms = System.Windows.Forms;

namespace Afterglow.Services;

public sealed class Tray : IDisposable
{
    readonly Forms.NotifyIcon _icon;
    readonly Func<StyleMenu> _make;
    StyleMenu? _menu;

    public Tray(Settings settings, MenuActions actions)
    {
        // The menu takes a while to put together, so that waits until the app has started, or until it is asked for.
        _make = () => new StyleMenu(settings, actions);
        var later = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(4) };
        later.Tick += (_, _) => { later.Stop(); Prepare(); };
        later.Start();
        using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Afterglow;component/Assets/afterglow.ico")).Stream;
        _icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize),
            Text = "Afterglow",
            Visible = true,
        };
        _icon.MouseDown += (_, e) => { if (e.Button == Forms.MouseButtons.Right) Prepare(); };
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) actions.Panel(); };
    }

    void Prepare() { if (_menu is null && !_gone) _icon.ContextMenuStrip = _menu = _make(); }
    bool _gone;

    public void SetSong(string? song)
    {
        string text = song is null ? "Afterglow" : "Afterglow: " + song;
        _icon.Text = text.Length > 100 ? text[..99] + "\u2026" : text;
    }

    public void Notify(string text) => _icon.ShowBalloonTip(6000, "Afterglow", text, Forms.ToolTipIcon.Info);

    public void Dispose()
    {
        _gone = true;
        _icon.Visible = false;
        _icon.Dispose();
        _menu?.Dispose();
    }
}
