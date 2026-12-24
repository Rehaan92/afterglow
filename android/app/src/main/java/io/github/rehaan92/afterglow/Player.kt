package io.github.rehaan92.afterglow

import android.annotation.SuppressLint
import android.content.ComponentName
import android.content.Context
import android.content.SharedPreferences
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.media.MediaMetadata
import android.media.session.MediaController
import android.media.session.MediaSessionManager
import android.media.session.PlaybackState
import android.net.Uri
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.provider.Settings
import java.io.File
import java.util.concurrent.Executors
import kotlin.math.max
import kotlin.math.roundToInt

/** What is playing now, from any music app or from the built-in demo. Used from the main thread, and only while the app is on screen. */
@SuppressLint("StaticFieldLeak")      // holds the application context, which lives as long as the app
object Player {
    enum class Lyrics { SEARCHING, FOUND, NONE, OFFLINE }

    private lateinit var app: Context
    private lateinit var saved: SharedPreferences
    private lateinit var finder: LyricsFinder
    private val main = Handler(Looper.getMainLooper())
    private val network = Executors.newSingleThreadExecutor()
    private val pictures = Executors.newSingleThreadExecutor()
    private val watched = ArrayList<Pair<MediaController, MediaController.Callback>>()
    private var current: MediaController? = null
    private var running = false
    private var listening = false
    private var lookup = 0
    private var picture = 0

    val watchers = LinkedHashSet<() -> Unit>()
    val clock = PlaybackClock(::now)
    val colours = ColorFade(::now, ColorPair.DEFAULT)
    var track: Track? = null; private set
    var art: Bitmap? = null; private set
    var timeline: LyricsTimeline? = null; private set
    var lyrics = Lyrics.NONE; private set
    /** The demo song being shown, or -1. */
    var demo = -1; private set
    /** Seconds this song's lyrics are moved; positive shows them sooner. */
    var offset = 0.0; private set

    fun now() = SystemClock.elapsedRealtimeNanos() / 1e9
    val lyricsTime get() = clock.position + offset

    var glow: Boolean
        get() = saved.getBoolean("glow", true)
        set(on) { saved.edit().putBoolean("glow", on).apply(); changed() }

    private val access get() = ComponentName(app, SongAccess::class.java)
    private val manager get() = app.getSystemService(MediaSessionManager::class.java)
    val hasAccess: Boolean
        get() = (Settings.Secure.getString(app.contentResolver, "enabled_notification_listeners") ?: "")
            .split(':').any { ComponentName.unflattenFromString(it) == access }

    fun attach(context: Context) {
        if (::app.isInitialized) return
        app = context.applicationContext
        saved = app.getSharedPreferences("settings", Context.MODE_PRIVATE)
        finder = LyricsFinder(File(app.cacheDir, "lyrics"))
    }

    private val sessionsChanged = MediaSessionManager.OnActiveSessionsChangedListener { watch(it ?: emptyList()) }

    fun start() {
        if (running) return
        running = true
        if (demo >= 0) main.post(demoTick) else listen()
        if (lyrics == Lyrics.OFFLINE) findLyrics()
        changed()
    }

    /** Song access may have been switched on or off while the app stayed open. */
    fun recheck() { if (running && demo < 0 && hasAccess != listening) listen() }

    fun stop() {
        listening = false
        running = false
        main.removeCallbacksAndMessages(null)
        lookup++
        if (lyrics == Lyrics.SEARCHING) lyrics = Lyrics.OFFLINE        // look again next time
        runCatching { manager.removeOnActiveSessionsChangedListener(sessionsChanged) }
        unwatch()
    }

    private fun listen() {
        listening = false
        if (!hasAccess) { unwatch(); show(null, 0.0); changed(); return }
        try {
            manager.removeOnActiveSessionsChangedListener(sessionsChanged)
            manager.addOnActiveSessionsChangedListener(sessionsChanged, access, main)
            watch(manager.getActiveSessions(access))
            listening = true
        } catch (_: SecurityException) {
            show(null, 0.0)                                            // access was switched off a moment ago
        }
    }

