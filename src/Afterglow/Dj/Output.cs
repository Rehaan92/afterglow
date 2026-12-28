using System.Diagnostics;
using System.Runtime.InteropServices;
using Afterglow.Services;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Afterglow.Dj;

public delegate void Fill(Span<float> samples);

/// <summary>Where the sound goes.</summary>
public interface IOutput : IDisposable
{
    void Start(Fill fill);
    void Stop();
    /// <summary>How many samples have reached the ear so far. It counts on while playing.</summary>
    long Heard { get; }
    /// <summary>Why nothing can be heard, or null.</summary>
    string? Trouble { get; }
}

/// <summary>
/// The speakers, through Windows' shared mode so that other apps can be heard too. A thread of its own with high priority keeps a tenth
/// of a second ready, so that busy pictures never reach the sound.
/// </summary>
public sealed class Speaker : IOutput
{
    const int BufferMs = 130;
    readonly object _gate = new();
    readonly MMDeviceEnumerator _devices = new();
    readonly AudioPulse.DeviceWatcher _watcher;
    readonly AutoResetEvent _changed = new(false);
    readonly ManualResetEvent _end = new(false);
    Thread? _thread;
    volatile bool _on;
    long _written, _heardAt; double _heard;
    public string? Trouble { get; private set; }
    /// <summary>How often the sound ran dry. It should stay 0.</summary>
    public int Gaps { get; private set; }

    public Speaker()
    {
        _watcher = new AudioPulse.DeviceWatcher(() => _changed.Set());
        try { _devices.RegisterEndpointNotificationCallback(_watcher); } catch (Exception ex) { Log.Write("Speakers", ex); }
    }

    public long Heard
    {
        get
        {
            lock (_gate)
            {
                double now = _heard + (_on ? Math.Min(0.2, Stopwatch.GetElapsedTime(_heardAt).TotalSeconds) * Pcm.Rate : 0);
                return (long)Math.Min(now, _written);
            }
        }
    }

    public void Start(Fill fill)
    {
        if (_on) return;
        Stop();
        _on = true;
        _end.Reset();
        _thread = new Thread(() => Run(fill)) { IsBackground = true, Name = "DJ sound", Priority = ThreadPriority.Highest };
        _thread.Start();
    }

    public void Stop()
    {
        _on = false;
        _end.Set();
        _thread?.Join(1000);
        _thread = null;
    }

    void Run(Fill fill)
    {
        nint task = AvSetMmThreadCharacteristics("Pro Audio", out _);
        while (_on)
        {
            try { Play(fill); Trouble = null; }
            catch (Exception ex)
            {
                // Headphones were pulled out, or there are no speakers at all. The music waits and goes on where it was.
                if (Trouble is null) Log.Write("DJ sound: " + ex.Message);
                Trouble = "Windows has no speakers to play on right now";
                WaitHandle.WaitAny([_end, _changed], 700);
            }
        }
        if (task != 0) AvRevertMmThreadCharacteristics(task);
    }

    void Play(Fill fill)
    {
        using var device = _devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        using var client = device.AudioClient;
        using var ready = new AutoResetEvent(false);
        var format = WaveFormat.CreateIeeeFloatWaveFormat(Pcm.Rate, 2);
        client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.EventCallback | AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality, BufferMs * 10000L, 0, format, Guid.Empty);
        client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle());
        int size = client.BufferSize;
        using var render = client.AudioRenderClient;
        double late = Math.Min(0.05, client.StreamLatency / 1e7) * Pcm.Rate;
        _changed.Reset();
        bool started = false;
        WaitHandle[] wait = [_end, _changed, ready];
        while (_on)
        {
            int left = client.CurrentPadding, n = size - left;
            if (started && left == 0) Gaps++;
            if (n > 0)
            {
                nint p = render.GetBuffer(n);
                unsafe { fill(new Span<float>((void*)p, n * 2)); }
                render.ReleaseBuffer(n, AudioClientBufferFlags.None);
            }
            lock (_gate)
            {
                _written += Math.Max(0, n);
                _heard = Math.Max(_heard, _written - (left + Math.Max(0, n)) - late);
                _heardAt = Stopwatch.GetTimestamp();
            }
            if (!started) { client.Start(); started = true; Trouble = null; }
            int why = WaitHandle.WaitAny(wait, 1000);
            if (why is 0 or 1) break;
            if (why == WaitHandle.WaitTimeout) throw new InvalidOperationException("the speakers do not answer");
        }
        client.Stop();
        // What was still in the buffer is not heard any more; the count goes on from where the sound begins again.
        lock (_gate) (_heard, _heardAt) = (_written, Stopwatch.GetTimestamp());
    }

    public void Dispose()
    {
        Stop();
        try { _devices.UnregisterEndpointNotificationCallback(_watcher); } catch { }
        _devices.Dispose();
    }

    [DllImport("avrt.dll", CharSet = CharSet.Unicode)] static extern nint AvSetMmThreadCharacteristics(string task, out uint index);
    [DllImport("avrt.dll")] static extern bool AvRevertMmThreadCharacteristics(nint handle);
}

/// <summary>Plays in time but makes no sound: for checks and for the demonstration.</summary>
public sealed class SilentOutput(Action<float[], int>? hear = null) : IOutput
{
    readonly float[] _buffer = new float[882 * 2];
    Timer? _timer; Fill? _fill;
    long _heard, _from, _base; bool _busy;
    public long Heard => Volatile.Read(ref _heard);
    public string? Trouble => null;

    public void Start(Fill fill)
    {
        if (_timer is not null) return;
        (_fill, _from, _base) = (fill, Stopwatch.GetTimestamp(), _heard);
        _timer = new Timer(_ =>
        {
            lock (_buffer)
            {
                if (_busy || _timer is null) return;
                _busy = true;
                long goal = _base + (long)(Stopwatch.GetElapsedTime(_from).TotalSeconds * Pcm.Rate);
                while (_heard + 882 <= goal) Step();
                _busy = false;
            }
        }, null, 0, 15);
    }
    void Step() { _fill!(_buffer); hear?.Invoke(_buffer, 882); Volatile.Write(ref _heard, _heard + 882); }

    public void Stop() { lock (_buffer) { _timer?.Dispose(); _timer = null; } }
    public void Dispose() => Stop();
}
