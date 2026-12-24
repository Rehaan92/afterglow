package io.github.rehaan92.afterglow

import android.animation.ValueAnimator
import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.LinearGradient
import android.graphics.Matrix
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.Shader
import android.os.Build
import android.view.RoundedCorner
import android.view.View
import java.nio.ByteBuffer
import kotlin.math.PI
import kotlin.math.hypot
import kotlin.math.max
import kotlin.math.min
import kotlin.math.sin

/** Light around the edge of the screen in the album's two colours. It breathes slowly while music plays. */
class GlowView(context: Context) : View(context) {
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG or Paint.DITHER_FLAG)
    private val turn = Matrix()
    private val all = RectF()
    private val dp = resources.displayMetrics.density
    private var shader: LinearGradient? = null
    private var pair: ColorPair? = null
    /** How strong the light is at each place: once close to the edge, once reaching further in. */
    private var near: Bitmap? = null
    private var far: Bitmap? = null
    private var level = 0f
    private var last = 0.0
    private var corner = 26 * dp

    init { importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_NO }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) { shader = null; near = null; far = null; all.set(0f, 0f, w.toFloat(), h.toFloat()) }

    override fun onAttachedToWindow() {
        super.onAttachedToWindow()
        if (Build.VERSION.SDK_INT >= 31) rootWindowInsets?.getRoundedCorner(RoundedCorner.POSITION_TOP_LEFT)?.let { corner = it.radius.toFloat() }
    }

    override fun onDraw(canvas: Canvas) {
        val now = Player.now()
        val step = min(0.1, now - last)
        last = now
        val target = if (Player.glow && Player.clock.playing) 1f else 0f
        level += (target - level) * min(1.0, step * 3).toFloat()
        if (target == 0f && level < 0.01f) { level = 0f; return }       // nothing to draw, and no more frames until something changes

        val colours = Player.colours.current
        if (shader == null || colours != pair) {
            pair = colours
            val r = hypot(width / 2f, height / 2f)
            shader = LinearGradient(-r, 0f, r, 0f, colours.a, colours.b, Shader.TileMode.CLAMP)
        }
        if (near == null) { near = falloff(min(width, height) * 0.13f); far = falloff(min(width, height) * 0.30f) }
        val moving = ValueAnimator.areAnimatorsEnabled()                  // respects the phone's "remove animations" setting
        turn.setRotate(if (moving) (now * 14 % 360).toFloat() else 35f)
        turn.postTranslate(width / 2f, height / 2f)
        shader!!.setLocalMatrix(turn)
        paint.shader = shader
        val breath = if (moving) 0.5f + 0.5f * sin(now * 2 * PI / 3.2).toFloat() else 0.6f

        paint.style = Paint.Style.FILL
        paint.alpha = ((0.40f + 0.32f * breath) * level * 255).toInt()
        canvas.drawBitmap(far!!, null, all, paint)
        paint.alpha = ((0.55f + 0.25f * breath) * level * 255).toInt()
        canvas.drawBitmap(near!!, null, all, paint)
        paint.style = Paint.Style.STROKE
        paint.strokeWidth = 5 * dp
        paint.alpha = ((0.65f + 0.35f * breath) * level * 255).toInt()
        canvas.drawRoundRect(all, corner, corner, paint)
        if (moving || Player.colours.active || level != target) postInvalidateOnAnimation()
    }

    /** A quarter-size picture of the light's strength. It is smooth, so nobody can tell, and it is only worked out once per screen size. */
    private fun falloff(reach: Float): Bitmap {
        val w = max(1, width / SCALE)
        val h = max(1, height / SCALE)
        val picture = Bitmap.createBitmap(w, h, Bitmap.Config.ALPHA_8)
        val bytes = ByteArray(picture.rowBytes * h)
        val halfW = width / 2f
        val halfH = height / 2f
        val round = max(corner, reach * 0.6f)
        for (y in 0 until h) for (x in 0 until w) {
            // Distance to the edge of a rounded rectangle
            val qx = kotlin.math.abs((x + 0.5f) * width / w - halfW) - halfW + round
            val qy = kotlin.math.abs((y + 0.5f) * height / h - halfH) - halfH + round
            val inside = -(hypot(max(qx, 0f), max(qy, 0f)) + min(max(qx, qy), 0f) - round)
            val f = (1 - inside / reach).coerceIn(0f, 1f)
            // The noise is less than one step of brightness; it breaks up bands in the faint part.
            bytes[y * picture.rowBytes + x] = (f * f * f * 255 + ((x * 7 + y * 13) % 16) / 16f).toInt().coerceIn(0, 255).toByte()
        }
        picture.copyPixelsFromBuffer(ByteBuffer.wrap(bytes))
        return picture
    }

    private companion object { const val SCALE = 4 }
}
