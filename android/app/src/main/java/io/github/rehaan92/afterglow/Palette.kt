package io.github.rehaan92.afterglow

import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.atan2
import kotlin.math.cos
import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.roundToInt
import kotlin.math.sin

data class ColorPair(val a: Int, val b: Int) {
    companion object { val DEFAULT = ColorPair(0xFF8B7BFF.toInt(), 0xFF38D6E8.toInt()) }
}

/** Finds two vivid, clearly different colours in a picture. Colours are 0xAARRGGBB. */
object Palette {
    private const val BINS = 36

    fun extract(pixels: IntArray): ColorPair {
        val weight = DoubleArray(BINS); val sinSum = DoubleArray(BINS); val cosSum = DoubleArray(BINS); val satSum = DoubleArray(BINS)
        var total = 0
        for (p in pixels) {
            if (p ushr 24 < 128) continue
            total++
            val (h, s, v) = toHsv(p)
            if (s < 0.18 || v < 0.15) continue
            val w = s * s * v                          // vivid pixels count for more than large dull areas
            val bin = (h / 360 * BINS).toInt() % BINS
            weight[bin] += w
            sinSum[bin] += sin(h * PI / 180) * w
            cosSum[bin] += cos(h * PI / 180) * w
            satSum[bin] += s * w
        }
        val sum = weight.sum()
        if (total == 0 || sum < total * 0.004) return ColorPair(0xFFC9D6FF.toInt(), 0xFF7E8CC4.toInt())    // black-and-white cover

        fun score(b: Int) = weight[b] + 0.5 * (weight[(b + 1) % BINS] + weight[(b + BINS - 1) % BINS])
        fun hue(b: Int) = (atan2(sinSum[b], cosSum[b]) * 180 / PI + 360) % 360
        val used = (0 until BINS).filter { weight[it] > 0 }
        val first = used.maxByOrNull(::score)!!
        val h1 = hue(first); val s1 = satSum[first] / weight[first]
        val second = used.filter { hueDistance(hue(it), h1) >= 35 }.maxByOrNull { score(it) * (0.6 + hueDistance(hue(it), h1) / 180) }
        return if (second != null && score(second) > sum * 0.015) ColorPair(vivid(h1, s1), vivid(hue(second), satSum[second] / weight[second]))
        else ColorPair(vivid(h1, s1), vivid((h1 + 48) % 360, s1))       // single-hue cover: use a neighbouring hue
    }

    private fun vivid(h: Double, s: Double) = fromHsv(h, (s * 1.15).coerceIn(0.62, 0.95), 1.0)

    fun hueDistance(a: Double, b: Double): Double { val d = abs(a - b) % 360; return if (d > 180) 360 - d else d }

    /** Lightens a colour until it reads well on black (and black reads well on it). */
    fun forText(color: Int): Int {
        var c = color
        repeat(20) { if (luminance(c) < 0.30) c = lerp(c, -1, 0.08) }
        return c
    }

    fun luminance(c: Int): Double {
        fun lin(v: Int): Double { val x = v / 255.0; return if (x <= 0.04045) x / 12.92 else ((x + 0.055) / 1.055).pow(2.4) }
        return 0.2126 * lin(c shr 16 and 255) + 0.7152 * lin(c shr 8 and 255) + 0.0722 * lin(c and 255)
    }

    fun lerp(a: Int, b: Int, t: Double): Int {
        fun mix(shift: Int): Int { val x = a shr shift and 255; return (x + ((b shr shift and 255) - x) * t).roundToInt() shl shift }
        return (0xFF shl 24) or mix(16) or mix(8) or mix(0)
    }

    fun toHsv(c: Int): Triple<Double, Double, Double> {
        val r = (c shr 16 and 255) / 255.0; val g = (c shr 8 and 255) / 255.0; val b = (c and 255) / 255.0
        val hi = max(r, max(g, b)); val lo = min(r, min(g, b)); val d = hi - lo
        val h = when { d == 0.0 -> 0.0; hi == r -> 60 * ((g - b) / d % 6); hi == g -> 60 * ((b - r) / d + 2); else -> 60 * ((r - g) / d + 4) }
        return Triple((h + 360) % 360, if (hi == 0.0) 0.0 else d / hi, hi)
    }

    fun fromHsv(h: Double, s: Double, v: Double): Int {
        fun f(n: Double): Int { val k = (n + h / 60) % 6; return ((v - v * s * max(0.0, min(k, min(4 - k, 1.0)))) * 255).roundToInt() }
        return (0xFF shl 24) or (f(5.0) shl 16) or (f(3.0) shl 8) or f(1.0)
    }
}

/** A colour pair that glides to its next value over a second. */
class ColorFade(private val now: () -> Double, initial: ColorPair) {
    private var from = initial
    private var to = initial
    private var start = Double.NEGATIVE_INFINITY

    val target get() = to
    val active get() = now() - start < 1
    val current: ColorPair
        get() {
            val x = (now() - start).coerceIn(0.0, 1.0)
            val t = x * x * (3 - 2 * x)
            return ColorPair(Palette.lerp(from.a, to.a, t), Palette.lerp(from.b, to.b, t))
        }

    fun to(next: ColorPair) {
        if (next == to) return
        from = current
        to = next
        start = now()
    }
}
