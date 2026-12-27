import AppKit
import CoreAudio

/// Listens to what the Mac plays, never to the microphone, and says how strong the bass is and how loud each note is. Nothing is kept or sent.
/// It needs macOS 14.4 and the person's permission; without them the light moves gently by itself.
public final class Sound {
    public enum State { case off, tooOld, silent, hearing }
    public static let shared = Sound()

    /// A steady made-up beat, for the demo.
    var demo = false { didSet { if demo != oldValue { arrange() } } }
    /// The person wants the real sound to be followed.
    var allowed = false { didSet { if allowed != oldValue { arrange() } } }
    private var listeners = Set<ObjectIdentifier>()
    private var tap: AnyObject?, meter = BassMeter(), opened = 0.0
    fileprivate let tail = SoundTail()
    private let queue = DispatchQueue(label: "afterglow.sound", qos: .userInteractive)

    static var possible: Bool { if #available(macOS 14.4, *) { return true }; return false }
    /// Something other than silence was heard a moment ago.
    var hearing: Bool { Player.now() - tail.loud < 2.5 }
    /// The real sound is used now.
    fileprivate var real: Bool { !demo && tap != nil && (hearing || Player.now() - opened < 1.5) }
    public var state: State { !Self.possible ? .tooOld : !allowed ? .off : hearing ? .hearing : .silent }

    /// One user of the sound. Each keeps a level of its own, so that the light and the lyrics don't take beats from each other.
    final class Listener {
        private let sound: Sound
        private var level = 0.0, on = false
        init(_ sound: Sound = .shared) { self.sound = sound }
        deinit { sound.listeners.remove(ObjectIdentifier(self)) }
        func start() { if !on { on = true; sound.listeners.insert(ObjectIdentifier(self)); sound.arrange() } }
        func stop() { if on { on = false; level = 0; sound.listeners.remove(ObjectIdentifier(self)); sound.arrange() } }

        /// Called once per frame: fast up, slow down.
        func next(_ dt: Double) -> Double {
            let goal = !on ? 0 : sound.demo ? Self.beat() : sound.real ? sound.tail.bass(ObjectIdentifier(self)) : Self.gentle()
            level += (goal - level) * (1 - exp(-dt / (goal > level ? 0.012 : 0.28)))
            return level
        }
        private static func beat() -> Double { (Player.now() * 100 / 60).truncatingRemainder(dividingBy: 1) < 0.08 ? 1 : 0.12 }
        /// A slow breath, when the real sound can't be heard
        private static func gentle() -> Double { 0.14 + 0.62 * pow(0.5 + 0.5 * sin(Player.now() * 2 * .pi / 2.6), 4) }
    }

    func spectrum() -> Spectrum { Spectrum(self) }

    private func arrange() {
        let wanted = allowed && !demo && !listeners.isEmpty
        if wanted == (tap != nil) { return }
        if #available(macOS 14.4, *), wanted {
            opened = Player.now()
            let t = Tap(queue) { [weak self] samples, rate in
                guard let self else { return }
                self.tail.hear(samples, rate, self.meter.process(samples, rate))
            }
            t.changed = { [weak self] in self?.restart() }
            tap = t
            t.open()
        } else if #available(macOS 14.4, *) { (tap as? Tap)?.close(); tap = nil }
    }

    /// After the person has plugged in headphones, or the Mac has slept.
    func restart() {
        guard #available(macOS 14.4, *), tap != nil else { return }
        (tap as? Tap)?.close()
        tap = nil
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.4) { [weak self] in self?.arrange() }
    }
}

/// Hears a copy of all sound that goes to the speakers.
@available(macOS 14.4, *)
private final class Tap {
    private let queue: DispatchQueue, hear: ([Float], Double) -> Void
    private var tap = AudioObjectID(kAudioObjectUnknown), device = AudioObjectID(kAudioObjectUnknown), proc: AudioDeviceIOProcID?, watching: AudioObjectPropertyListenerBlock?
    var changed: () -> Void = {}

    init(_ queue: DispatchQueue, _ hear: @escaping ([Float], Double) -> Void) { self.queue = queue; self.hear = hear }

    private static var output = AudioObjectPropertyAddress(mSelector: kAudioHardwarePropertyDefaultOutputDevice, mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain)

    private static func outputName() -> String? {
        var id = AudioObjectID(kAudioObjectUnknown), size = UInt32(MemoryLayout<AudioObjectID>.size)
        guard AudioObjectGetPropertyData(AudioObjectID(kAudioObjectSystemObject), &output, 0, nil, &size, &id) == noErr else { return nil }
        var at = AudioObjectPropertyAddress(mSelector: kAudioDevicePropertyDeviceUID, mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain), name: Unmanaged<CFString>?
        size = UInt32(MemoryLayout<Unmanaged<CFString>?>.size)
        guard AudioObjectGetPropertyData(id, &at, 0, nil, &size, &name) == noErr else { return nil }
        return name?.takeRetainedValue() as String?
    }

