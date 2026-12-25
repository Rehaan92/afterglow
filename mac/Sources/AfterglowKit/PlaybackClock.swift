import Foundation

/// Turns the position reports players send into a smooth song clock, in seconds.
/// Small corrections are blended in; large ones (seeks) jump immediately.
public final class PlaybackClock {
    private let now: () -> Double
    private var anchorPosition = 0.0, anchorTime: Double, error = 0.0
    public private(set) var playing = false
    public var duration = 0.0

    public init(now: @escaping () -> Double) { self.now = now; anchorTime = now() }

    public var position: Double {
        var p = anchorPosition
        if playing { let dt = now() - anchorTime; p += dt + error * exp(-dt / 0.6) }
        return max(0, duration > 0 ? min(p, duration) : p)
    }

    public func report(_ to: Double) {
        let diff = position - to
        error = playing && abs(diff) < 0.5 ? diff : 0
        anchorPosition = to
        anchorTime = now()
    }

    public func setPlaying(_ on: Bool) {
        if on == playing { return }
        let p = position
        playing = on
        reset(p)
    }

    public func reset(_ to: Double = 0) { anchorPosition = to; anchorTime = now(); error = 0 }
}
