using System.Net.Http;
using System.Text.Json;
using AppleMusicLyrics.Core.Abstractions;
using AppleMusicLyrics.Core.Matching;
using AppleMusicLyrics.Core.Models;
using AppleMusicLyrics.Core.Parsing;

namespace AppleMusicLyrics.Infrastructure.Windows.External;

/// <summary>Owns request lifetime and a bounded, memory-only cache for platform adapters.</summary>
public abstract class PlatformLyricsProvider : IExternalLyricsProvider, IDisposable
{
    private readonly TimeSpan _timeout;
    private readonly Dictionary<string, LyricsDocument> _cache = new(StringComparer.Ordinal);
    private readonly Queue<string> _cacheOrder = new();
    private readonly object _cacheLock = new();
    private const int MaxCacheEntries = 256;

    protected PlatformLyricsProvider(double timeoutSeconds = 6.0, HttpMessageHandler? messageHandler = null)
    {
        HttpClient = messageHandler is null ? new HttpClient() : new HttpClient(messageHandler);
        HttpClient.Timeout = Timeout.InfiniteTimeSpan;
        HttpClient.MaxResponseContentBufferSize = 4 * 1024 * 1024;
        _timeout = TimeSpan.FromSeconds(double.IsFinite(timeoutSeconds) ? Math.Clamp(timeoutSeconds, 2, 30) : 6);
    }

    protected HttpClient HttpClient { get; }

    /// <summary>The complete lookup budget, including search and lyric downloads.</summary>
    protected TimeSpan FetchTimeout => _timeout;

    public abstract string Name { get; }

    public virtual bool OutranksPartialAppleLyrics => false;

    public Task<LyricsDocument?> FetchAsync(PlayerState player, CancellationToken cancellationToken = default) =>
        FetchForTrackAsync(new(player, false), cancellationToken);

    public Task<LyricsDocument?> FetchFreshAsync(PlayerState player, CancellationToken cancellationToken = default) =>
        FetchForTrackAsync(new(player, true), cancellationToken);

    public async Task<LyricsDocument?> FetchForTrackAsync(ExternalLyricsRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var player = request.Player;
        if (string.IsNullOrWhiteSpace(player.Title) || string.IsNullOrWhiteSpace(player.Artist))
        {
            return null;
        }

        var key = string.Join("|", MetadataMatching.Normalize(player.Title),
            MetadataMatching.Normalize(player.Artist), MetadataMatching.Normalize(player.Album),
            player.Duration.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        lock (_cacheLock)
        {
            if (!request.Refresh && _cache.TryGetValue(key, out var cached))
            {
                return cached;
            }
        }

        var names = request.ResolveChinaNames is null ? null
            : await request.ResolveChinaNames(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_timeout);
        var document = await FetchWithNamesAsync(player, names, deadline.Token).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (document is not null && document.Lines.Count > 0)
        {
            lock (_cacheLock)
            {
                if (!_cache.ContainsKey(key))
                {
                    while (_cache.Count >= MaxCacheEntries && _cacheOrder.TryDequeue(out var oldest))
                    {
                        _cache.Remove(oldest);
                    }
                    _cacheOrder.Enqueue(key);
                }
                _cache[key] = document;
            }
        }

        return document;
    }

    private async Task<LyricsDocument?> FetchWithNamesAsync(PlayerState player, CatalogSongNames? names, CancellationToken token)
    {
        // Both search and recording checks (including QQ's embedded QRC tags) must see the
        // same names. Both attempts share one deadline, and caches keep the original key.
        if (names is not null && PlatformLyricsSupport.UseLocalizedNames(player, names))
        {
            var localized = player with { Title = names.Title, Artist = names.Artist };
            try
            {
                var document = await FetchCoreAsync(localized, token).ConfigureAwait(false);
                // The provider can prepend "local title - local artist". The original
                // playback identity used later by the overlay cannot recognize that header.
                if (document is { Lines.Count: > 0 })
                {
                    var cleaned = LyricsContentFilter.Clean(document, localized);
                    if (cleaned.Lines.Count > 0) return cleaned;
                }
            }
            catch (Exception error) when (!token.IsCancellationRequested
                && error is HttpRequestException or AggregateException or JsonException or OperationCanceledException)
            {
                // An empty fallback cannot turn a transient error into a permanent miss.
                var fallback = await FetchCoreAsync(player, token).ConfigureAwait(false);
                if (fallback is null) throw;
                return fallback;
            }
        }
        token.ThrowIfCancellationRequested();
        return await FetchCoreAsync(player, token).ConfigureAwait(false);
    }

    protected abstract Task<LyricsDocument?> FetchCoreAsync(PlayerState player, CancellationToken cancellationToken);

    public void Dispose() => HttpClient.Dispose();
}
