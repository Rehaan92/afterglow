using System.Windows;
using Forms = System.Windows.Forms;

namespace Afterglow.Services;

public sealed class Tray : IDisposable
{
    readonly Forms.NotifyIcon _icon;
    readonly StyleMenu _menu;

    public Tray(Settings settings, MenuActions actions)
    {
        _menu = new StyleMenu(settings, actions);
        using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Afterglow;component/Assets/afterglow.ico")).Stream;
        _icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize),
            Text = "Afterglow",
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) actions.Panel(); };
    }

    public void SetSong(string? song)
    {
        string text = song is null ? "Afterglow" : "Afterglow: " + song;
        _icon.Text = text.Length > 100 ? text[..99] + "\u2026" : text;
    }

    public void Notify(string text) => _icon.ShowBalloonTip(6000, "Afterglow", text, Forms.ToolTipIcon.Info);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
    }
}
