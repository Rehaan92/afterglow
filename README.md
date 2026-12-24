# Afterglow

A free ambient music display for Windows 10 (version 1809 or later) and Windows 11: a neon light around the
screen that moves with the bass, a small player, and full-screen lyrics.

### [Download Afterglow.exe](https://github.com/Rehaan92/afterglow/releases/latest/download/Afterglow.exe)

![The lyrics view, with the current word highlighted](docs/lyrics.png)

| The player | The edge glow |
| --- | --- |
| <img src="docs/player.png" alt="The player window" width="260"> | <img src="docs/glow.png" alt="A two-colour light around the edge of the screen" width="480"> |

The song and artist in these pictures are made up for the built-in demo.

It reads whatever is playing from Windows' own media controls, so it works with Spotify, browsers and
most other players, and there is nothing to sign in to.

## Run it

Double-click `Afterglow.exe`. Nothing else needs to be installed.

- Play a song in any app. The player fills in and the glow starts.
- Closing the player leaves Afterglow running in the tray, next to the clock. To quit, right-click the
  tray icon and choose **Exit**. If you can't see the icon, click the small arrow to show hidden icons.
- If Windows says it "protected your PC", choose **More info**, then **Run anyway**. That appears
  because the file isn't signed by a registered publisher.

To see everything without playing music, run the demo from a terminal: `.\Afterglow.exe --demo`

| Do this | How |
| --- | --- |
| Glow on or off | Ctrl+Alt+G, or the tray menu |
| Lyrics on or off | Ctrl+Alt+L, the Lyrics button, or the tray menu |
| Leave the lyrics | Esc |
| Shift this song's lyrics by 0.1 s | Left and Right arrows in the lyrics view, or Settings |
| Play or pause in the lyrics view | Space |
| Enlarge the album art | Click it (click again or Esc to go back) |
| Settings | Tray menu, or the gear in the player's corner |

## Good to know

- **Lyrics** come from [LRCLIB](https://lrclib.net), a free community database. The song's title, artist,
  album and length are sent there to find them; nothing else is. Found lyrics are kept on your PC and work
  offline. Songs without timed lyrics show the title and artist.
- **Word timing** is usually estimated, because most songs are only timed line by line.
- **Sound** is measured from what your speakers are playing. The microphone is never used and nothing is recorded.
- The lyrics view only looks a bit like a lock screen. It does not lock the PC or change the real one.
- **Start with Windows** may be blocked by security software. If so, allow Afterglow there, or press Win+R,
  type `shell:startup`, and put a shortcut to `Afterglow.exe` in the folder that opens.
- Settings, saved lyrics and a small error log are in `%LOCALAPPDATA%\Afterglow`. Delete that folder to start fresh.
- To remove Afterglow, switch off "Start with Windows", choose Exit, and delete the .exe and that folder.

## Build it

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). In this folder, run:

```powershell
dotnet publish src/Afterglow -c Release -o dist
```

That creates `dist\Afterglow.exe`. Exit Afterglow first if it is running, or the file can't be replaced.

## Test it

```powershell
dotnet run --project tests/Afterglow.Checks              # logic, offline
dotnet run --project tests/Afterglow.Checks -- media     # plays a quiet test beat and reads it back through Windows
dotnet run --project tests/Afterglow.Checks -- lyrics    # one real LRCLIB lookup
dotnet run --project tests/Afterglow.Checks -- speed     # frame rate, CPU use, multiple monitors
dotnet run --project tests/Afterglow.Checks -- views out # draws every view to PNG files in "out"
```

## Where things are

| Folder | Contents |
| --- | --- |
| `src/Afterglow/Core` | Song clock, lyrics parsing, word timing, colours, word icons |
| `src/Afterglow/Services` | Media controls, speaker capture, LRCLIB, settings, hotkeys, tray |
| `src/Afterglow/Glow` | The edge light |
| `src/Afterglow/Views` | Player, lyrics and settings windows |
| `tools/make-icon.ps1` | Draws the app icon |

## Licence

Free to use, change and share under the [MIT licence](LICENSE). Built with
[NAudio](https://github.com/naudio/NAudio); see [third-party notices](THIRD-PARTY-NOTICES.txt).
