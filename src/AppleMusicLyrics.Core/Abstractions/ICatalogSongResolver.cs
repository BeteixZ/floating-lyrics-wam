using AppleMusicLyrics.Core.Models;

namespace AppleMusicLyrics.Core.Abstractions;

public sealed record CatalogSongNames(string Title, string Artist);

/// <summary>
/// Resolves the playing track to the lyricsIds it could legitimately own, so a caller holding
/// several cached lyrics files can tell which one is actually this song.
/// </summary>
public interface ICatalogSongResolver
{
    /// <summary>
    /// Candidate lyricsIds for <paramref name="player"/>, best first. An empty list means the
    /// lookup completed but found no confident catalog match. Transient network failures may throw;
    /// callers are responsible for bounded retry and must preserve cancellation.
    /// </summary>
    Task<IReadOnlyList<string>> ResolveLyricsIdCandidatesAsync(
        PlayerState player,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> RefreshLyricsIdCandidatesAsync(PlayerState player, CancellationToken cancellationToken = default) =>
        ResolveLyricsIdCandidatesAsync(player, cancellationToken);

    /// <summary>Optional localized metadata for the same recording, never a replacement for playback identity.</summary>
    Task<CatalogSongNames?> ResolveChinaNamesAsync(PlayerState player, CancellationToken cancellationToken = default) =>
        Task.FromResult<CatalogSongNames?>(null);

    /// <summary>Checks cached Apple ids directly when keyword search omits a release.</summary>
    Task<IReadOnlyList<string>> VerifyCachedLyricsIdsAsync(
        PlayerState player, IReadOnlyList<string> lyricsIds,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
}
