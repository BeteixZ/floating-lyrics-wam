using AppleMusicLyrics.Core.Abstractions;
using AppleMusicLyrics.Core.Models;

namespace AppleMusicLyrics.Application.Services;

public sealed partial class LyricsRuntimeService
{
    // Null blocks new requests. Every request links its own lifetime to the current enabled
    // period, including searches from the lyrics picker which run independently of the poll.
    private readonly object _onlineLock = new();
    private CancellationTokenSource? _catalogAccess = new();
    private CancellationTokenSource? _externalAccess = new();
    private volatile bool _offlineCacheEnabled = true;
    private int _onlineSourcesChanged;

    private bool CatalogEnabled => _catalogResolver is not null && Volatile.Read(ref _catalogAccess) is not null;

    public void ConfigureOnlineSources(bool catalogEnabled, bool externalLyricsEnabled, bool cacheEnabled = true)
    {
        CancellationTokenSource? stopCatalog;
        CancellationTokenSource? stopExternal;
        lock (_onlineLock)
        {
            var cacheChanged = _offlineCacheEnabled != cacheEnabled;
            _offlineCacheEnabled = cacheEnabled;
            if ((_catalogAccess is not null) == catalogEnabled && (_externalAccess is not null) == externalLyricsEnabled
                && (externalLyricsEnabled || !cacheChanged))
                return;
            stopCatalog = SetAccess(ref _catalogAccess, catalogEnabled);
            stopExternal = SetAccess(ref _externalAccess, externalLyricsEnabled);
        }

        // Close both gates before cancellation callbacks can move on to another source.
        CancelAccess(stopCatalog);
        CancelAccess(stopExternal);
        Interlocked.Exchange(ref _onlineSourcesChanged, 1);
    }

    private static CancellationTokenSource? SetAccess(ref CancellationTokenSource? access, bool enabled)
    {
        if (enabled)
        {
            access ??= new CancellationTokenSource();
            return null;
        }
        var previous = access;
        access = null;
        return previous;
    }

    private static void CancelAccess(CancellationTokenSource? access)
    {
        using (access)
        {
            access?.Cancel();
        }
    }

    private CancellationTokenSource? BeginOnlineRequest(bool catalog, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        lock (_onlineLock)
        {
            var access = catalog ? _catalogAccess : _externalAccess;
            return access is null ? null : CancellationTokenSource.CreateLinkedTokenSource(token, access.Token);
        }
    }

    private void ApplyOnlineChanges(bool sessionChanged)
    {
        if (Interlocked.Exchange(ref _onlineSourcesChanged, 0) == 0 || sessionChanged) return;

        // Only the poll owns lookup state. Reopen a previous cache miss without treating it
        // as a user-requested fresh search, changing the track generation or undoing a choice.
        var manual = _manualLyrics;
        var previous = Volatile.Read(ref _frameBasis).Snapshot;
        RestartLyricsLookup("Online lyric settings changed; checking the current track again.");
        _manualLyrics = manual;
        if (previous.TrackGeneration == _trackGeneration && !previous.IsManualSelection && previous.Document is not null)
            _refreshFallback = previous;
    }

    private async Task<CatalogSongNames?> ResolveChinaNamesAsync(PlayerState player, CancellationToken token)
    {
        if (_catalogResolver is null) return null;
        using var catalog = BeginOnlineRequest(catalog: true, token);
        if (catalog is null) return null;
        try
        {
            var names = await _catalogResolver.ResolveChinaNamesAsync(player, catalog.Token).ConfigureAwait(false);
            catalog.Token.ThrowIfCancellationRequested();
            return names;
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            // A failed or disabled catalog lookup must not prevent the original provider query.
            return null;
        }
    }

    private async Task<LyricsDocument?> FetchFromProviderAsync(IExternalLyricsProvider provider,
        ExternalLyricsRequest query, CancellationToken token)
    {
        using var request = BeginOnlineRequest(catalog: false, token);
        if (request is not null)
        {
            try
            {
                var document = await provider.FetchForTrackAsync(query, request.Token).ConfigureAwait(false);
                request.Token.ThrowIfCancellationRequested();
                return document;
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested && !token.IsCancellationRequested)
            {
                // Network access was switched off. The track or picker request is still valid.
            }
        }

        token.ThrowIfCancellationRequested();
        if (!_offlineCacheEnabled) return null;
        var cached = (provider as ICachedExternalLyricsProvider)?.ReadCachedLyrics(query.Player);
        token.ThrowIfCancellationRequested();
        return cached;
    }
}
