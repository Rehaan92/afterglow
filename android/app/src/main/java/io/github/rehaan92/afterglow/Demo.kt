package io.github.rehaan92.afterglow

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Path
import android.graphics.Shader

/** Two made-up songs that show every feature without a music app. */
object Demo {
    const val LENGTH = 48.0
    val tracks = listOf(Track("Paper Lanterns", "The Demo Lights", "Quiet Harbour"), Track("Glass Tide", "Northbound Demo", "Low Water"))
    private val hues = listOf(330.0 to 25.0, 190.0 to 260.0)

    /** Original demo text, written for this app. */
    const val LYRICS = """[00:03.00]Afterglow is warming up the room
[00:07.00]A paper plane goes sailing past the moon
[00:11.50]Every window hums a different tune
[00:16.00]And my heart keeps time beneath the neon
[00:21.00]
[00:28.00]Hold the light a little longer
[00:31.50]You and I and all the colours
[00:35.50]Slowly turning into morning
[00:40.00]"""

    /** The second song has no lyrics on purpose, to show the title card. */
    fun lyrics(index: Int) = if (index == 0) LYRICS else null

    fun art(index: Int): Bitmap {
        val n = 600f
        val (h1, h2) = hues[index]
        val bitmap = Bitmap.createBitmap(600, 600, Bitmap.Config.ARGB_8888)
        val c = Canvas(bitmap)
        val p = Paint(Paint.ANTI_ALIAS_FLAG)
        p.shader = LinearGradient(0f, 0f, n * 0.2f, n, Palette.fromHsv(h1, 0.75, 0.35), Palette.fromHsv(h2, 0.8, 0.95), Shader.TileMode.CLAMP)
        c.drawRect(0f, 0f, n, n, p)
        p.shader = null
        for (i in 6 downTo 0) {
            p.color = Palette.fromHsv(h2, 0.55 - i * 0.05, 1.0)
            p.alpha = if (i == 0) 255 else 33
            c.drawCircle(n / 2, n * 0.44f, 95f + i * 32, p)
        }
        for (i in 0..3) {
            val y = n * (0.62f + i * 0.1f)
            p.color = Palette.fromHsv(h1, 0.8, 0.6 - i * 0.13)
            p.alpha = 217
            c.drawPath(Path().apply { moveTo(0f, n); lineTo(0f, y); cubicTo(n * 0.3f, y - 70 + i * 40, n * 0.6f, y + 80 - i * 30, n, y - 20); lineTo(n, n); close() }, p)
        }
        return bitmap
    }
}
