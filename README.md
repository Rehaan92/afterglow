# Afterglow

A free ambient music display for Windows 10 (version 1809 or later) and Windows 11: a neon light around the
screen that moves with the bass, a full-screen album cover that opens into the lyrics, and a small player.

### [Download Afterglow.exe](https://github.com/Rehaan92/afterglow/releases/latest/download/Afterglow.exe)

For Android phones (Android 8 or later) there is a simpler version: [download Afterglow.apk](https://github.com/Rehaan92/afterglow/releases/download/android-v1.0.1/Afterglow.apk), then see [Android](#android).

For Macs (macOS 13 or later): [download Afterglow-Mac.zip](https://github.com/Rehaan92/afterglow/releases/download/mac-v2.1.0/Afterglow-Mac.zip), then see [Mac](#mac).

![The lyrics view, with the current word highlighted](docs/lyrics.png)

| Constellation lyrics | The cover page |
| --- | --- |
| <img src="docs/constellation.png" alt="Words spread over the screen, joined by thin lines and stars" width="420"> | <img src="docs/cover.png" alt="Large album art with playback buttons" width="420"> |

| Chat lyrics | Fisheye lyrics |
| --- | --- |
| <img src="docs/chat.png" alt="Lyrics as message bubbles on the left and right" width="420"> | <img src="docs/fisheye.png" alt="Three curved words, the middle one large in a coloured box" width="420"> |

| The quick light panel | The player |
| --- | --- |
| <img src="docs/panel.png" alt="Light settings with two colour wheels" width="260"> | <img src="docs/player.png" alt="The player window" width="260"> |

The song and artist in these pictures are made up for the built-in demo.

It reads whatever is playing from Windows' own media controls, so it works with Spotify, browsers and
most other players, and there is nothing to sign in to.

## Run it

Double-click `Afterglow.exe`. Nothing else needs to be installed.

- The cover page opens. Play a song in any app: the light wakes up, and after two seconds the cover opens
  into the lyrics. Pause, and the cover comes back.
- Esc closes the full-screen view and leaves Afterglow running in the tray, next to the clock. Click the tray
  icon for the light panel. To quit, choose **Quit** there. If you can't see the icon, click the small arrow to show hidden icons.
- If Windows says it "protected your PC", choose **More info**, then **Run anyway**. That appears
  because the file isn't signed by a registered publisher.

To see everything without playing music, run the demo from a terminal: `.\Afterglow.exe --demo`

| Do this | How |
| --- | --- |
| Light colours, animation, displays and lyrics style | Click the tray icon |
| Every style choice in one menu | Right-click the tray icon |
| Light on or off | Ctrl+Alt+G, or the light panel |
| Cover page | Ctrl+Alt+C, or the tray menu |
| Lyrics on or off | Ctrl+Alt+L, the Lyrics button, or the tray menu |
| Next lyrics style: Focus, Constellation, Chat, Fisheye, Poster | Ctrl+Alt+S, or the tray menu |
| Lyrics over the normal desktop | Ctrl+Alt+D, or the tray menu |
| Lyrics on one screen, controls on the other | **Two screens** in the tray menu or the Edit panel |
| Choose a picture of space | Choose **Space** as the background anywhere: a window with all of them opens |
| A space background that suits each song | **Match the song**, at the top of that window |
| Choose a song on Spotify | **Songs** on the cover page, in the lyrics view or in the player, or **Choose a song** in the tray menu |
| Turn the songs around the moon | Mouse wheel, or Up and Down, in the lyrics view; a click or Enter plays one |
| Swap the two screens | Ctrl+Alt+M, or **Swap screens** |
| AI DJ Mode on or off | Ctrl+Alt+J, or the tray menu |
| Mix the next song in now | Ctrl+Alt+N, or **Mix Now** |
| Change how the lyrics screen looks | **Edit** on the cover page or in the lyrics view |
| Live wallpaper behind the desktop icons | The tray menu, or Settings |
| What each display shows | **Displays** in the tray menu, or Settings |
| Previous, play, next, 15 s back or forward, volume | Move the mouse in the lyrics view |
| Leave the full-screen view | Esc |
| Shift this song's lyrics by 0.1 s | Left and Right arrows in the lyrics view, or Settings |
| Play or pause in the lyrics view | Space |
| Enlarge the album art | Click it (click again or Esc to go back) |
| Player and settings | The light panel, or the tray menu |

## Two screens

With a second monitor, choose **Two screens** in the tray menu. One screen shows the cover with the controls and the **Edit** panel; the
other shows only the lyrics, and nothing you click or type disturbs it. Only the songs around the moon can be turned and clicked there; the
mouse wheel turns them over the controls too. The Edit panel has a small live picture of the lyrics screen: drag
the words and the visualizer in it to move them. Looks can be undone, reset, and saved under a name.

If the monitor doesn't appear, press Win+P and choose **Extend**. When it is unplugged Afterglow goes back to one screen, and when it returns, to two.

## AI DJ Mode

Press Ctrl+Alt+J, or choose **AI DJ Mode** in the tray menu. Then:

1. Choose **Add a folder** and pick a folder with your own songs (MP3, M4A, FLAC or WAV). Afterglow only reads them. It measures each song once, in the background.
2. Choose **Add all**, or press **+** beside the songs you want.
3. Press **Play**. The DJ sorts the songs and mixes them. Your lyrics screen follows.

- **Order**: Smart Order lets the DJ choose, Keep My Order only mixes, Endless adds songs from your library.
- **Next songs**: the next five have a short reason. Drag them by the handle, lock them, take them out, or play one next.
- **Your turn**: move the crossfader, a volume or a bass, middle or treble control, and the DJ lets go. **AI On** gives everything back.
- **Preview** plays only the transition to the next song, then goes on where the set was.
- **A wrong speed?** Click the BPM on the deck. Type a number, choose Half or Double, or tap along.
- **Sets**: save the queue with all choices and load it another day. **History** lists what was played.
- **DJ voice** (off at first): a Windows voice says the next title, only where nobody sings.
- **Ask**: type what you want, such as "make it calmer", "no sad songs", "only 90s rock", "more like this song", "faster than 120 BPM" or
  "build up for 20 minutes, then slow down". This is free, needs no key, and works on your PC without the internet. It knows common English
  requests and forgives typing mistakes. Genres and years come from your files; happy and sad are judged by the sound. **Forget** ends a request.
- **Use Claude instead** (off at first, optional): Claude understands freer sentences. It needs your own Claude API key from the
  [Claude Console](https://platform.claude.com), and Anthropic bills you for its use. When it is slow or fails, the DJ on your PC does it.
- **Spotify DJ Mode**: choose **Spotify** at the top. **Follow my Spotify queue** goes on with the song that plays and then with your own queue,
  playing the best part of each song. For **My sets**, open a playlist in Spotify, select songs, press Ctrl+C and paste them into Afterglow. Neither needs a connection.
- **Random mix**: choose **Spotify**, then **Random mix**, pick your languages and press **Start the DJ**. It plays random songs and ready-made mashups that
  Spotify has, one after another, and keeps adding more. It needs Spotify Premium, connected once as described below, and the Spotify app on your PC.
- **Spotify's sound** is never recorded, downloaded, mixed or changed, and nothing from Spotify is sent to an AI. While Spotify plays,
  DJ Mode only blends the pictures when the song changes. Copy-protected files can't be played either.

## Choosing songs on Spotify

With Spotify Premium you can change the song without leaving Afterglow. **Songs** opens a window with a search box, the songs that come next
and the ones you have played; a click plays one and shows its lyrics, and your playlist goes on after it. The songs around the
moon in the lyrics view turn like a wheel: scroll the mouse wheel, or press Up and Down, and click a song to play it. Spotify itself has to be open, because it plays the music.

Spotify only allows this with a Client ID of your own, which is free:

1. Open [Spotify's dashboard](https://developer.spotify.com/dashboard), log in and choose **Create app**. Any name will do. Tick **Web API**.
2. As the Redirect URI enter `http://127.0.0.1:8000/callback`, and save.
3. Copy the Client ID into **Edit > Song list** in Afterglow and choose **Connect Spotify**. Your browser opens Spotify's own login page.

If you connected Spotify in version 1.3, choose **Songs** and **Connect once more**: until then Afterglow could only read what plays.

## Android

The Android app has the player, full-screen lyrics in one style, and a glow around the edge of the app. It does not have the other
lyrics styles, the cover page or the desktop features of the Windows version.

1. Open `Afterglow.apk` on your phone. Android asks whether your browser may install apps, because this one does not come from the Play Store.
2. Afterglow asks for notification access. That is how Android lets an app see which song is playing; it reads no notifications.
   If Android calls it a restricted setting, the first screen of the app explains what to do.
3. Play a song in any music app and return to Afterglow.

**"App blocked to protect your device":** in some countries, such as India, Brazil and Thailand, Google Play Protect blocks every app from
outside the Play Store that can ask for notification access, whatever it does with it. Afterglow can't be installed from here on such a
phone. A Play Store version is planned. Please leave Play Protect switched on.

## Mac

The Mac app has the same features as the Windows app, except the DJ for your own music files: all lyrics styles, the pictures of space and your own photos, the visualizer, the light
that moves with the bass, the Edit panel, two screens, the live wallpaper, the lyrics over the desktop and the small player. It follows the
Spotify and Apple Music apps, but not music in a browser, because macOS does not let other apps see that.

**Match the song** chooses a space background for each song, from the colours of its cover and its words. Switch it on in the menu bar with
**Match space to the song**.

**Spotify DJ** (Control-Option-J) plays the best part of each song and goes on to the next one: along your own Spotify queue, from sets of songs
that you paste, or as a random mix in your languages. Spotify plays all the music itself; nothing is recorded or mixed.

1. Open `Afterglow-Mac.zip` and drag Afterglow to your Applications folder.
2. Open it. macOS says it can't check the app, because it isn't signed with a paid Apple certificate. Choose **Done**.
3. In **System Settings > Privacy & Security**, scroll down to the message about Afterglow and choose **Open Anyway**.
4. Play a song, and choose **Allow** when your Mac asks whether Afterglow may control Spotify or Music. That is how it sees the song.

<img src="docs/mac.png" alt="Lyrics on a Mac over the Earth, with the light around the screen and the songs around a small moon" width="420">

Afterglow lives in the menu bar. Hold Control and Option and press L for the lyrics, C for the cover page, S to choose a song, G for the
edge light, D for the lyrics over the desktop, M to swap two screens, J for the Spotify DJ, or N for the next song. Over the lyrics, E opens the Edit panel and Esc closes the lyrics.

**The light moves with the bass** on macOS 14.4 or later, if you say yes when Afterglow asks. Your Mac then asks for permission too. The
sound is only measured, never recorded. Without it, the light breathes gently by itself. You can change this in Settings at any time.

**Choosing songs on the Mac** needs Spotify Premium and a one-time connection. Choose **Choose a song** in the menu bar and follow the three
steps in the window. After that you can search Spotify there, or scroll over the lyrics (or press Up and Down) to turn the songs around the
moon and click one. The song plays, and its lyrics open. After an update of Afterglow you may have to connect once more.

## Good to know

- **Lyrics** come from [LRCLIB](https://lrclib.net), a free community database. The song's title, artist,
  album and length are sent there to find them; nothing else is. Found lyrics are kept on your PC and work
  offline. Songs without timed lyrics stay on the cover page.
- **Word timing** is usually estimated, because most songs are only timed line by line.
- **Emojis and icons** appear beside about 1,400 words and phrases. The icon style can be colour emojis, simple icons
  in the colour of the lyrics, or a mix. Choose Off, Some or Maximum in Settings, where you can also open the list and change it.
- **Several displays**: each one can show the lyrics, the album art, the cover page, only the edge light, or nothing.
  Afterglow remembers this for every display. If the only display with the lyrics is unplugged, they move to the main one.
- **Space backgrounds** use real pictures and maps, which are inside the app. Who made them is listed under **Where the pictures come from**
  in the Edit panel, and in [CREDITS.txt](src/Afterglow/Assets/sky/CREDITS.txt).
- **Beat Flash** glows at most twice a second, and its strength can be set or switched off.
- **The live wallpaper** uses a part of Windows that has no official support. Where it doesn't work, Afterglow shows the lyrics full screen instead.
- **Full-screen games**: while one runs, moving planets, the visualizer, particles and the edge light stand still.
- **Desktop lyrics** let every click through. Their opacity, size and position are in Settings.
- **The maps in Chat** are drawn by Afterglow. No map service is used, and Afterglow never asks for your location.
- **Shuffle style** picks a different lyrics style for each song.
- **15 seconds back or forward** is greyed out when the music app does not allow it.
- **The volume slider** changes only the music app where Windows can tell which one it is, otherwise the whole PC.
- **Sound** is measured from what your speakers are playing. The microphone is never used and nothing is recorded.
- The lyrics view only looks a bit like a lock screen. It does not lock the PC or change the real one.
- **Start with Windows** may be blocked by security software. If so, allow Afterglow there, or press Win+R,
  type `shell:startup`, and put a shortcut to `Afterglow.exe` in the folder that opens.
- Settings, saved lyrics and a small error log are in `%LOCALAPPDATA%\Afterglow`. Delete that folder to start fresh.
- To remove Afterglow, switch off "Start with Windows", choose Quit, and delete the .exe and that folder.

## Build it

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). In this folder, run:

```powershell
dotnet publish src/Afterglow -c Release -o dist
```

That creates `dist\Afterglow.exe`. Quit Afterglow first if it is running, or the file can't be replaced.

## Test it

```powershell
dotnet run --project tests/Afterglow.Checks              # logic, offline
dotnet run --project tests/Afterglow.Checks -- media     # plays a quiet test beat and reads it back through Windows
dotnet run --project tests/Afterglow.Checks -- lyrics    # one real LRCLIB lookup
dotnet run --project tests/Afterglow.Checks -- cover     # the cover page: pauses, skips, missing lyrics
dotnet run --project tests/Afterglow.Checks -- stars     # Constellation: words may never overlap
dotnet run --project tests/Afterglow.Checks -- screens   # long words on screens of all shapes
dotnet run --project tests/Afterglow.Checks -- fisheye   # curved words with fast, long and foreign songs
dotnet run --project tests/Afterglow.Checks -- chat      # bubbles, map cards and typing dots
dotnet run --project tests/Afterglow.Checks -- fonts     # every font, small and large, in every style
dotnet run --project tests/Afterglow.Checks -- icons     # icon styles
dotnet run --project tests/Afterglow.Checks -- two       # two screens: Edit panel, preview, unplugging, sizes and scaling
dotnet run --project tests/Afterglow.Checks -- inside    # the edge light inside the full-screen view
dotnet run --project tests/Afterglow.Checks -- orbit     # the song list and Spotify, against a pretend server
dotnet run --project tests/Afterglow.Checks -- songs     # choosing a song, against a pretend server
dotnet run --project tests/Afterglow.Checks -- dj-app --demo --lyrics   # DJ Mode in the whole app, silent and off screen
dotnet run --project tests/Afterglow.Checks -- dj-hour 1 # an hour's set, much faster than real time; also dj-scan, dj-mix, dj-smooth, dj-files, dj-pick, dj-set, dj-hard and dj-ai
dotnet run --project tests/Afterglow.Checks -- wallpaper # the live wallpaper and the pause during games
dotnet run --project tests/Afterglow.Checks -- speed a   # frames per second with everything on; the PC must not be locked
dotnet run --project tests/Afterglow.Checks -- displays  # two displays, unplugging and plugging in
dotnet run --project tests/Afterglow.Checks -- desktop   # lyrics over the desktop
dotnet run --project tests/Afterglow.Checks -- menu      # the tray menu
dotnet run --project tests/Afterglow.Checks -- controls  # side buttons, volume, background picture
dotnet run --project tests/Afterglow.Checks -- panel     # the quick light panel
dotnet run --project tests/Afterglow.Checks -- speed     # frame rate, CPU use, multiple monitors
dotnet run --project tests/Afterglow.Checks -- views out # draws every view to PNG files in "out"
```

## Where things are

| Folder | Contents |
| --- | --- |
| `src/Afterglow/Core` | Song clock, lyrics parsing, word timing, emojis, colours, star map |
| `src/Afterglow/Services` | Media controls, speaker capture, LRCLIB, settings, hotkeys, tray |
| `src/Afterglow/Glow` | The edge light |
| `src/Afterglow/Dj` | AI DJ Mode: reading and measuring songs, picker, mixer, transitions, player, voice, requests in words |
| `src/Afterglow/Views` | Cover page and lyrics, player, light panel, settings |
| `android` | The Android app |
| `mac` | The Mac app; `mac/build.sh` builds it on a Mac |
| `tools/make-icon.ps1` | Draws the app icon |

## Licence

Free to use, change and share under the [MIT licence](LICENSE). What the app sends and stores is in the [privacy policy](PRIVACY.md). Built with
[NAudio](https://github.com/naudio/NAudio) and [Emoji.Wpf](https://github.com/samhocevar/emoji.wpf); see [third-party notices](THIRD-PARTY-NOTICES.txt).
