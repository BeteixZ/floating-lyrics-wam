using System.Net.Http;
using System.Text.Json;
using AppleMusicLyrics.Core.Abstractions;
using AppleMusicLyrics.Core.Matching;
using AppleMusicLyrics.Core.Models;

namespace AppleMusicLyrics.Infrastructure.Windows.Catalog;

/// <summary>
/// Uses the public iTunes Search API to find songs by title and artist, verify cached ids
/// and retrieve local names for a matched song. No account or developer token is needed.
/// </summary>
public sealed class ITunesCatalogSongResolver : ICatalogSongResolver, IDisposable
{
    internal const int MaxCacheEntries = 2048;
    // Bounds cached-id verification to two lookup requests per storefront for each track.
    private const int LookupBatchSize = 100;
    internal const int MaxVerifiedLookupIds = 200;
    public const string DefaultStorefronts = "us,cn,jp,gb";

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly IReadOnlyList<string> _storefronts;
    private readonly string? _cachePath;
    private readonly Dictionary<string, string[]> _cache = new(StringComparer.Ordinal);
    // Insertion order for eviction. A Dictionary reuses a removed entry's slot for the next insert,
    // so its enumeration order is not insertion order: evicting Keys.First() once full removed the
    // entry added just before, and new tracks never stayed cached.
    private readonly LinkedList<string> _cacheOrder = new();
    // Session-only: new lyric files can appear at any time, so misses are never persisted.
    private readonly Dictionary<string, HashSet<long>> _verifiedMisses = new(StringComparer.Ordinal);
    // A normal search also returns partial matches. Only an exact recording may supply
    // different names. Keep that evidence separate from the persisted ranked id lists.
    private readonly Dictionary<string, long?> _exactSearchIds = new(StringComparer.Ordinal);
    private readonly Dictionary<long, ChinaRecording?> _chinaRecordings = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _cacheLoaded;

