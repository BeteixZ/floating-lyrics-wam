using AppleMusicLyrics.Core.Models;

namespace AppleMusicLyrics.Core.Abstractions;

/// <summary>Resolve alternate names lazily, only after a cache miss and only for sources that use them.</summary>
public readonly record struct ExternalLyricsRequest(PlayerState Player, bool Refresh,
    Func<CancellationToken, Task<CatalogSongNames?>>? ResolveChinaNames = null);

/// <summary>
/// Fetches lyrics for a track from somewhere other than Apple's own on-disk cache, for the songs
/// that cache simply does not have.
/// </summary>
public interface IExternalLyricsProvider
{
    /// <summary>Shown in diagnostics so it is obvious where a displayed document came from.</summary>
    string Name { get; }

    /// <summary>
    /// True for sources preferred over Apple Music lyrics that lack the requested word timings or
    /// translations. Their verified same-song document may replace such Apple lyrics outright;
    /// other sources can only fill missing features on Apple's own timeline.
    /// </summary>
    bool OutranksPartialAppleLyrics => false;

    /// <summary>
    /// Returns timed lyrics for <paramref name="player"/>, or null when this source completed its
    /// lookup but has no synchronized lyrics. Transient failures may throw so the runtime can apply
    /// bounded retry; cancellation must always be propagated.
    /// </summary>
    Task<LyricsDocument?> FetchAsync(PlayerState player, CancellationToken cancellationToken = default);

    Task<LyricsDocument?> FetchFreshAsync(PlayerState player, CancellationToken cancellationToken = default) =>
        FetchAsync(player, cancellationToken);

    Task<LyricsDocument?> FetchForTrackAsync(ExternalLyricsRequest request, CancellationToken cancellationToken) =>
        request.Refresh ? FetchFreshAsync(request.Player, cancellationToken) : FetchAsync(request.Player, cancellationToken);
}