    private fun unwatch() {
        watched.forEach { (c, callback) -> c.unregisterCallback(callback) }
        watched.clear()
    }

    private fun watch(controllers: List<MediaController>) {
        if (demo >= 0) return
        unwatch()
        for (c in controllers) {
            val callback = object : MediaController.Callback() {
                override fun onPlaybackStateChanged(state: PlaybackState?) = pick()
                override fun onMetadataChanged(metadata: MediaMetadata?) = pick()
            }
            c.registerCallback(callback, main)
            watched += c to callback
        }
        pick()
    }

    /** Follows the app that is playing; when nothing is, stays with the last one. */
    private fun pick() {
        val all = watched.map { it.first }
        val same = all.firstOrNull { it.sessionToken == current?.sessionToken }
        current = same?.takeIf(::playing) ?: all.firstOrNull(::playing) ?: same ?: all.firstOrNull()
        read()
    }

    private fun playing(c: MediaController) = c.playbackState?.state == PlaybackState.STATE_PLAYING

    private fun read() {
        val c = current
        val m = c?.metadata
        fun text(vararg keys: String) = keys.firstNotNullOfOrNull { m?.getString(it)?.trim()?.ifEmpty { null } } ?: ""
        val title = text(MediaMetadata.METADATA_KEY_TITLE, MediaMetadata.METADATA_KEY_DISPLAY_TITLE)
        if (c == null || m == null || title.isEmpty()) { clock.setPlaying(false); show(null, 0.0); return }
        val artist = text(MediaMetadata.METADATA_KEY_ARTIST, MediaMetadata.METADATA_KEY_ALBUM_ARTIST, MediaMetadata.METADATA_KEY_DISPLAY_SUBTITLE)
        show(Track(title, artist, text(MediaMetadata.METADATA_KEY_ALBUM)), max(0L, m.getLong(MediaMetadata.METADATA_KEY_DURATION)) / 1000.0)

        val state = c.playbackState
        val on = playing(c)
        if (state != null && state.position >= 0) {
            val speed = if (state.playbackSpeed > 0) state.playbackSpeed.toDouble() else 1.0
            val age = if (on && state.lastPositionUpdateTime > 0) max(0L, SystemClock.elapsedRealtime() - state.lastPositionUpdateTime) else 0L
            clock.setPlaying(on)
            clock.report(state.position / 1000.0 + age / 1000.0 * speed, speed)
        } else clock.setPlaying(on)
        loadArt(m)
        changed()
    }

    private fun show(next: Track?, duration: Double) {
        val known = clock.duration
        clock.duration = duration
        if (next == track) {
            // Some apps send the length a moment after the title; it decides which lyrics fit.
            if (next != null && duration > 0 && known <= 0 && lyrics != Lyrics.FOUND) findLyrics()
            return
        }
        track = next
        clock.reset()
        picture++
        art = null
        offset = if (next == null) 0.0 else saved.getFloat("offset " + next.key, 0f).toDouble()
        if (next == null) { colours.to(ColorPair.DEFAULT); timeline = null; lyrics = Lyrics.NONE; lookup++ } else findLyrics()
        changed()
    }

    private fun findLyrics() {
        val song = track ?: return
        val id = ++lookup
        timeline = null
        if (demo >= 0) { finish(id, Demo.lyrics(demo)); return }
        lyrics = Lyrics.SEARCHING
        changed()
        // Players often send a song's details in two or three steps, so wait for them to settle.
        main.postDelayed({
            if (id != lookup) return@postDelayed
            val length = clock.duration
            network.execute {
                val result = runCatching { finder.find(song, length) }
                main.post {
                    if (id != lookup) return@post
                    result.onSuccess { finish(id, it) }.onFailure {
                        lyrics = Lyrics.OFFLINE
                        changed()
                        main.postDelayed({ if (id == lookup) findLyrics() }, 20_000)
                    }
                }
            }
        }, 400)
    }

