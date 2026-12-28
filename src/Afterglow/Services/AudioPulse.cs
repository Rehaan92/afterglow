using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace Afterglow.Services;

/// <summary>
/// Listens to what the speakers are playing (WASAPI loopback, never the microphone)
/// and reports how strong the bass is, from 0 to 1.
/// </summary>
public sealed class AudioPulse : IDisposable
{
    const double Attack = 0.012, Release = 0.28;

    readonly object _gate = new();
    readonly BassMeter _meter = new();
    readonly MMDeviceEnumerator _devices = new();
    readonly DeviceWatcher _watcher;
    Loopback? _capture;
    /// <summary>Whether anyone is listening.</summary>
    volatile bool _wanted;
    readonly Listener _first;
    volatile Listener[] _listeners = [];

    public AudioPulse()
    {
        _first = new Listener(this);
        _watcher = new DeviceWatcher(() => { if (_wanted) Restart(300); });
        try { _devices.RegisterEndpointNotificationCallback(_watcher); }
        catch (Exception ex) { Log.Write("Audio devices", ex); }
    }

    readonly SoundTail _tail = new();
    /// <summary>The frequencies of what plays, while anyone listens.</summary>
    public Spectrum NewSpectrum() => new(Demo ? null : _tail);

    /// <summary>When set, a steady made-up beat is used in place of real audio.</summary>
    public bool Demo { get; init; }

    public void Start() => _first.Start();
    public void Stop() => _first.Stop();
    /// <summary>Called once per frame: fast up, slow down.</summary>
    public double Next(double dt) => _first.Next(dt);

    /// <summary>One user of the sound. Each keeps a level of its own, so that the light and the lyrics don't take beats from each other.</summary>
    public sealed class Listener(AudioPulse pulse)
    {
        float _pending;
        double _level;
        volatile bool _on;

        public void Start() { if (!_on) { _on = true; pulse.Change(this, true); } }
        public void Stop() { if (_on) { _on = false; pulse.Change(this, false); } }
        internal void Hear(float level) { if (level > Volatile.Read(ref _pending)) Volatile.Write(ref _pending, level); }

        /// <summary>Called once per frame: fast up, slow down.</summary>
        public double Next(double dt)
        {
            double target = !_on ? 0 : pulse.Demo ? DemoBeat() : Interlocked.Exchange(ref _pending, 0);
            double time = target > _level ? Attack : Release;
            return _level += (target - _level) * (1 - Math.Exp(-dt / time));
        }
    }

    void Change(Listener who, bool on)
    {
        lock (_listening) _listeners = on ? [.. _listeners, who] : [.. _listeners.Where(l => l != who)];
        bool wanted = _listeners.Length > 0;
        if (wanted == _wanted) return;
        _wanted = wanted;
        if (Demo) return;
        if (wanted) Restart(0); else Task.Run(() => { lock (_gate) if (!_wanted) Close(); });
    }
    readonly object _listening = new();