    func open() {
        let block: AudioObjectPropertyListenerBlock = { [weak self] _, _ in self?.changed() }
        AudioObjectAddPropertyListenerBlock(AudioObjectID(kAudioObjectSystemObject), &Self.output, .main, block)
        watching = block
        // macOS may ask the person now, and waits for the answer meanwhile.
        queue.async { [weak self] in self?.start() }
    }

    private func start() {
        let about = CATapDescription(stereoGlobalTapButExcludeProcesses: [])
        about.uuid = UUID(); about.name = "Afterglow"; about.isPrivate = true; about.muteBehavior = .unmuted
        guard AudioHardwareCreateProcessTap(about, &tap) == noErr, let speakers = Self.outputName() else { NSLog("Afterglow: the sound can't be followed"); return }
        var at = AudioObjectPropertyAddress(mSelector: kAudioTapPropertyFormat, mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain), format = AudioStreamBasicDescription(), size = UInt32(MemoryLayout<AudioStreamBasicDescription>.size)
        guard AudioObjectGetPropertyData(tap, &at, 0, nil, &size, &format) == noErr, format.mSampleRate > 0 else { return }
        let together: [String: Any] = [
            kAudioAggregateDeviceNameKey: "Afterglow", kAudioAggregateDeviceUIDKey: "afterglow-" + UUID().uuidString, kAudioAggregateDeviceMainSubDeviceKey: speakers,
            kAudioAggregateDeviceIsPrivateKey: true, kAudioAggregateDeviceIsStackedKey: false, kAudioAggregateDeviceTapAutoStartKey: true,
            kAudioAggregateDeviceSubDeviceListKey: [[kAudioSubDeviceUIDKey: speakers]],
            kAudioAggregateDeviceTapListKey: [[kAudioSubTapDriftCompensationKey: true, kAudioSubTapUIDKey: about.uuid.uuidString]],
        ]
        guard AudioHardwareCreateAggregateDevice(together as CFDictionary, &device) == noErr else { return }
        let rate = format.mSampleRate, hear = self.hear
        let made = AudioDeviceCreateIOProcIDWithBlock(&proc, device, queue) { _, input, _, _, _ in
            let all = UnsafeMutableAudioBufferListPointer(UnsafeMutablePointer(mutating: input))
            guard let first = all.first, first.mNumberChannels > 0 else { return }
            let count = Int(first.mDataByteSize) / 4 / Int(first.mNumberChannels)
            var mono = [Float](repeating: 0, count: count), channels: Float = 0
            for b in all {
                guard let p = b.mData?.assumingMemoryBound(to: Float.self) else { continue }
                let n = Int(b.mNumberChannels)
                channels += Float(n)
                for i in 0..<min(count, Int(b.mDataByteSize) / 4 / max(1, n)) { for c in 0..<n { mono[i] += p[i * n + c] } }
            }
            if channels > 0 { for i in 0..<count { mono[i] /= channels } }
            hear(mono, rate)
        }
        if made == noErr, let proc { AudioDeviceStart(device, proc) }
    }

    func close() {
        if let watching { AudioObjectRemovePropertyListenerBlock(AudioObjectID(kAudioObjectSystemObject), &Self.output, .main, watching) }
        watching = nil
        // Not at once: this may still wait for the person's answer.
        queue.async { [self] in
            if let proc { AudioDeviceStop(device, proc); AudioDeviceDestroyIOProcID(device, proc) }
            proc = nil
            if device != kAudioObjectUnknown { AudioHardwareDestroyAggregateDevice(device); device = AudioObjectID(kAudioObjectUnknown) }
            if tap != kAudioObjectUnknown { AudioHardwareDestroyProcessTap(tap); tap = AudioObjectID(kAudioObjectUnknown) }
        }
    }
}

/// Keeps only the deep notes (below about 130 Hz) and measures them against the song's own recent peak.
final class BassMeter {
    private var rate = 0.0, b0 = 0.0, b1 = 0.0, b2 = 0.0, a1 = 0.0, a2 = 0.0, x1 = 0.0, x2 = 0.0, y1 = 0.0, y2 = 0.0, u1 = 0.0, u2 = 0.0, peak = 0.002, average = 0.0