    private fun finish(id: Int, lrc: String?) {
        if (id != lookup) return
        timeline = LyricsTimeline.fromLrc(lrc, clock.duration)
        lyrics = if (timeline != null) Lyrics.FOUND else Lyrics.NONE
        changed()
    }

    private fun loadArt(m: MediaMetadata) {
        val id = ++picture
        val bitmap = m.getBitmap(MediaMetadata.METADATA_KEY_ALBUM_ART) ?: m.getBitmap(MediaMetadata.METADATA_KEY_ART) ?: m.getBitmap(MediaMetadata.METADATA_KEY_DISPLAY_ICON)
        val link = listOf(MediaMetadata.METADATA_KEY_ALBUM_ART_URI, MediaMetadata.METADATA_KEY_ART_URI, MediaMetadata.METADATA_KEY_DISPLAY_ICON_URI).firstNotNullOfOrNull { m.getString(it) }
        pictures.execute {
            // Pictures on the web are skipped: Afterglow only ever contacts the lyrics service.
            val image = bitmap ?: link?.let(Uri::parse)?.takeIf { it.scheme == "content" }?.let { uri ->
                runCatching { app.contentResolver.openInputStream(uri)?.use(BitmapFactory::decodeStream) }.getOrNull()
            }
            val pair = image?.let(::colours)
            main.post { if (id == picture) setArt(image, pair) }
        }
    }

    private fun setArt(image: Bitmap?, pair: ColorPair?) {
        art = image
        colours.to(pair ?: ColorPair.DEFAULT)
        changed()
    }

    private fun colours(image: Bitmap): ColorPair? = runCatching {
        val soft = if (image.config == Bitmap.Config.HARDWARE) image.copy(Bitmap.Config.ARGB_8888, false) else image
        val small = Bitmap.createScaledBitmap(soft, 64, 64, true)
        Palette.extract(IntArray(64 * 64).also { small.getPixels(it, 0, 64, 0, 0, 64, 64) })
    }.getOrNull()

    // Controls

    fun toggle() {
        if (demo >= 0) { clock.setPlaying(!clock.playing); changed(); return }
        val controls = current?.transportControls ?: return
        if (clock.playing) controls.pause() else controls.play()
    }

    fun skip(by: Int) {
        if (demo >= 0) { playDemo((demo + by + Demo.tracks.size) % Demo.tracks.size); return }
        val controls = current?.transportControls ?: return
        if (by > 0) controls.skipToNext() else controls.skipToPrevious()
    }

    fun seek(to: Double) {
        clock.report(to)
        if (demo < 0) current?.transportControls?.seekTo((to * 1000).toLong())
        changed()
    }

    fun shiftLyrics(by: Double) {
        val song = track ?: return
        offset = ((offset + by) * 10).roundToInt() / 10.0
        if (demo < 0) saved.edit().apply { if (offset == 0.0) remove("offset " + song.key) else putFloat("offset " + song.key, offset.toFloat()) }.apply()
        changed()
    }

    // Demo

    private val demoTick = object : Runnable {
        override fun run() {
            if (demo < 0 || !running) return
            if (clock.position >= Demo.LENGTH - 0.05) skip(1) else main.postDelayed(this, 250)
        }
    }

    fun playDemo(index: Int = 0) {
        runCatching { manager.removeOnActiveSessionsChangedListener(sessionsChanged) }
        listening = false
        unwatch()
        current = null
        demo = index
        show(Demo.tracks[index], Demo.LENGTH)
        val image = Demo.art(index)
        setArt(image, colours(image))
        clock.setPlaying(true)
        main.removeCallbacks(demoTick)
        main.post(demoTick)
    }

    fun endDemo() {
        demo = -1
        clock.setPlaying(false)
        show(null, 0.0)
        if (running) listen()
        changed()
    }

    private fun changed() = watchers.toList().forEach { it() }
}
