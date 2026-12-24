package io.github.rehaan92.afterglow

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Typeface
import android.graphics.drawable.Drawable
import android.os.Build
import android.text.TextPaint
import android.text.TextUtils
import android.text.format.DateFormat
import android.view.View
import java.util.Date
import java.util.Locale
import kotlin.math.min
import kotlin.math.pow

/** Clock at the top, a few big words in the middle, the song at the bottom. */
class LyricsView(context: Context) : View(context) {
    private class Placed(val word: TimedWord, val x: Float, val y: Float, val width: Float, val box: Float, val icon: Drawable?)

    private val dp = resources.displayMetrics.density
    private val heavy: Typeface = if (Build.VERSION.SDK_INT >= 28) Typeface.create(Typeface.SANS_SERIF, 800, false) else Typeface.DEFAULT_BOLD
    /** Outlined with round joints, which makes the letters fatter and softens their corners. */
    private val big = TextPaint(Paint.ANTI_ALIAS_FLAG).apply { typeface = heavy; style = Paint.Style.FILL_AND_STROKE; strokeJoin = Paint.Join.ROUND; letterSpacing = 0.03f }
    private val small = TextPaint(Paint.ANTI_ALIAS_FLAG).apply { textAlign = Paint.Align.CENTER }
    private val fill = Paint(Paint.ANTI_ALIAS_FLAG)

