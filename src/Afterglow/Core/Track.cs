namespace Afterglow.Core;

public sealed record Track(string Title, string Artist, string Album, string AppId)
{
    /// <summary>Stable key for per-song settings; players disagree on album names, so it is left out.</summary>
    public string Key => $"{Artist}|{Title}".Trim().ToLowerInvariant();
}