    /// <summary>Rebuilds the capture, e.g. after sleep or when the output device changes.</summary>
    public void Restart(int delayMs) => Task.Run(async () =>
    {
        await Task.Delay(delayMs);
        lock (_gate)
        {
            Close();
            if (!_wanted || Demo) return;
            try
            {
                var capture = new Loopback(_devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia));
                capture.DataAvailable += (_, e) =>
                {
                    float level = _meter.Process(e.Buffer.AsSpan(0, e.BytesRecorded), capture.WaveFormat);
                    foreach (var l in _listeners) l.Hear(level);
                    _tail.Hear(e.Buffer.AsSpan(0, e.BytesRecorded), capture.WaveFormat);
                };
                capture.RecordingStopped += (_, e) => { if (e.Exception is not null && _wanted) Restart(1500); };
                _capture = capture;
                capture.StartRecording();
            }
            catch (Exception ex)
            {
                // No speakers, or the device is mid-switch. The device watcher will try again.
                Log.Write("Audio capture: " + ex.Message);
                Close();
            }
        }
    });

    void Close()
    {
        var c = _capture;
        _capture = null;
        try { c?.Dispose(); } catch { }
    }

    static double DemoBeat()
    {
        double beat = MediaSource.Now() * 100 / 60 % 1;
        return beat < 0.08 ? 1 : 0.12;
    }

    public void Dispose()
    {
        _wanted = false;
        lock (_gate) Close();
        try { _devices.UnregisterEndpointNotificationCallback(_watcher); } catch { }
        _devices.Dispose();
    }

    /// <summary>NAudio's own loopback class fixes a 100 ms buffer; 30 ms keeps the light on the beat.</summary>
    sealed class Loopback(MMDevice device) : WasapiCapture(device, false, 30)
    {
        protected override AudioClientStreamFlags GetAudioClientStreamFlags() =>
            AudioClientStreamFlags.Loopback | base.GetAudioClientStreamFlags();
    }

    internal sealed class DeviceWatcher(Action changed) : IMMNotificationClient
    {
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
        {
            if (flow == DataFlow.Render && role == Role.Multimedia) changed();
        }
        public void OnDeviceAdded(string pwstrDeviceId) { }
        public void OnDeviceRemoved(string deviceId) { }
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) { }
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }
}

/// <summary>Low-passes audio at about 130 Hz and scales it to the song's own recent peak.</summary>
public sealed class BassMeter
{
    const double Cutoff = 130;
    int _rate;
    double _b0, _b1, _b2, _a1, _a2;
    double _x1, _x2, _y1, _y2, _u1, _u2;
    double _peak = 0.002, _average;

    void Configure(int rate)
    {
        _rate = rate;
        double w = 2 * Math.PI * Cutoff / rate, cos = Math.Cos(w), alpha = Math.Sin(w) / (2 * 0.707), a0 = 1 + alpha;
        _b0 = (1 - cos) / 2 / a0;
        _b1 = (1 - cos) / a0;
        _b2 = _b0;
        _a1 = -2 * cos / a0;
        _a2 = (1 - alpha) / a0;
    }

    /// <summary>Returns the strongest bass level found in this buffer.</summary>
    public float Process(ReadOnlySpan<byte> data, WaveFormat format)
    {
        if (format.SampleRate != _rate) Configure(format.SampleRate);
        int channels = format.Channels, bytes = format.BitsPerSample / 8, frame = channels * bytes;
        int frames = data.Length / frame;
        int block = Math.Max(1, _rate / 100);
        double best = 0;

        for (int start = 0; start < frames; start += block)
        {
            int n = Math.Min(block, frames - start);
            double sum = 0;
            for (int i = 0; i < n; i++)
            {
                double x = 0;
                int at = (start + i) * frame;
                for (int c = 0; c < channels; c++)
                    x += bytes == 4 ? BitConverter.ToSingle(data.Slice(at + c * 4, 4)) : BitConverter.ToInt16(data.Slice(at + c * bytes + bytes - 2, 2)) / 32768.0;
                x /= channels;
                // Two identical low-pass stages: 24 dB per octave keeps vocals out.
                double y = _b0 * x + _b1 * _x1 + _b2 * _x2 - _a1 * _y1 - _a2 * _y2;
                double z = _b0 * y + _b1 * _y1 + _b2 * _y2 - _a1 * _u1 - _a2 * _u2;
                _x2 = _x1; _x1 = x;
                _y2 = _y1; _y1 = y;
                _u2 = _u1; _u1 = z;
                sum += z * z;
            }
            double rms = Math.Sqrt(sum / n), dt = (double)n / _rate;
            _peak = Math.Max(Math.Max(rms, 0.0004), _peak * Math.Exp(-dt / 9));
            _average += (rms - _average) * (1 - Math.Exp(-dt / 2.5));
            // Subtracting part of the average keeps a constant bass drone from pinning the light at full.
            double floor = Math.Min(_average, _peak) * 0.55;
            double level = Math.Clamp((rms - floor) / (_peak - floor + 1e-9), 0, 1);
            best = Math.Max(best, level);
        }
        return (float)Math.Pow(best, 1.2);
    }
}
