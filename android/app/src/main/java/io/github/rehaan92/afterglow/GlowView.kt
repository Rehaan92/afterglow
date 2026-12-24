package io.github.rehaan92.afterglow

import android.animation.ValueAnimator
import android.content.Context
import android.graphics.Canvas
import android.graphics.Matrix
import android.graphics.Paint
import android.graphics.SweepGradient
import android.os.Build
import android.view.RoundedCorner
import android.view.View
import kotlin.math.PI
import kotlin.math.min
import kotlin.math.sin

/** Light around the edge of the screen in the album's two colours. It breathes slowly while music plays. */
class GlowView(context: Context) : View(context) {
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE }
    private val turn = Matrix()
    private val dp = resources.displayMetrics.density
    private var shader: SweepGradient? = null
    private var pair: ColorPair? = null
    private var level = 0f
    private var last = 0.0
    private var corner = 26 * dp

    init { importantForAccessibility = IMPORTANT_FOR_ACCESSIBILITY_NO }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) { shader = null }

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
            shader = SweepGradient(width / 2f, height / 2f, intArrayOf(colours.a, colours.b, colours.a, colours.b, colours.a), null)
        }
        val moving = ValueAnimator.areAnimatorsEnabled()                  // respects the phone's "remove animations" setting
        turn.setRotate(if (moving) (now * 14 % 360).toFloat() else 0f, width / 2f, height / 2f)
        shader!!.setLocalMatrix(turn)
        paint.shader = shader
        val breath = if (moving) 0.5f + 0.5f * sin(now * 2 * PI / 3.2).toFloat() else 0.6f

        // Many wide, faint outlines on top of each other fall off like real light.
        val reach = min(width, height) * (0.13f + 0.05f * breath)
        for (i in 1..LAYERS) {
            val f = i / LAYERS.toFloat()
            outline(canvas, reach * f * f * 2, (0.075f + 0.035f * breath) * level)
        }
        outline(canvas, 5 * dp, (0.65f + 0.35f * breath) * level)
        if (moving || Player.colours.active || level != target) postInvalidateOnAnimation()
    }

    private fun outline(canvas: Canvas, width: Float, alpha: Float) {
        paint.strokeWidth = width
        paint.alpha = (alpha * 255).toInt().coerceIn(0, 255)
        canvas.drawRoundRect(0f, 0f, this.width.toFloat(), this.height.toFloat(), corner, corner, paint)
    }

    private companion object { const val LAYERS = 18 }
}