    /// The strongest bass level in these samples, 0 to 1.
    func process(_ samples: [Float], _ rate: Double) -> Double {
        if rate != self.rate {
            self.rate = rate
            let w = 2 * .pi * 130 / rate, alpha = sin(w) / (2 * 0.707), a0 = 1 + alpha
            b0 = (1 - cos(w)) / 2 / a0; b1 = (1 - cos(w)) / a0; b2 = b0; a1 = -2 * cos(w) / a0; a2 = (1 - alpha) / a0
        }
        let block = max(1, Int(rate / 100))
        var best = 0.0, start = 0
        while start < samples.count {
            let n = min(block, samples.count - start)
            var sum = 0.0
            for i in 0..<n {
                let x = Double(samples[start + i])
                // Two identical filters after each other keep voices out.
                let y = b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2, z = b0 * y + b1 * y1 + b2 * y2 - a1 * u1 - a2 * u2
                x2 = x1; x1 = x; y2 = y1; y1 = y; u2 = u1; u1 = z
                sum += z * z
            }
            let rms = (sum / Double(n)).squareRoot(), dt = Double(n) / rate
            peak = max(max(rms, 0.0004), peak * exp(-dt / 9))
            average += (rms - average) * (1 - exp(-dt / 2.5))
            // Taking away part of the average keeps a constant deep hum from holding the light at full.
            let floor = min(average, peak) * 0.55
            best = max(best, limit((rms - floor) / (peak - floor + 1e-9)))
            start += n
        }
        return pow(best, 1.2)
    }
}

/// The last moments of the sound, for anyone who wants to look at its frequencies.
final class SoundTail {
    private static let room = 8192
    private var ring = [Float](repeating: 0, count: room), at = 0, rate = 48000.0, heard = -Double.infinity, noise = -Double.infinity, sum: Float = 0, summed = 0
    private var waiting: [ObjectIdentifier: Double] = [:], newest = 0.0
    private let lock = NSLock()

    /// When something other than silence was heard last.
    var loud: Double { lock.lock(); defer { lock.unlock() }; return noise }

    func hear(_ samples: [Float], _ from: Double, _ bass: Double) {
        // Studio devices run at up to 192 kHz; here nothing above 13 kHz matters.
        let every = max(1, Int(from / 44100)), now = Player.now()
        lock.lock(); defer { lock.unlock() }
        rate = from / Double(every)
        for s in samples {
            if abs(s) > 0.0001 { noise = now }
            sum += s; summed += 1
            if summed < every { continue }
            ring[at] = sum / Float(summed)
            sum = 0; summed = 0
            at = (at + 1) % Self.room
        }
        heard = now
        for k in waiting.keys { waiting[k] = max(waiting[k]!, bass) }
        newest = bass
    }

    /// The strongest bass since this listener asked last.
    func bass(_ who: ObjectIdentifier) -> Double {
        lock.lock(); defer { lock.unlock() }
        let b = waiting[who] ?? newest
        if waiting.count > 40 { waiting = [:] }
        waiting[who] = 0
        return b
    }

    /// The newest samples, or nil when nothing plays.
    func last(_ count: Int) -> ([Double], Double)? {
        lock.lock(); defer { lock.unlock() }
        if Player.now() - heard > 0.15 { return nil }
        return ((0..<count).map { Double(ring[(at - count + $0 + 2 * Self.room) % Self.room]) }, rate)
    }
}

/// Splits the sound into bands from deep to high, as many as asked for.
final class Spectrum {
    private static let size = 2048, low = 45.0, high = 13000.0, range = 40.0
    private static let window = (0..<size).map { 0.5 - 0.5 * cos(2 * .pi * Double($0) / Double(size - 1)) }
    private let sound: Sound
    private var now: [Double] = [], level: [Double] = [], peak = -50.0
    init(_ sound: Sound) { self.sound = sound }

    /// One value from 0 to 1 for each band, lowest first. Called once per frame.
    func next(_ bands: Int, _ dt: Double, quiet: Bool) -> [Double] {
        if level.count != bands { level = [Double](repeating: 0, count: bands); now = level }
        if quiet { now = [Double](repeating: 0, count: bands) }
        else if !sound.real { pretend(sound.demo ? 1 : 0.7) }
        else if let (samples, rate) = sound.tail.last(Self.size) { measure(samples, rate, dt) } else { now = [Double](repeating: 0, count: bands) }
        let up = 1 - exp(-dt / 0.018), down = 1 - exp(-dt / 0.20)
        for i in 0..<bands { level[i] += (now[i] - level[i]) * (now[i] > level[i] ? up : down) }
        return level
    }

