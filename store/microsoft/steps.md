# Putting Afterglow in the Microsoft Store

Everything to copy is in the grey boxes. The pictures are in this folder. Microsoft changes these pages often, so a button may have a
slightly different name.

## 1. Make your developer account

1. Go to https://storedeveloper.microsoft.com and choose **Get started**, then an **individual** account. It is free.
2. Sign in with your personal Microsoft account, not one from a school or a job.
3. Fill in your details. Microsoft checks who you are with a government ID and a selfie.

If you aren't an adult, ask a parent before you start. They can make the account in their own name.

**If the ID check doesn't work**

- Start at the address above, not in Partner Center. Microsoft says the free sign-up only works from there.
- Do the photos on a phone, in good light, with the real ID rather than a copy or a picture of it.
- Type your name exactly as it is on the ID.
- If it still fails, write to Microsoft at `storesupport@service.microsoft.com`. That address is only for this new sign-up. Don't send your
  ID by email. You can copy this:

```text
Hello,

I am signing up for a free individual developer account at storedeveloper.microsoft.com, and I can't get past the identity verification.

What happens: [the message you see, word for word]
When: [date and time]
Country: [your country]
Type of ID: [passport / driving licence / ID card]

Could you tell me which part of the check fails, and what I should do next?

Thank you
```

## 2. Reserve the name

1. In Partner Center choose **Apps and games > New product > MSIX or PWA app**.
2. Try the name `Afterglow`. If someone has it, try `Afterglow Lyrics`, then `Afterglow: Music Light`.
3. Open **Product management > Product identity** and send me these three lines. They aren't secret:
   - Package/Identity/Name
   - Package/Identity/Publisher (starts with `CN=`)
   - Package/Properties/PublisherDisplayName
4. Tell me the name you reserved as well.

I put them into the package, because Microsoft refuses a package with other names. Then you get the file `Afterglow.msix`.

Done on 26 December 2026: the names `Afterglow Lyrics` and `Afterglow Lyric` are reserved, and the lines are in `identity.json`.
The Store page and the Start menu show `Afterglow Lyrics`.

## 3. Fill in the submission

**Pricing and availability:** all markets, free.

**Properties**

| Question | Answer |
| --- | --- |
| Category | Music |
| Does it access, collect or send personal information? | Yes. The title, artist, album and length of the song go to a lyrics service, and with Spotify connected also those of the next few songs. If someone connects Spotify, the app also reads their queue from Spotify, and sends it the words of a search and the song they choose. |
| Privacy policy | `https://github.com/Rehaan92/afterglow/blob/main/PRIVACY.md` |
| Website | `https://github.com/Rehaan92/afterglow` |
| Support | `https://github.com/Rehaan92/afterglow/issues` |

**Age ratings:** answer the questions truthfully. Afterglow shows the lyrics of whatever song someone plays, and some lyrics contain
strong language. Say so if a question asks about it.

**Packages:** upload `Afterglow.msix`. Leave only **Windows 10/11 Desktop** ticked.

**Store listing > English (United States)**

Description:

```text
Afterglow turns the song you are playing into light and lyrics.

Play music in the app you already use. A soft light runs around the edges of your screen in the colours of the album, and moves with the bass. Open the full-screen view, and the lyrics appear in time with the song.

FIVE LYRICS STYLES
• Focus: a few big words at a time
• Poster: big tilted capitals
• Fisheye: three curved words that roll past
• Chat: lines arrive like messages
• Constellation: words joined by stars

SPACE BEHIND THE WORDS
• The Sun, the planets, the Moon and Pluto
• The whole solar system, or the view from beside a planet
• A starry sky, shooting stars, the Milky Way and a nebula
• Or your own photos and the album cover
• Match the song: Afterglow picks the space picture that suits each song

LIGHT AROUND YOUR SCREEN
• Colours from the album cover, or your own
• Several kinds of movement, from still to liquid, and flashes on strong beats
• Clicks go straight through it, so it stays out of your way

MORE
• A cover page while the music is paused
• Lyrics over your desktop while you work
• A round visualizer that follows the real sound
• More than one display: controls on one, lyrics on the other
• A live wallpaper behind your desktop icons
• The songs you played, around a small moon: scroll to turn them
• Search and choose songs without leaving Afterglow, with Spotify Premium
• Emojis and icons beside words, six fonts, and any text size
• Everything a right-click away in the tray, next to the clock

GOOD TO KNOW
• Afterglow does not play or contain music. It follows music apps and websites that show the current song in Windows.
• Lyrics come from LRCLIB, a free community database. Not every song has lyrics there, and word timing is estimated from the timing of each line.
• No account and no ads. To find lyrics, the title, artist, album and length of the song are sent to lrclib.net, and with Spotify connected also those of the next few songs. Connecting Spotify, to choose songs and see which come next, is optional and needs Spotify Premium.
• Beat Flash makes the edge light flash. You can make it softer or switch it off.
• Afterglow is open source.
```