    public ITunesCatalogSongResolver(
        string? storefronts = null,
        string? cachePath = null,
        double timeoutSeconds = 3.0,
        HttpMessageHandler? messageHandler = null)
    {
        _storefronts = ParseStorefronts(storefronts);
        _cachePath = cachePath;
        _ownsHttpClient = true;
        _httpClient = messageHandler is null ? new HttpClient() : new HttpClient(messageHandler, disposeHandler: false);
        _httpClient.Timeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 0.5, 15.0));
        _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "AppleMusicLyrics");
    }

    public Task<IReadOnlyList<string>> ResolveLyricsIdCandidatesAsync(
        PlayerState player, CancellationToken cancellationToken = default) =>
        ResolveLyricsIdCandidatesAsync(player, refresh: false, cancellationToken);

    public Task<IReadOnlyList<string>> RefreshLyricsIdCandidatesAsync(
        PlayerState player, CancellationToken cancellationToken = default) =>
        ResolveLyricsIdCandidatesAsync(player, refresh: true, cancellationToken);

    private async Task<IReadOnlyList<string>> ResolveLyricsIdCandidatesAsync(
        PlayerState player, bool refresh, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(player.Title) || _storefronts.Count == 0)
        {
            return Array.Empty<string>();
        }

        var key = BuildCacheKey(player);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            EnsureCacheLoaded();
            if (!refresh && _cache.TryGetValue(key, out var cached))
            {
                return cached;
            }
            if (refresh)
            {
                _verifiedMisses.Remove("verified|" + key);
                if (_exactSearchIds.Remove(key, out var previous) && previous.HasValue)
                    _chinaRecordings.Remove(previous.Value);
            }

            var resolved = await QueryStorefrontsAsync(player, cancellationToken).ConfigureAwait(false);
            if (resolved.Count == 0)
            {
                return Array.Empty<string>();
            }

            var lyricsIds = resolved.ToArray();
            RememberIds(key, lyricsIds);
            SaveCache();
            return lyricsIds;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<CatalogSongNames?> ResolveChinaNamesAsync(
        PlayerState player, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_storefronts.Count == 0 || string.IsNullOrWhiteSpace(player.Title) || string.IsNullOrWhiteSpace(player.Artist)
            || !double.IsFinite(player.Duration) || player.Duration <= 0) return null;

        // Bound the entire optional lookup, even if multiple storefronts are configured.
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(_httpClient.Timeout);
        var token = budget.Token;
        var key = BuildCacheKey(player);
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            EnsureCacheLoaded();
            long? id;
            if (_cache.TryGetValue("verified|" + key, out var verified) && verified.Length > 0)
                id = CatalogLyricsId.ToCatalogId(verified[0]);
            else if (!_exactSearchIds.TryGetValue(key, out id))
            {
                // A confident local file can skip catalog search altogether. Older on-disk
                // search entries also lack the distinction between partial and exact hits.
                await QueryStorefrontsAsync(player, token).ConfigureAwait(false);
                id = _exactSearchIds[key];
            }
            if (id is not > 0) return null;
            if (!_chinaRecordings.TryGetValue(id.Value, out var recording))
            {
                recording = await LookupChinaRecordingAsync(id.Value, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (_chinaRecordings.Count >= MaxCacheEntries) _chinaRecordings.Clear();
                _chinaRecordings[id.Value] = recording;
            }
            return recording is not null && LyricsMatchPolicy.IsRecordingDurationCompatible(player.Duration, recording.Seconds)
                ? recording.Names : null;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<ChinaRecording?> LookupChinaRecordingAsync(long id, CancellationToken token)
    {
        var url = $"https://itunes.apple.com/lookup?id={id}&country=cn";
        using var response = await _httpClient.GetAsync(url, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
        if (!json.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            throw new JsonException("Invalid Apple catalog lookup response.");
        foreach (var item in results.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("trackId", out var track)
                || track.ValueKind != JsonValueKind.Number || !track.TryGetInt64(out var trackId) || trackId != id
                || !item.TryGetProperty("trackTimeMillis", out var duration) || duration.ValueKind != JsonValueKind.Number
                || !duration.TryGetInt64(out var millis) || millis <= 0) continue;
            var title = TryGetString(item, "trackName")?.Trim();
            var artist = TryGetString(item, "artistName")?.Trim();
            if (!string.IsNullOrEmpty(title) && !string.IsNullOrEmpty(artist))
                return new ChinaRecording(new CatalogSongNames(title, artist), millis / 1000.0);
        }
        return null;
    }

    public async Task<IReadOnlyList<string>> VerifyCachedLyricsIdsAsync(
        PlayerState player, IReadOnlyList<string> lyricsIds, CancellationToken cancellationToken = default)
    {
        var ids = lyricsIds.Select(CatalogLyricsId.ToCatalogId).OfType<long>().Distinct().ToArray();
        if (ids.Length == 0)
            return Array.Empty<string>();

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureCacheLoaded();
            // A search hit is not evidence that any of these particular ids was verified.
            // Keep lookup evidence separate and return only ids in the caller's requested set.
            var key = "verified|" + BuildCacheKey(player);
            if (_cache.TryGetValue(key, out var cached))
            {
                var requested = ids.ToHashSet();
                var hits = cached.Where(id => CatalogLyricsId.ToCatalogId(id) is { } value && requested.Contains(value)).ToArray();
                if (hits.Length > 0)
                    return hits;
            }

            // Ids already proven absent for this track are not looked up again, and each call
            // checks only the most recently cached files. Apple Music writes the playing song's
            // lyric file when it starts, so it sits at the front of the caller's newest-first list.
            _verifiedMisses.TryGetValue(key, out var misses);
            var pending = ids.Where(id => misses is null || !misses.Contains(id))
                .Take(MaxVerifiedLookupIds).ToArray();
            if (pending.Length == 0)
                return Array.Empty<string>();

            var failures = new List<Exception>();
            foreach (var batch in pending.Chunk(LookupBatchSize))
            {
                var batchComplete = true;
                foreach (var storefront in _storefronts)
                {
                    var url = "https://itunes.apple.com/lookup?id=" + string.Join(',', batch)
                        + "&country=" + Uri.EscapeDataString(storefront);
                    JsonDocument json;
                    try
                    {
                        using var response = await _httpClient.GetAsync(url, cancellationToken).ConfigureAwait(false);
                        response.EnsureSuccessStatusCode();
                        json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
                    }
                    catch (Exception error) when (error is HttpRequestException or JsonException
                        || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
                    {
                        // One storefront (for example a rate-limited one) must not hide another's answer.
                        failures.Add(error);
                        batchComplete = false;
                        continue;
                    }

                    using var _ = json;
                    if (!json.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
                        continue;

                    var matches = results.EnumerateArray()
                        .Select(result => CreateCandidate(player, result))
                        .OfType<CatalogCandidate>()
                        .Where(candidate => candidate.IsStrongMatch
                            && candidate.DurationDelta <= LyricsMatchPolicy.DurationToleranceSeconds
                            && CatalogLyricsId.ToCatalogId(candidate.LyricsId) is { } id && batch.Contains(id))
                        .OrderByDescending(candidate => candidate.Score)
                        .ThenBy(candidate => candidate.DurationDelta)
                        .Select(candidate => candidate.LyricsId).Distinct().ToArray();
                    if (matches.Length == 0)
                        continue;

                    var proven = cached is null ? matches : matches.Concat(cached).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    RememberIds(key, proven);
                    // Verified ids also answer later searches, but a plain search never seeds
                    // the verification cache in the opposite direction.
                    var searchKey = BuildCacheKey(player);
                    _cache.TryGetValue(searchKey, out var searched);
                    RememberIds(searchKey, searched is null ? matches
                        : matches.Concat(searched).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
                    SaveCache();
                    return matches;
                }

                // Remember a miss only when every storefront answered for this batch, so a
                // transient failure is retried rather than mistaken for a definitive absence.
                if (batchComplete)
                    RememberVerifiedMisses(key, batch);
            }

            if (failures.Count > 0)
                throw new AggregateException("Apple catalog lookup could not verify cached lyric ids.", failures);
            return Array.Empty<string>();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<List<string>> QueryStorefrontsAsync(PlayerState player, CancellationToken cancellationToken)
    {
        var ranked = new List<CatalogCandidate>();

        foreach (var storefront in _storefronts)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var candidates = await QueryStorefrontAsync(player, storefront, cancellationToken).ConfigureAwait(false);
            ranked.AddRange(candidates);

            // Keep ordinary search cheap. If these ids are not cached locally, the runtime
            // separately verifies its actual cached ids across storefronts through lookup.
            if (candidates.Any(candidate => candidate.IsStrongMatch))
            {
                break;
            }
        }

        var ordered = ranked
            .OrderByDescending(candidate => candidate.Score)
            .ThenBy(candidate => candidate.DurationDelta)
            .ToArray();
        var exact = ordered.FirstOrDefault(candidate => candidate.IsStrongMatch
            && candidate.DurationDelta <= LyricsMatchPolicy.DurationToleranceSeconds);
        if (_exactSearchIds.Count >= MaxCacheEntries) _exactSearchIds.Clear();
        _exactSearchIds[BuildCacheKey(player)] = CatalogLyricsId.ToCatalogId(exact?.LyricsId);
        return ordered.Select(candidate => candidate.LyricsId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task<List<CatalogCandidate>> QueryStorefrontAsync(
        PlayerState player,
        string storefront,
        CancellationToken cancellationToken)
    {
        var term = string.Join(' ', new[] { player.Artist, player.Title }
            .Where(part => !string.IsNullOrWhiteSpace(part)));

        var url = "https://itunes.apple.com/search"
            + $"?term={Uri.EscapeDataString(term)}"
            + "&entity=song&limit=25"
            + $"&country={Uri.EscapeDataString(storefront)}";

        using var response = await _httpClient.GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"iTunes Search returned {(int)response.StatusCode}");
        }

        var payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        using var json = JsonDocument.Parse(payload);
        if (!json.RootElement.TryGetProperty("results", out var results) ||
            results.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var candidates = new List<CatalogCandidate>();
        foreach (var result in results.EnumerateArray())
        {
            var candidate = CreateCandidate(player, result);
            if (candidate is not null)
            {
                candidates.Add(candidate);
            }
        }

        return candidates;
    }

    private static CatalogCandidate? CreateCandidate(PlayerState player, JsonElement result)
    {
        if (!result.TryGetProperty("trackId", out var trackIdElement) ||
            !trackIdElement.TryGetInt64(out var trackId))
        {
            return null;
        }

        var trackName = TryGetString(result, "trackName");
        var artistName = TryGetString(result, "artistName");
        var collectionName = TryGetString(result, "collectionName");
        var trackSeconds = result.TryGetProperty("trackTimeMillis", out var millis) && millis.TryGetInt64(out var value)
            ? value / 1000.0
            : 0.0;

        var titleScore = ScoreText(player.Title, trackName, exact: 40, partial: 18);
        if (titleScore == 0)
        {
            return null;
        }

        var artistScore = ScoreText(player.Artist, artistName, exact: 30, partial: 14);
        if (artistScore == 0)
        {
            return null;
        }
        var albumScore = ScoreText(player.Album, collectionName, exact: 20, partial: 8);

        var durationDelta = player.Duration > 0 && trackSeconds > 0
            ? Math.Abs(trackSeconds - player.Duration)
            : double.MaxValue;
        if (double.IsFinite(player.Duration) && player.Duration > 0
            && double.IsFinite(trackSeconds) && trackSeconds > 0
            && durationDelta > LyricsMatchPolicy.DurationToleranceSeconds)
        {
            // A shared title can name different recordings or an intro and a full song. Such
            // a catalog id must not verify a local candidate or stop later storefront lookups.
            return null;
        }
        var durationScore = durationDelta switch
        {
            <= 1.0 => 20,
            <= 3.0 => 12,
            <= 6.0 => 5,
            _ => 0,
        };

        return new CatalogCandidate(
            LyricsId: CatalogLyricsId.FromCatalogId(trackId),
            Score: titleScore + artistScore + albumScore + durationScore,
            DurationDelta: durationDelta,
            IsStrongMatch: titleScore == 40 && artistScore == 30);
    }

    private static int ScoreText(string? left, string? right, int exact, int partial)
    {
        return MetadataMatching.Score(left, right, exact, partial);
    }

    private static string NormalizeText(string? value)
    {
        return MetadataMatching.Normalize(value);
    }

    private static string? TryGetString(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static string BuildCacheKey(PlayerState player)
    {
        return string.Join(
            "|",
            "v2",
            NormalizeText(player.Title),
            NormalizeText(player.Artist),
            NormalizeText(player.Album),
            ((int)Math.Round(player.Duration)).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static IReadOnlyList<string> ParseStorefronts(string? storefronts)
    {
        return (string.IsNullOrWhiteSpace(storefronts) ? DefaultStorefronts : storefronts)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(storefront => storefront.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private void EnsureCacheLoaded()
    {
        if (_cacheLoaded)
        {
            return;
        }

        _cacheLoaded = true;
        if (string.IsNullOrWhiteSpace(_cachePath) || !File.Exists(_cachePath))
        {
            return;
        }

        try
        {
            var entries = JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(_cachePath));
            if (entries is null)
            {
                return;
            }

            foreach (var (key, value) in entries)
            {
                if (_cache.TryAdd(key, value)) _cacheOrder.AddLast(key);
            }

            while (_cache.Count > MaxCacheEntries && _cacheOrder.First is { } oldest)
            {
                _cache.Remove(oldest.Value);
                _cacheOrder.RemoveFirst();
            }
        }
        catch (Exception)
        {
            // A corrupt cache is not worth reporting: it only costs one extra lookup.
        }
    }

    private void RememberVerifiedMisses(string key, IEnumerable<long> ids)
    {
        if (!_verifiedMisses.TryGetValue(key, out var misses))
        {
            if (_verifiedMisses.Count >= MaxCacheEntries)
                _verifiedMisses.Clear();
            _verifiedMisses[key] = misses = [];
        }
        misses.UnionWith(ids);
    }

    private void RememberIds(string key, string[] ids)
    {
        if (!_cache.ContainsKey(key))
        {
            while (_cache.Count >= MaxCacheEntries && _cacheOrder.First is { } oldest)
            {
                _cache.Remove(oldest.Value);
                _cacheOrder.RemoveFirst();
            }
            _cacheOrder.AddLast(key);
        }
        _cache[key] = ids;
    }

    private void SaveCache()
    {
        if (string.IsNullOrWhiteSpace(_cachePath))
        {
            return;
        }

        try
        {
            var directory = Path.GetDirectoryName(_cachePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temporaryPath = _cachePath + ".tmp";
            try
            {
                // Written oldest first, so the next load restores the eviction order.
                File.WriteAllText(temporaryPath, JsonSerializer.Serialize(
                    _cacheOrder.ToDictionary(key => key, key => _cache[key], StringComparer.Ordinal)));
                File.Move(temporaryPath, _cachePath, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
        }
        catch (Exception)
        {
        }
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }

        _gate.Dispose();
    }

    private sealed record CatalogCandidate(string LyricsId, int Score, double DurationDelta, bool IsStrongMatch);
    private sealed record ChinaRecording(CatalogSongNames Names, double Seconds);
}
