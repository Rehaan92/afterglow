using System.Reflection;
using System.Text.Json;

namespace Afterglow.Services;

/// <summary>A setting that is part of how the lyrics screen looks: Undo, Reset and presets work on these.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class LookAttribute : Attribute;

/// <summary>A look the user has saved.</summary>
public sealed class Preset
{
    public string Name { get; set; } = "";
    public Dictionary<string, JsonElement> Look { get; set; } = [];
}

/// <summary>Takes a look out of the settings and puts it back.</summary>
public static class Looks
{
    static readonly PropertyInfo[] All = [.. typeof(Settings).GetProperties().Where(p => p.IsDefined(typeof(LookAttribute)))];
    static readonly Settings Standard = new();
    internal static IEnumerable<string> Names => All.Select(p => p.Name);

    public static Dictionary<string, JsonElement> Take(Settings s) => All.ToDictionary(p => p.Name, p => JsonSerializer.SerializeToElement(p.GetValue(s), p.PropertyType, Options(p)));

    /// <summary>What is missing, because the look was saved by an older version, becomes the standard.</summary>
    public static void Put(Settings s, Dictionary<string, JsonElement> look)
    {
        foreach (var p in All)
        {
            object? value = p.GetValue(Standard);
            if (look.TryGetValue(p.Name, out var saved))
                try { value = saved.Deserialize(p.PropertyType, Options(p)); }
                catch (JsonException) { }
            // Lists must not be shared with the standard settings.
            else if (value is not (null or string or ValueType)) value = JsonSerializer.SerializeToElement(value, p.PropertyType).Deserialize(p.PropertyType);
            p.SetValue(s, value);
        }
        s.Clamp();
    }

    public static void Reset(Settings s) => Put(s, []);

    /// <summary>Saves the look as it is now. A name that exists already is replaced.</summary>
    public static void Save(Settings s, string name)
    {
        name = name.Trim();
        if (name.Length == 0) return;
        if (name.Length > 40) name = name[..40];
        var look = Take(s);
        if (s.Presets.Find(p => p.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)) is { } there) there.Look = look;
        else s.Presets.Add(new Preset { Name = name, Look = look });
        s.Update();
    }

    static readonly JsonSerializerOptions Words = new() { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } }, Plain = new();
    static JsonSerializerOptions Options(PropertyInfo p) => p.PropertyType.IsEnum ? Words : Plain;
}

/// <summary>Remembers earlier looks, and the lyric timing with them, so that changes can be taken back one by one.</summary>
public sealed class LookHistory
{
    /// <summary>Changes that follow each other this quickly, such as one drag of a slider, count as one.</summary>
    const double Together = 0.7;
    const int Most = 100;

    readonly Settings _s;
    readonly Func<double> _now;
    readonly List<(Dictionary<string, JsonElement> Look, Dictionary<string, double> Offsets)> _past = [];
    (Dictionary<string, JsonElement> Look, Dictionary<string, double> Offsets) _last;
    double _changed = double.NegativeInfinity;
    string? _what;
    bool _quiet;

    public bool CanUndo => _past.Count > 0;
    public event Action? Changed;

    public LookHistory(Settings settings, Func<double> now)
    {
        (_s, _now) = (settings, now);
        _last = Take();
        settings.Changed += OnChanged;
    }

    (Dictionary<string, JsonElement>, Dictionary<string, double>) Take() => (Looks.Take(_s), new(_s.Offsets));

    void OnChanged()
    {
        var now = Take();
        string what = string.Join(",", now.Item1.Where(p => p.Value.GetRawText() != _last.Look[p.Key].GetRawText()).Select(p => p.Key));
        if (now.Item2.Count != _last.Offsets.Count || now.Item2.Any(o => _last.Offsets.GetValueOrDefault(o.Key) != o.Value)) what += "+timing";
        if (what.Length == 0) return;
        if (!_quiet)
        {
            // A drag moves two values, and either can stand still for a moment, so only different settings part two changes.
            bool same = _now() - _changed < Together && _what is not null && (what == _what || Moves(what) && Moves(_what));
            if (!same) { _past.Add(_last); if (_past.Count > Most) _past.RemoveAt(0); }
            (_changed, _what) = (_now(), what);
        }
        _last = now;
        Changed?.Invoke();
        static bool Moves(string s) => s.Split(',').All(p => p.EndsWith('X') || p.EndsWith('Y'));
    }

    public void Undo()
    {
        if (_past.Count == 0) return;
        var (look, offsets) = _past[^1];
        _past.RemoveAt(_past.Count - 1);
        Quietly(() => { Looks.Put(_s, look); _s.Offsets = new(offsets); });
    }

    /// <summary>For changes the app makes by itself, such as a new style for each song: they are not something to take back.</summary>
    public void Quietly(Action change)
    {
        _quiet = true;
        try { change(); _s.Update(); }
        finally { _quiet = false; _what = null; }
        Changed?.Invoke();
    }
}
