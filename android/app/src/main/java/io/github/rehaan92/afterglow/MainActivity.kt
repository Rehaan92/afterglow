package io.github.rehaan92.afterglow

import android.app.Activity
import android.app.AlertDialog
import android.content.ComponentName
import android.content.Intent
import android.content.res.ColorStateList
import android.content.res.Configuration
import android.graphics.Bitmap
import android.graphics.Color
import android.graphics.Outline
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.RippleDrawable
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import android.text.TextUtils
import android.view.Gravity
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.view.ViewOutlineProvider
import android.view.WindowManager
import android.widget.FrameLayout
import android.widget.ImageButton
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.SeekBar
import android.widget.TextView
import android.window.OnBackInvokedCallback
import android.window.OnBackInvokedDispatcher
import java.util.Locale

/** One screen with three faces: first-time setup, the player, and the lyrics view. */
class MainActivity : Activity() {
    private val main = Handler(Looper.getMainLooper())
    private val dp by lazy { resources.displayMetrics.density }
    private fun px(v: Int) = (v * dp).toInt()

    private lateinit var setup: View
    private lateinit var player: View
    private lateinit var stage: FrameLayout
    private lateinit var words: LyricsView
    private lateinit var glow: GlowView
    private lateinit var controls: LinearLayout
    private lateinit var cover: ImageView
    private lateinit var title: TextView
    private lateinit var artist: TextView
    private lateinit var elapsed: TextView
    private lateinit var length: TextView
    private lateinit var shift: TextView
    private lateinit var bar: SeekBar
    private val playButtons = ArrayList<ImageButton>()
    private var shownArt: Bitmap? = null
    private var dragging = false
    private var lyricsOpen = false

    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        Player.attach(this)
        lyricsOpen = state?.getBoolean("lyrics") ?: false
        if (Build.VERSION.SDK_INT >= 28) window.attributes = window.attributes.apply { layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES }

        setup = buildSetup()
        player = buildPlayer()
        words = LyricsView(this).apply { setOnClickListener { showControls(controls.visibility != View.VISIBLE) } }
        controls = buildLyricsControls()
        stage = FrameLayout(this).apply {
            addView(words, MATCH_PARENT, MATCH_PARENT)
            addView(controls, FrameLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT, Gravity.BOTTOM))
        }
        glow = GlowView(this)
        val safe = listOf(setup, player, controls)
        setContentView(FrameLayout(this).apply {
            for (v in listOf(setup, player, stage, glow)) addView(v, MATCH_PARENT, MATCH_PARENT)
            // Keeps buttons and text clear of the camera and the system bars; the glow and lyrics use the whole screen.
            setOnApplyWindowInsetsListener { _, i ->
                @Suppress("DEPRECATION")
                safe.forEach { it.setPadding(i.systemWindowInsetLeft + px(24), i.systemWindowInsetTop + px(20), i.systemWindowInsetRight + px(24), i.systemWindowInsetBottom + px(20)) }
                i
            }
        })
        openLyrics(lyricsOpen)
    }

    override fun onSaveInstanceState(out: Bundle) { super.onSaveInstanceState(out); out.putBoolean("lyrics", lyricsOpen) }

    override fun onStart() {
        super.onStart()
        Player.watchers += refresh
        Player.start()
        main.post(tick)
    }

    override fun onResume() { super.onResume(); Player.recheck() }

    override fun onStop() {
        super.onStop()
        Player.watchers -= refresh
        main.removeCallbacksAndMessages(null)
        // Turning the phone replaces this screen at once, and the new one keeps listening.
        if (!isChangingConfigurations) Player.stop()
    }

    /** Leaves the lyrics, then the demo. */
    private fun goBack() = if (lyricsOpen) openLyrics(false) else Player.endDemo()
    private val hasBack get() = lyricsOpen || Player.demo >= 0

    @Deprecated("Deprecated in Java")
    @Suppress("DEPRECATION")
    override fun onBackPressed() { if (hasBack) goBack() else super.onBackPressed() }       // up to Android 12

    // From Android 13 the app says beforehand whether it wants Back, so that the phone can show where the gesture leads.
    private var backWatched = false
    private val backCallback: Any? = if (Build.VERSION.SDK_INT >= 33) OnBackInvokedCallback { goBack() } else null

    private fun watchBack() {
        if (Build.VERSION.SDK_INT < 33 || backWatched == hasBack) return
        backWatched = hasBack
        val callback = backCallback as OnBackInvokedCallback
        if (backWatched) onBackInvokedDispatcher.registerOnBackInvokedCallback(OnBackInvokedDispatcher.PRIORITY_DEFAULT, callback)
        else onBackInvokedDispatcher.unregisterOnBackInvokedCallback(callback)
    }

    // What is on screen

    private val refresh: () -> Unit = {
        val song = Player.track
        val ready = Player.demo >= 0 || Player.hasAccess
        setup.visibility = if (ready) View.GONE else View.VISIBLE
        player.visibility = if (ready && !lyricsOpen) View.VISIBLE else View.GONE
        if (!ready && lyricsOpen) openLyrics(false)
        watchBack()
        title.text = song?.title ?: "Nothing playing"
        artist.text = song?.artist ?: "Play a song in any music app"
        if (Player.art !== shownArt || cover.drawable == null) {
            shownArt = Player.art
            if (shownArt != null) { cover.setImageBitmap(shownArt); cover.scaleType = ImageView.ScaleType.CENTER_CROP; cover.imageTintList = null }
            else { cover.setImageResource(R.drawable.word_music); cover.scaleType = ImageView.ScaleType.CENTER_INSIDE; cover.imageTintList = ColorStateList.valueOf(0x66FFFFFF) }
        }
        for (b in playButtons) {
            b.setImageResource(if (Player.clock.playing) R.drawable.ui_pause else R.drawable.ui_play)
            b.contentDescription = if (Player.clock.playing) "Pause" else "Play"
        }
        shift.text = String.format(Locale.getDefault(), "%+.1f s", Player.offset)
        val tint = ColorStateList.valueOf(Palette.forText((Player.art?.let { Player.colours.target } ?: ColorPair.DEFAULT).a))
        bar.progressTintList = tint
        bar.thumbTintList = tint
        showTime()
        words.invalidate()
        glow.invalidate()
    }

    private val tick = object : Runnable { override fun run() { showTime(); main.postDelayed(this, 500) } }

    private fun showTime() {
        val known = Player.clock.duration > 0
        bar.isEnabled = known
        if (!dragging) {
            bar.progress = if (known) (Player.clock.position / Player.clock.duration * 1000).toInt() else 0
            elapsed.text = if (Player.track == null) "" else time(Player.clock.position)
        }
        length.text = if (known) time(Player.clock.duration) else ""
    }

    private fun time(s: Double) = s.toInt().let { String.format(Locale.getDefault(), "%d:%02d", it / 60, it % 60) }

    private fun openLyrics(open: Boolean) {
        lyricsOpen = open
        stage.visibility = if (open) View.VISIBLE else View.GONE
        if (open) window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON) else window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        val full = View.SYSTEM_UI_FLAG_FULLSCREEN or View.SYSTEM_UI_FLAG_HIDE_NAVIGATION or View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY
        @Suppress("DEPRECATION")
        window.decorView.systemUiVisibility = View.SYSTEM_UI_FLAG_LAYOUT_STABLE or View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN or View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION or if (open) full else 0
        showControls(open)
        refresh()
    }

    private val hideControls = Runnable { showControls(false) }

    private fun showControls(on: Boolean) {
        controls.visibility = if (on) View.VISIBLE else View.GONE
        main.removeCallbacks(hideControls)
        if (on) main.postDelayed(hideControls, 5000)
    }

    // Building the views

    private fun buildSetup() = ScrollView(this).apply {
        isFillViewport = true
        clipToPadding = false
        addView(column().apply {
            gravity = Gravity.CENTER
            addView(text("Afterglow", 32f, bold = true))
            addView(text("Your music as light and lyrics", 17f, 0xCCFFFFFF.toInt()), gap(6))
            addView(text("To see which song is playing, Afterglow needs what Android calls notification access. It is only used for the song: Afterglow doesn't read your notifications.", 16f, 0xCCFFFFFF.toInt()), gap(28))
            addView(text("To find the lyrics, Afterglow sends the song's title, artist, album and length to lrclib.net. Nothing else leaves your phone.", 16f, 0xCCFFFFFF.toInt()), gap(14))
            addView(pill("Turn on access", main = true) { openAccessSettings() }, gap(24))
            addView(pill("Try the demo first") { Player.playDemo() }, gap(12))
            addView(pill("Privacy policy") { open(privacyPolicy) }, gap(12))
            if (Build.VERSION.SDK_INT >= 33) {
                addView(text("If Android says this is a restricted setting, open App info, tap the three dots at the top, choose \u201CAllow restricted settings\u201D, then try again.", 14f, 0xB3FFFFFF.toInt()), gap(32))
                addView(pill("Open App info") { open(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.fromParts("package", packageName, null))) }, gap(12))
            }
        }, FrameLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT, Gravity.CENTER))
    }

    private fun buildPlayer(): View {
        cover = ImageView(this).apply {
            contentDescription = "Album cover"
            setBackgroundColor(0xFF1C1A24.toInt())
            clipToOutline = true
            outlineProvider = object : ViewOutlineProvider() { override fun getOutline(v: View, o: Outline) = o.setRoundRect(0, 0, v.width, v.height, 20 * dp) }
        }
        title = text("", 24f, bold = true).apply { maxLines = 2; ellipsize = TextUtils.TruncateAt.END }
        artist = text("", 17f, 0xCCFFFFFF.toInt()).apply { maxLines = 1; ellipsize = TextUtils.TruncateAt.END }
        elapsed = text("", 13f, 0xB3FFFFFF.toInt())
        length = text("", 13f, 0xB3FFFFFF.toInt())
        bar = SeekBar(this).apply {
            max = 1000
            contentDescription = "Position in the song"
            setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
                override fun onProgressChanged(b: SeekBar, value: Int, byUser: Boolean) {
                    if (!byUser) return
                    elapsed.text = time(value / 1000.0 * Player.clock.duration)
                    if (!dragging) Player.seek(value / 1000.0 * Player.clock.duration)      // moved with a keyboard or screen reader
                }
                override fun onStartTrackingTouch(b: SeekBar) { dragging = true }
                override fun onStopTrackingTouch(b: SeekBar) { dragging = false; Player.seek(b.progress / 1000.0 * Player.clock.duration) }
            })
        }
        val wide = resources.configuration.orientation == Configuration.ORIENTATION_LANDSCAPE
        val details = column().apply {
            gravity = Gravity.CENTER
            addView(title)
            addView(artist, gap(4))
            addView(bar, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = px(if (wide) 8 else 20) })
            addView(row().apply {
                addView(elapsed)
                addView(View(context), LinearLayout.LayoutParams(0, 1, 1f))
                addView(length)
            }, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { marginStart = px(16); marginEnd = px(16) })
            addView(transport(large = true), gap(if (wide) 8 else 20))
            addView(row().apply {
                addView(pill("Lyrics", main = true) { openLyrics(true) })
                addView(round(R.drawable.ui_options, "Options", 48) { showOptions() }, LinearLayout.LayoutParams(px(48), px(48)).apply { marginStart = px(12) })
            }, gap(if (wide) 10 else 22))
        }
        // A square that takes whatever room the text and buttons leave.
        val frame = object : FrameLayout(this) {
            override fun onMeasure(w: Int, h: Int) {
                super.onMeasure(w, h)
                val side = minOf(measuredWidth, measuredHeight, px(420))
                cover.measure(MeasureSpec.makeMeasureSpec(side, MeasureSpec.EXACTLY), MeasureSpec.makeMeasureSpec(side, MeasureSpec.EXACTLY))
            }
        }.apply { addView(cover, FrameLayout.LayoutParams(MATCH_PARENT, MATCH_PARENT, Gravity.CENTER)) }
        return LinearLayout(this).apply {
            gravity = Gravity.CENTER
            if (wide) {
                addView(frame, LinearLayout.LayoutParams(0, MATCH_PARENT, 1f).apply { marginEnd = px(24) })
                addView(details, LinearLayout.LayoutParams(0, WRAP_CONTENT, 1.2f))
            } else {
                orientation = LinearLayout.VERTICAL
                addView(frame, LinearLayout.LayoutParams(MATCH_PARENT, 0, 1f).apply { bottomMargin = px(24); topMargin = px(24) })
                addView(details, LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT))
            }
        }
    }

    private fun buildLyricsControls() = column().apply {
        gravity = Gravity.CENTER
        // On its side the phone has little height, so everything goes into one row.
        val wide = resources.configuration.orientation == Configuration.ORIENTATION_LANDSCAPE
        if (wide) orientation = LinearLayout.HORIZONTAL
        shift = text("", 15f)
        addView(transport(large = false))
        addView(row().apply {
            addView(pill("Sooner") { Player.shiftLyrics(0.1); showControls(true) }.apply { contentDescription = "Show lyrics sooner" })
            addView(shift, LinearLayout.LayoutParams(px(60), WRAP_CONTENT))
            addView(pill("Later") { Player.shiftLyrics(-0.1); showControls(true) }.apply { contentDescription = "Show lyrics later" })
            addView(pill("Close") { openLyrics(false) }, LinearLayout.LayoutParams(WRAP_CONTENT, px(48)).apply { marginStart = px(8) })
        }, if (wide) LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT).apply { marginStart = px(24) } else gap(12))
    }

    private fun transport(large: Boolean) = row().apply {
        val side = if (large) 60 else 48
        val middle = if (large) 76 else 56
        fun add(icon: Int, name: String, size: Int, action: () -> Unit) = round(icon, name, size) { action(); if (lyricsOpen) showControls(true) }
            .also { addView(it, LinearLayout.LayoutParams(px(size), px(size)).apply { marginStart = px(8); marginEnd = px(8) }) }
        add(R.drawable.ui_previous, "Previous song", side) { Player.skip(-1) }
        playButtons += add(R.drawable.ui_play, "Play", middle) { Player.toggle() }
        add(R.drawable.ui_next, "Next song", side) { Player.skip(1) }
    }

    private fun showOptions() {
        val demo = Player.demo >= 0
        val items = listOf(
            (if (Player.glow) "Turn edge glow off" else "Turn edge glow on") to { Player.glow = !Player.glow },
            (if (demo) "Leave the demo" else "Play the demo") to { if (demo) Player.endDemo() else Player.playDemo() },
            "Song access settings" to { openAccessSettings() },
            "About Afterglow" to { showAbout() },
        )
        AlertDialog.Builder(this).setTitle("Options").setItems(items.map { it.first }.toTypedArray()) { _, i -> items[i].second() }.show()
    }

    private fun showAbout() {
        val version = packageManager.getPackageInfo(packageName, 0).versionName
        AlertDialog.Builder(this).setTitle("Afterglow $version")
            .setMessage("Free and open source under the MIT licence.\n\nTo find lyrics, Afterglow sends the song's title, artist, album and length to lrclib.net. Nothing else leaves your phone.")
            .setPositiveButton("Close", null)
            .setNegativeButton("Privacy policy") { _, _ -> open(privacyPolicy) }
            .setNeutralButton("Project page") { _, _ -> open(Intent(Intent.ACTION_VIEW, Uri.parse("https://github.com/Rehaan92/afterglow"))) }
            .show()
    }

    private val privacyPolicy get() = Intent(Intent.ACTION_VIEW, Uri.parse("https://github.com/Rehaan92/afterglow/blob/main/PRIVACY.md"))

    private fun openAccessSettings() {
        val list = Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS)
        if (Build.VERSION.SDK_INT >= 30) {
            val own = Intent(Settings.ACTION_NOTIFICATION_LISTENER_DETAIL_SETTINGS)
                .putExtra(Settings.EXTRA_NOTIFICATION_LISTENER_COMPONENT_NAME, ComponentName(this, SongAccess::class.java).flattenToString())
            if (open(own)) return
        }
        open(list)
    }

    /** Some phones leave out a settings page, so a missing one must not crash the app. */
    private fun open(intent: Intent) = runCatching { startActivity(intent) }.isSuccess

    private fun column() = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
    private fun row() = LinearLayout(this).apply { gravity = Gravity.CENTER }
    private fun gap(top: Int) = LinearLayout.LayoutParams(WRAP_CONTENT, WRAP_CONTENT).apply { topMargin = px(top) }

    private fun text(s: String, size: Float, color: Int = Color.WHITE, bold: Boolean = false) = TextView(this).apply {
        text = s; textSize = size; gravity = Gravity.CENTER
        setTextColor(color)
        if (bold) typeface = Typeface.DEFAULT_BOLD
    }

    private fun surface(main: Boolean) = RippleDrawable(ColorStateList.valueOf(0x40FFFFFF),
        GradientDrawable().apply { cornerRadius = 100 * dp; setColor(if (main) 0xFFF2F2F2.toInt() else 0xFF2C2A33.toInt()) }, null)

    private fun pill(label: String, main: Boolean = false, action: () -> Unit) = text(label, 16f, if (main) 0xFF0D0C12.toInt() else Color.WHITE).apply {
        typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
        background = surface(main)
        minHeight = px(48)
        setPadding(px(if (main) 22 else 16), 0, px(if (main) 22 else 16), 0)
        maxLines = 1
        isFocusable = true
        accessibilityDelegate = object : View.AccessibilityDelegate() {
            override fun onInitializeAccessibilityNodeInfo(host: View, info: android.view.accessibility.AccessibilityNodeInfo) {
                super.onInitializeAccessibilityNodeInfo(host, info)
                info.className = "android.widget.Button"
            }
        }
        setOnClickListener { action() }
    }

    private fun round(icon: Int, name: String, size: Int, action: () -> Unit) = ImageButton(this).apply {
        setImageResource(icon)
        contentDescription = name
        background = surface(false)
        scaleType = ImageView.ScaleType.FIT_CENTER
        px(size * 3 / 10).let { setPadding(it, it, it, it) }
        setOnClickListener { action() }
    }
}