What's new in this version: leave it empty for the first one.

| Picture | File |
| --- | --- |
| Screenshots | `screen-2.png` first, then the other six (`screen-1.png` and `screen-3.png` to `screen-7.png`) |
| 1:1 app tile icon | `tile.png` |

Search terms: `lyrics`, `music`, `synced lyrics`, `edge light`, `visualizer`, `space`, `now playing`

**Submission options.** Microsoft asks why the app needs the restricted capability `runFullTrust`:

```text
Afterglow is a desktop app made with WPF and packaged as MSIX. It needs runFullTrust because it draws a click-through light over the desktop, has an icon in the notification area, registers keyboard shortcuts, can show a live wallpaper behind the desktop icons, and measures the sound output so that the light and the visualizer can follow the music. Sound is not recorded, stored or sent. The app does not need administrator rights.
```

Notes for certification:

```text
No account is needed. To test:
1. Play any song in a music app or on a music website that shows media controls in Windows.
2. Open Afterglow Lyrics. The full-screen view opens with the song's cover, and the edges of the screen light up in its colours.
3. The cover turns into the lyrics while the song plays. Ctrl+Alt+S changes the lyrics style. Esc closes the view.
4. Afterglow stays in the notification area next to the clock. Right-click its icon for every option, or to quit.
5. To see the space backgrounds: right-click the icon, then Background > Space.
Lyrics come from lrclib.net and exist for most well-known songs. Connecting Spotify is optional and not needed for testing.
```

## 4. Send it in

Choose **Submit for certification**. Microsoft tests it and sends you an email. If they refuse something, send me their message without
your personal details, and I'll fix it.

## 5. Send an update: 1.11.2

Version 1.3.2 has been in the Store since 31 December 2026: https://apps.microsoft.com/detail/9N2J63G7BL5W

1. In Partner Center open **Afterglow Lyric** and choose **Start update** (or **Update**). Everything from the last time is filled in.
2. **Packages:** upload the new `Afterglow.msix`, then remove the old 1.3.2 package. Leave only **Windows 10/11 Desktop** ticked.
3. **Store listing > English (United States):** replace the whole **Description** with the one from part 3, and paste the text below into
   **What's new in this version**.
4. **Submit for certification**. Until it is approved, everyone keeps the old version.

What's new in this version:

```text
• Change the song without leaving Afterglow: choose Songs, then search, or click a song that comes next or that you have played (needs Spotify Premium)
• Match the song: Afterglow picks the space background that suits each song. Switch it on where you choose a space picture
• Lyrics in the language the song is sung in, whenever they can be found
• Songs change faster, and the lyrics of the next songs are found early if you connected Spotify
• The songs around the moon turn like a wheel: scroll over the lyrics, then click a song to play it
• A song that you choose or skip to goes straight to its lyrics
• Afterglow starts faster, runs more smoothly and uses less memory for the planets
• Fixed: an error that could stop the lyrics from opening
• If you connected Spotify before, choose Songs and Connect once more the first time
```

## Good to know

- The Store version and the .exe from GitHub are two separate copies, each with its own settings. Use one of them.
- To send an update, I raise the version number and you upload the new file. Everyone gets it by itself.
