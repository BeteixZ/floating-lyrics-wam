using AppleMusicLyrics.Core.Models;

namespace AppleMusicLyrics.Core.Abstractions;

/// <summary>
/// Persists the hand-tuned advance for a particular recording, excluding the output device.
/// </summary>
public interface ISongOffsetStore
{
    double? TryGetOffset(PlayerState player);

    /// <summary>
    /// A null offset restores the global default. Returns false if the change is memory-only.
    /// </summary>
    bool RememberOffset(PlayerState player, double? offsetSeconds);
}
