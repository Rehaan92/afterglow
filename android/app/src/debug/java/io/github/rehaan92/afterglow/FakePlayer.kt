package io.github.rehaan92.afterglow

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.media.MediaMetadata
import android.media.session.MediaSession
import android.media.session.PlaybackState
import android.os.Build
import android.util.Log
import android.view.View
import android.view.ViewGroup
import android.view.inspector.WindowInspector
import android.widget.TextView

/** Stands in for a music app in emulator tests: adb shell am broadcast -n .../.FakePlayer --es title X --es artist Y --el length 200000 --el at 5000 */
class FakePlayer : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (intent.hasExtra("report")) {
            Log.i(TAG, "title=${Player.track?.title} playing=${Player.clock.playing} position=${Player.clock.position} lyrics=${Player.lyrics} phrases=${Player.timeline?.phrases?.size} art=${Player.art != null}")
            return
        }
        // "find" says where a button is, so that the test can tap it like a finger would (Android 10 and later).
        intent.getStringExtra("find")?.let { name ->
            val hit = if (Build.VERSION.SDK_INT >= 29) WindowInspector.getGlobalWindowViews().reversed().firstNotNullOfOrNull { look(it, name) } else null
            val at = IntArray(2)
            hit?.getLocationOnScreen(at)
            Log.i(TAG, if (hit == null) "found nothing" else "found ${at[0] + hit.width / 2} ${at[1] + hit.height / 2}")
            return
        }
        val s = session ?: MediaSession(context.applicationContext, "fake").also { made ->
            session = made
            made.setCallback(object : MediaSession.Callback() {
                override fun onPlay() { Log.i(TAG, "asked to play"); state(true, made.controller.playbackState!!.position) }
                override fun onPause() { Log.i(TAG, "asked to pause"); state(false, made.controller.playbackState!!.position) }
                override fun onSeekTo(pos: Long) { Log.i(TAG, "asked to seek to $pos"); state(true, pos) }
                override fun onSkipToNext() { Log.i(TAG, "asked for the next song") }
            })
        }
        s.setMetadata(MediaMetadata.Builder()
            .putString(MediaMetadata.METADATA_KEY_TITLE, intent.getStringExtra("title"))
            .putString(MediaMetadata.METADATA_KEY_ARTIST, intent.getStringExtra("artist"))
            .putLong(MediaMetadata.METADATA_KEY_DURATION, intent.getLongExtra("length", 0))
            .putBitmap(MediaMetadata.METADATA_KEY_ALBUM_ART, Demo.art(1)).build())
        state(true, intent.getLongExtra("at", 0))
        s.isActive = true
    }

    private fun look(v: View, name: String): View? = when {
        !v.isShown -> null
        v.contentDescription?.toString() == name || (v as? TextView)?.text?.toString() == name -> v
        v is ViewGroup -> (v.childCount - 1 downTo 0).firstNotNullOfOrNull { look(v.getChildAt(it), name) }
        else -> null
    }

    private fun state(playing: Boolean, at: Long) = session!!.setPlaybackState(PlaybackState.Builder()
        .setActions(PlaybackState.ACTION_PLAY_PAUSE or PlaybackState.ACTION_SEEK_TO or PlaybackState.ACTION_SKIP_TO_NEXT)
        .setState(if (playing) PlaybackState.STATE_PLAYING else PlaybackState.STATE_PAUSED, at, 1f).build())

    private companion object { const val TAG = "FakePlayer"; var session: MediaSession? = null }
}
