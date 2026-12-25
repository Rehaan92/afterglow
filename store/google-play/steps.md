# Putting Afterglow on Google Play

Everything to copy is in the grey boxes. The pictures are in this folder. Google changes these pages often, so a button may have a
slightly different name.

## 1. Make your developer account

1. Go to https://play.google.com/console/signup and sign in with the Google account that should own the app.
2. Choose **Yourself** (a personal account).
3. Fill in your details, prove who you are, and pay the one-time fee of about $25.
4. Google may also ask you to confirm that you have a real Android phone.

You need to be an adult for this account. If you aren't, a parent can make it in their own name.
Google shows your developer name and some contact details on the store page, so read what it says it will show before you continue.

## 2. Create the app

**Home > Create app**

| Question | Answer |
| --- | --- |
| App name | `Afterglow: lyrics and light` |
| Default language | English (United States) |
| App or game | App |
| Free or paid | Free (this can't be changed to paid later) |

## 3. Store page

**Grow users > Store presence > Main store listing**

Short description:

```text
Full-screen lyrics in time with your music, and light in your album's colours.
```

Full description:

```text
Afterglow turns the song you are playing into light and lyrics.

Play music in the app you already use, then open Afterglow. It shows the song, its cover and big lyrics that appear word by word, with a soft glow around the edge of the app in the colours of the album.

WHAT IT DOES
• Full-screen lyrics, a few big words at a time, with a clock above them
• Small pictures beside words such as moon, plane and heart
• A glow that takes its colours from the album cover
• A simple player: play, pause, skip and move through the song
• Lyrics too early or too late? Move them, and Afterglow remembers it for that song
• Works upright and on its side, so your phone can stand next to you while you listen
• A demo, so you can look around before you turn anything on

GOOD TO KNOW
• Afterglow does not play or contain music. It follows music apps that share the current song with Android.
• Android calls the permission for this "notification access". Afterglow uses it only to see and control the song. It does not read your notifications.
• Lyrics come from LRCLIB, a free community database. Not every song has lyrics there, and word timing is estimated from the timing of each line.
• The glow shows inside Afterglow, not over other apps.

NO ADS, NO ACCOUNT
To find lyrics, the title, artist, album and length of the song are sent to lrclib.net. Nothing else leaves your phone. Afterglow is open source.
```

| Picture | File |
| --- | --- |
| App icon | `icon.png` |
| Feature graphic | `banner.png` |
| Phone screenshots | `phone-1.png` to `phone-4.png` |

Category: **Music & Audio**. Google also asks for a contact email address that everyone can see. Consider making a separate address for it.

## 4. App content

**Policy and programs > App content**

| Section | Answer |
| --- | --- |
| Privacy policy | `https://github.com/Rehaan92/afterglow/blob/main/PRIVACY.md` |
| App access | All functionality is available without special access |
| Ads | No, my app does not contain ads |
| Content rating | Category: all other app types. Answer the questions truthfully; see the note below. |
| Target audience | 13 and over. Leave out the younger ages, because the lyrics of real songs are not checked for children. |
| News, health, finance, government | No |

**Note for the content rating:** Afterglow shows the lyrics of whatever song someone plays, and some lyrics contain strong language.
Say so if a question asks about it.

**Data safety.** These answers follow what the app does. You are the one who confirms them.

| Question | Answer |
| --- | --- |
| Does your app collect or share user data? | Yes |
| Is all of it encrypted in transit? | Yes |
| Can users ask for their data to be deleted? | No. Nothing is tied to a person, and the maker of the app receives nothing. |
| Type of data | App activity > Other actions (the song that is playing, sent to LRCLIB to find its lyrics) |
| Collected or shared | Both |
| Required or optional | Required |
| Purpose | App functionality |

## 5. Closed test with 12 people

Google asks this of new personal accounts before an app may be public.

1. Open **Test and release > Testing > Closed testing** and create a track.
2. Under **Testers**, add the Google email addresses of at least 12 people. Invite 15 or more, in case some drop out.
3. Create a release. If Google asks about app signing, let Google Play manage the key.
4. Upload `Afterglow.aab`.
5. Release name: `1.0.1`. Release notes:

```text
First version for Google Play: a player, full-screen lyrics and light in your album's colours.
```

6. Send the release for review. When it is approved, copy the link for testers and send it to them.
7. At least 12 people must accept the invitation, install the app and **stay in the test for 14 days in a row**.

Message for your testers:

```text
Hi! I'm putting my free app Afterglow on Google Play, and Google needs 12 people to test it first. It shows lyrics and light for the music you play. Could you open this link on your Android phone, tap "Become a tester", install the app, and keep it for at least 14 days? Please try it a few times and tell me what you think. Thank you!
[paste your link here]
```

Ask people you know. Don't pay for testers or let one person use many accounts, because Google can refuse the app or close your account for that.
Write down what they tell you: Google asks about it in the next step.

## 6. Ask to go public

After 14 days, **Apply for production** appears on the dashboard. Google asks how the test went and what you changed. When it says yes, open
**Production**, create a release with the same file and send it for review.

## Good to know

- Someone who installed the app from GitHub has to uninstall it before installing it from Google Play, because the two are signed with different keys.
- Google may ask what notification access is for. Answer:

```text
Android requires notification access before an app may use MediaSessionManager to see the active media session. Afterglow shows the song that is playing, its position and its lyrics, and offers play, pause, skip and seek. That is the app's only purpose. The listener service has no code that reads notifications, and it asks Android to filter out all notification types.
```