    /// For the checks as well: the loudness of each band.
    func measure(_ samples: [Double], _ rate: Double, _ dt: Double) {
        var re = zip(samples, Self.window).map { $0 * $1 }, im = [Double](repeating: 0, count: Self.size)
        Self.transform(&re, &im)
        let power = (0..<Self.size / 2).map { re[$0] * re[$0] + im[$0] * im[$0] }, n = now.count, bin = rate / Double(Self.size), top = min(Self.high, rate * 0.45)
        var loudest = -120.0
        for b in 0..<n {
            func edge(_ x: Double) -> Double { Self.low * pow(top / Self.low, x / Double(n)) }
            let from = edge(Double(b)) / bin, to = edge(Double(b) + 1) / bin
            var p = 0.0
            if to - from < 1.5 {
                // Down here several bands share one bin, so the value is taken from between the two nearest.
                let mid = (from + to) / 2, k = Int(mid), t = mid - Double(k)
                p = power[k] * (1 - t) + power[k + 1] * t
            } else { var k = Int(from.rounded(.up)); while Double(k) <= to, k < power.count { p = max(p, power[k]); k += 1 } }
            // High notes carry less power than deep ones; this makes up for it.
            now[b] = 10 * log10(p / (Double(Self.size * Self.size) / 16) + 1e-12) + 3.2 * log2(edge(Double(b) + 0.5) / 100)
            loudest = max(loudest, now[b])
        }
        // The loudest of the last seconds is full height, so quiet songs move too. Near silence does not count.
        peak = max(max(loudest, -52), peak - 2.5 * dt)
        for b in 0..<n { now[b] = pow(limit((now[b] - peak + Self.range) / Self.range), 1.7) }
    }
    /// For the checks.
    func bands(_ samples: [Double], _ rate: Double, _ count: Int) -> [Double] { now = [Double](repeating: 0, count: count); measure(samples, rate, 0.02); return now }

    private func pretend(_ strong: Double) {
        let t = Player.now(), beat = (t * 100 / 60).truncatingRemainder(dividingBy: 1), kick = exp(-beat * 6), snare = exp(-(beat + 0.5).truncatingRemainder(dividingBy: 1) * 9)
        for i in now.indices {
            let x = Double(i) / Double(now.count), tune = 0.5 + 0.5 * sin(x * 31 + t * 2.1) * sin(x * 17 - t * 1.3), hill = (x - 0.55) * 4
            let sound = kick * exp(-x * 7) + 0.55 * tune * tune * (1 - 0.5 * x) + 0.45 * snare * exp(-hill * hill) + 0.05
            now[i] = limit(sound * strong)
        }
    }

    /// The fast Fourier transform, in place.
    private static func transform(_ re: inout [Double], _ im: inout [Double]) {
        let n = re.count
        var j = 0
        for i in 1..<n {
            var bit = n >> 1
            while j & bit != 0 { j ^= bit; bit >>= 1 }
            j ^= bit
            if i < j { re.swapAt(i, j); im.swapAt(i, j) }
        }
        var len = 2
        while len <= n {
            let a = -2 * Double.pi / Double(len), wr = cos(a), wi = sin(a)
            var i = 0
            while i < n {
                var cr = 1.0, ci = 0.0
                for k in 0..<len / 2 {
                    let p = i + k, q = p + len / 2, xr = re[q] * cr - im[q] * ci, xi = re[q] * ci + im[q] * cr
                    re[q] = re[p] - xr; im[q] = im[p] - xi; re[p] += xr; im[p] += xi
                    (cr, ci) = (cr * wr - ci * wi, cr * wi + ci * wr)
                }
                i += len
            }
            len <<= 1
        }
    }
}

/// Turns the level of the bass into soft flashes on strong beats. There are never more than two in a second, whatever the music does,
/// and each one rises and sinks smoothly, so that it is comfortable to look at.
final class BeatFlash {
    static let apart = 0.5
    /// A flash that has to wait this long would be off the beat, so it is left out; fast songs flash on every other beat.
    private static let late = 0.045, rise = 0.09, sink = 0.42
    private var since = Double.infinity, beat = Double.infinity, usual = 0.0, from = 0.0, level = 0.0, armed = true

    /// The strength of the flash that is showing, 0 to 1.
    func next(_ bass: Double, _ dt: Double) -> Double {
        since += dt
        // A beat stands out from what the bass has been doing; a long deep note is only one beat.
        if bass < max(0.35, usual) { armed = true }
        beat += dt
        if armed, bass > 0.55, bass > usual + 0.22 { beat = 0; armed = false }
        if beat <= Self.late, since >= Self.apart { since = 0; from = level; beat = Self.late + 1 }
        usual += (bass - usual) * (1 - exp(-dt / 0.45))
        let t = since / Self.rise
        level = t < 1 ? from + (1 - from) * t * t * (3 - 2 * t) : exp(-pow((since - Self.rise) / Self.sink, 1.5) * 2)
        if level < 0.002 { level = 0 }
        return level
    }
}
