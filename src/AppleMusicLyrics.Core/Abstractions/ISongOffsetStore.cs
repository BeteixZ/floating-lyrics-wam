namespace AppleMusicLyrics.Core.Abstractions;

/// <summary>
/// Persists the hand-tuned lyric offset per song so the same track keeps its calibration
/// across restarts. Keys are derived from artist and title; implementations normalize them.
/// </summary>
public interface ISongOffsetStore
{
    double? TryGetOffset(string? artist, string? title);

    /// <summary>
    /// Remembers the offset and saves it. Returns false when it could not be saved; it then
    /// applies until the app exits.
    /// </summary>
    bool RememberOffset(string? artist, string? title, double offsetSeconds);
}