    private var phrase: Phrase? = null
    private var placed = emptyList<Placed>()
    private var size = 0f

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) { phrase = null }

    override fun onDraw(canvas: Canvas) {
        canvas.drawColor(Color.BLACK)
        // Moves everything by a few pixels each minute, so a still clock can't wear the screen.
        val minute = (System.currentTimeMillis() / 60_000).toInt()
        canvas.translate(((minute * 7) % 9 - 4) * dp, ((minute * 5) % 7 - 3) * dp)
        val tall = height > width
        drawClock(canvas, tall)

        val t = Player.lyricsTime
        val lines = Player.timeline
        val index = lines?.find(t) ?: -1
        if (lines != null && index >= 0) {
            val p = lines.phrases[index]
            if (p !== phrase) place(p, tall)
            drawPhrase(canvas, p, t)
        } else {
            contentDescription = null
            if (lines == null) drawTitle(canvas)
        }

        // Only draw as often as something moves.
        when {
            Player.colours.active -> postInvalidateOnAnimation()
            !Player.clock.playing || lines == null -> postInvalidateDelayed(1000)
            index >= 0 -> postInvalidateOnAnimation()
            else -> postInvalidateDelayed(((lines.nextStart(t) - t) * 1000).coerceIn(16.0, 1000.0).toLong())
        }
    }

    private fun drawClock(canvas: Canvas, tall: Boolean) {
        val now = Date()
        val top = if (tall) height * 0.12f else height * 0.13f
        small.color = 0xB3FFFFFF.toInt()
        small.typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
        small.textSize = 16 * dp
        canvas.drawText(android.icu.text.DateFormat.getInstanceForSkeleton("EEEEdMMMM", Locale.getDefault()).format(now), width / 2f, top, small)
        small.color = 0xFFF2F2F2.toInt()
        small.typeface = heavy
        small.textSize = if (tall) width * 0.2f else height * 0.17f
        canvas.drawText(DateFormat.getTimeFormat(context).format(now), width / 2f, top + small.textSize * 0.98f, small)
    }

    private fun drawTitle(canvas: Canvas) {
        val song = Player.track
        val room = width * 0.86f
        val y = height * 0.52f
        small.typeface = heavy
        small.color = Palette.forText(Player.colours.current.a)
        small.textSize = min(width, height) * 0.09f
        canvas.drawText(TextUtils.ellipsize(song?.title ?: "Nothing playing", small, room, TextUtils.TruncateAt.END).toString(), width / 2f, y, small)
        small.typeface = Typeface.DEFAULT
        small.color = 0xCCFFFFFF.toInt()
        small.textSize = 18 * dp
        if (song != null) canvas.drawText(TextUtils.ellipsize(song.artist, small, room, TextUtils.TruncateAt.END).toString(), width / 2f, y + 32 * dp, small)
        val note = when {
            song == null -> "Play a song in any music app"
            Player.lyrics == Player.Lyrics.SEARCHING -> "Looking for lyrics\u2026"
            Player.lyrics == Player.Lyrics.OFFLINE -> "Can't reach the lyrics service. Trying again soon."
            else -> "No timed lyrics for this song"
        }
        small.color = 0x99FFFFFF.toInt()
        small.textSize = 14 * dp
        canvas.drawText(note, width / 2f, y + 62 * dp, small)
        contentDescription = listOfNotNull(song?.title, song?.artist, note).joinToString(", ")
    }

    /** Finds the largest size at which the words fit, then fixes where each one goes. */
    private fun place(p: Phrase, tall: Boolean) {
        phrase = p
        contentDescription = p.words.joinToString("") { (if (it.spaceBefore) " " else "") + it.text }.trim()
        val room = width * 0.9f
        val rowLimit = if (tall) 4 else 2
        val space = height * if (tall) 0.42f else 0.44f
        var s = if (tall) width * 0.2f else height * 0.24f
        while (true) {
            big.textSize = s
            val pad = s * 0.17f
            val rows = ArrayList<MutableList<FloatArray>>()        // x, box width, full width
            var x = 0f
            for (w in p.words) {
                val box = big.measureText(w.text) + pad * 2
                val full = box + if (w.icon != null) s * 0.86f else 0f
                val join = if (w.spaceBefore) 0f else -pad * 1.6f     // Chinese and Japanese words sit close together
                if (rows.isEmpty() || x + join + full > room) { rows += ArrayList<FloatArray>(); x = 0f } else x += join
                rows.last() += floatArrayOf(x, box, full)
                x += full
            }
            val fits = rows.size <= rowLimit && rows.size * s * 1.3f <= space && rows.all { row -> row.all { it[2] <= room } }
            if (!fits && s > 14 * dp) { s *= 0.94f; continue }

            size = s
            val backwards = p.words.any { w -> w.text.any { it in '\u0590'..'\u08FF' || it in '\uFB1D'..'\uFEFC' } }
            val top = height * 0.54f - (rows.size - 1) * s * 1.3f / 2
            val words = p.words.iterator()
            placed = rows.flatMapIndexed { r, row ->
                val length = row.last()[0] + row.last()[2]
                row.map { (left, box, full) ->
                    val w = words.next()
                    val at = if (backwards) length - left - full else left
                    Placed(w, (width - length) / 2 + at, top + r * s * 1.3f, full, box, w.icon?.let { context.getDrawable(PICTURES.getValue(it))!!.mutate() })
                }
            }
            return
        }
    }

    private fun drawPhrase(canvas: Canvas, p: Phrase, t: Double) {
        val color = Palette.forText(Player.colours.current.a)
        val leaving = ((p.end - t) / 0.2).coerceIn(0.0, 1.0).toFloat()
        big.textSize = size
        big.strokeWidth = size * 0.05f
        val middle = (big.fontMetrics.ascent + big.fontMetrics.descent) / 2
        val pad = size * 0.17f
        for (w in placed) {
            val age = ((t - w.word.start + 0.06) / 0.3).coerceIn(0.0, 1.0)
            if (age <= 0) continue
            val ease = 1 - (1 - age).pow(3)
            val back = 1 + 2.4 * (age - 1).pow(3) + 1.4 * (age - 1).pow(2)      // overshoots slightly, then settles
            val shown = min(1.0, age * 2.4).toFloat() * leaving
            // The word being sung sits in a solid box; it fades back to coloured text afterwards.
            val lit = min((t - w.word.start) / 0.08, 1 - (t - w.word.end) / 0.18).coerceIn(0.0, 1.0).toFloat()

            canvas.save()
            canvas.translate(w.x + ((1 - back) * size * 0.35).toFloat(), w.y + ((1 - ease) * size * 0.45).toFloat())
            canvas.scale((1 + 0.26 * (1 - back)).toFloat(), (1 - 0.2 * (1 - ease)).toFloat(), w.width / 2, 0f)
            if (lit > 0) {
                fill.color = color
                fill.alpha = (255 * shown * lit).toInt()
                canvas.drawRoundRect(0f, -size * 0.58f, w.box, size * 0.58f, size * 0.2f, size * 0.2f, fill)
            }
            big.color = Palette.lerp(color, Color.BLACK, lit.toDouble())
            big.alpha = (255 * shown).toInt()
            canvas.drawText(w.word.text, pad, -middle, big)
            w.icon?.let {
                val side = (size * 0.74f).toInt()
                val left = (w.box + size * 0.1f).toInt()
                it.setBounds(left, -side / 2, left + side, side - side / 2)
                it.setTint(color)
                it.alpha = (255 * shown).toInt()
                it.draw(canvas)
            }
            canvas.restore()
        }
    }

    private companion object {
        val PICTURES = mapOf(
            WordIcon.PERSON to R.drawable.word_person, WordIcon.HEART to R.drawable.word_heart, WordIcon.PLANE to R.drawable.word_plane,
            WordIcon.MOON to R.drawable.word_moon, WordIcon.SUN to R.drawable.word_sun, WordIcon.STAR to R.drawable.word_star,
            WordIcon.CLOUD to R.drawable.word_cloud, WordIcon.BOLT to R.drawable.word_bolt, WordIcon.HOME to R.drawable.word_home,
            WordIcon.PHONE to R.drawable.word_phone, WordIcon.CAR to R.drawable.word_car, WordIcon.GLOBE to R.drawable.word_globe,
            WordIcon.CLOCK to R.drawable.word_clock, WordIcon.MAIL to R.drawable.word_mail, WordIcon.LOCK to R.drawable.word_lock,
            WordIcon.EYE to R.drawable.word_eye, WordIcon.MUSIC to R.drawable.word_music, WordIcon.BULB to R.drawable.word_bulb,
        )
    }
}
