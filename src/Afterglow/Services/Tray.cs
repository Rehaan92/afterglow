using System.Windows;
using Afterglow.Core;
using Forms = System.Windows.Forms;

namespace Afterglow.Services;

public sealed class Tray : IDisposable
{
    readonly Forms.NotifyIcon _icon;
    readonly Forms.ToolStripMenuItem _glow, _lyrics, _cover;

    public Tray(Action panel, Action player, Action glow, Action lyrics, Action cover, Action settings, Action exit, Action opening)
    {
        _glow = new("Edge glow", null, (_, _) => glow()) { ShortcutKeyDisplayString = "Ctrl+Alt+G" };
        _lyrics = new("Lyrics view", null, (_, _) => lyrics()) { ShortcutKeyDisplayString = "Ctrl+Alt+L" };
        _cover = new("Cover page", null, (_, _) => cover()) { ShortcutKeyDisplayString = "Ctrl+Alt+C" };
        var open = new Forms.ToolStripMenuItem("Quick light panel", null, (_, _) => panel());
        open.Font = new System.Drawing.Font(open.Font, System.Drawing.FontStyle.Bold);
        var menu = new Forms.ContextMenuStrip();
        menu.Items.AddRange([open, new Forms.ToolStripMenuItem("Open player", null, (_, _) => player()), new Forms.ToolStripSeparator(), _glow, _cover, _lyrics, new Forms.ToolStripSeparator(),
            new Forms.ToolStripMenuItem("Settings", null, (_, _) => settings()), new Forms.ToolStripMenuItem("Exit", null, (_, _) => exit())]);
        menu.Opening += (_, _) => opening();

        using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Afterglow;component/Assets/afterglow.ico")).Stream;
        _icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize),
            Text = "Afterglow",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) panel(); };
    }

    public void SetState(bool glow, Page? page) => (_glow.Checked, _cover.Checked, _lyrics.Checked) = (glow, page == Page.Cover, page == Page.Lyrics);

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
    }
}
