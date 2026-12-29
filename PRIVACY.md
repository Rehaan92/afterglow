# Afterglow privacy policy

Applies to Afterglow for Windows, Afterglow for Mac and Afterglow for Android, made by Rehaan92. Last changed on 29 December 2026.

**In short:** Afterglow has no account, no ads and no tracking. To find lyrics, it sends the details of the song that is
playing to a public lyrics service. Everything else stays on your device.

## What leaves your device

When a song plays, Afterglow asks [LRCLIB](https://lrclib.net), a free public lyrics database, for its lyrics. The request is
sent over an encrypted connection and contains:

- the song's title, artist and album
- the song's length

It contains no name, account, or device identifier. Like any website, LRCLIB can see the internet address (IP address) that the
request comes from. LRCLIB is run by other people, not by the maker of Afterglow, and what it keeps is up to them.

On a Mac, when you listen in the Spotify app, Afterglow also downloads the album cover from the address that Spotify gives for it.
That server can see your IP address too.

**Only if you connect Spotify** (in the Windows and Mac versions, off unless you set it up): Afterglow then asks Spotify which songs come next in
your queue, and downloads their small covers from Spotify. When you search for a song or choose one in Afterglow, the words you typed and
the song you chose are sent to Spotify. You log in on Spotify's own page in your browser; Afterglow never sees your password. It can read what
is playing and change what plays, and nothing else in your account. Spotify's own [privacy policy](https://www.spotify.com/legal/privacy-policy/) applies to that.
You can choose **Disconnect Spotify** in the Edit panel (on a Mac: in the menu bar menu) at any time, and remove the permission on your Spotify account page.

**Only if you use AI DJ Mode** (Windows): Afterglow reads the songs in the folders that you add. For their lyrics it sends the same four details of each
song to LRCLIB as above. The songs themselves never leave your PC.

What you type under **Ask** in DJ Mode is understood on your PC and sent to nobody, with one exception:

**Only if you switch on "Use Claude instead" in DJ Mode** (Windows, off unless you set it up with your own key): when you send a request, Afterglow sends it to
Anthropic, the company that makes Claude. The request contains the words you typed, and the title, artist, speed (BPM), key and energy of the song the DJ is playing, of the queue and
of up to 400 songs from your own folders. It never contains sound, file names or anything from Spotify. Your key is sent with it, so that Anthropic
knows whose account it is. Anthropic keeps requests to this AI model for up to 30 days, or longer where its own rules say so; see
[its privacy policy](https://www.anthropic.com/legal/privacy).

The built-in demo songs are not looked up, so the demo sends nothing. The maker of Afterglow receives no data from the app.

## What stays on your device

- **Your settings**, including the timing corrections you make for a song. These are stored with the song's title and artist.
- **Lyrics that were found**, so that a song is not looked up again each time.
- **Windows and Mac: the last 40 songs you played**, with their title, artist and a small cover (on Windows also the time), for the song list.
  **Clear the list** in the Edit panel, or **Clear the song list** in the Mac's menu bar menu, deletes them, except the song that is playing.
- **Windows and Mac: photos you add as a background**, as copies.
- **Windows and Mac: the key that Spotify gives Afterglow**, if you connect it. On Windows it is encrypted, so that only your Windows
  account can read it. On a Mac it is in your keychain.

- **Mac, Spotify DJ**: your sets, and for each song that the DJ has played its title, artist, cover, key part, your stars, mood and energy, and how often and
  when it was played or skipped. This stays on your Mac and is sent to nobody. The random mix sends Spotify only what it searches for, such as the
  name of an artist.
- **Windows, AI DJ Mode**: which folders you added, what was measured about each song, the queue, your saved sets and the songs that were played.
  **Clear** under History deletes the played songs. Your Claude key is encrypted, so that only your Windows account can read it, and **Remove key** deletes it.

On Android, both are removed when you uninstall the app or clear its storage. The same goes for the Microsoft Store version when
you uninstall it. The version from GitHub keeps them in the folder `%LOCALAPPDATA%\Afterglow`, which you can delete at any time. On a
Mac, the lyrics are in `Library/Caches/Afterglow`, the song list and your photos in `Library/Application Support/Afterglow` and the settings in
`Library/Preferences/io.github.rehaan92.afterglow.plist`, all in your home folder.

## What Afterglow uses on your device

- **Android, notification access.** This is the permission Android requires before an app may see which song is playing and
  control it. Afterglow uses it only for that. It does not read, store or send your notifications. You can turn it off at any time
  in Android's settings.
- **Mac, control of Spotify and Music.** Afterglow asks these two apps which song is playing, and sends them play, pause, skip,
  the place in the song and the volume when you use its buttons. macOS asks you first, and you can turn it off in System Settings under Privacy & Security, Automation.
- **Mac, sound of the Mac.** If you say yes to it, Afterglow measures how loud and how deep the sound is that your Mac plays, so that
  the light can move with the music. The sound is not recorded, stored or sent, and the microphone is not used. macOS asks you first,
  and you can turn it off in Afterglow's settings, or in System Settings under Privacy & Security, Screen & System Audio Recording.
- **Windows, media controls.** Afterglow reads the current song from Windows and can play, pause, skip and change the volume
  when you ask it to.
- **Windows, sound output.** Afterglow measures how loud and how deep the sound from your speakers is, so that the light can
  move with the music. The sound is not recorded, stored or sent, and the microphone is not used.
- **Album covers** are used on the device to pick the colours of the light. They are not sent anywhere.

## Children

Afterglow does not knowingly collect personal information from anyone, including children.

## Changes

If this policy changes, the new version will be on this page, with its date at the top. Earlier versions stay visible in the
history of the page.

## Contact

Questions about privacy? Open an issue at https://github.com/Rehaan92/afterglow/issues. Issues are public, so please leave
private details out.
