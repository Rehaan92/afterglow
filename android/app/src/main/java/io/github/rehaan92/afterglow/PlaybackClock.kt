package io.github.rehaan92.afterglow

import kotlin.math.abs
import kotlin.math.exp
import kotlin.math.max
import kotlin.math.min

/**
 * Turns the position reports players send into a smooth song clock, in seconds.
 * Small corrections are blended in; large ones (seeks) jump immediately.
 */
class PlaybackClock(private val now: () -> Double) {
    private var anchorPosition = 0.0
    private var anchorTime = now()
    private var error = 0.0
    private var rate = 1.0

    var playing = false
        private set
    var duration = 0.0

    val position: Double
        get() {
            var p = anchorPosition
            if (playing) {
                val dt = now() - anchorTime
                p += dt * rate + error * exp(-dt / BLEND)
            }
            return max(0.0, if (duration > 0) min(p, duration) else p)
        }

    fun report(position: Double, speed: Double = 1.0) {
        val diff = this.position - position
        error = if (playing && abs(diff) < SNAP) diff else 0.0
        anchorPosition = position
        anchorTime = now()
        rate = if (speed > 0) speed else 1.0
    }

    fun setPlaying(on: Boolean) {
        if (on == playing) return
        val p = position
        playing = on
        reset(p)
    }

    fun reset(position: Double = 0.0) {
        anchorPosition = position
        anchorTime = now()
        error = 0.0
    }

    private companion object {
        const val SNAP = 0.5
        const val BLEND = 0.6
    }
}
