using AppleMusicLyrics.Application.Services;
using AppleMusicLyrics.Core.Abstractions;
using AppleMusicLyrics.Core.Models;
using AppleMusicLyrics.Core.Sync;
using AppleMusicLyrics.Infrastructure.Windows.External;
using Xunit;

namespace AppleMusicLyrics.Tests.Services;

public sealed class OnlineLyricsSettingsTests
{
    private static readonly PlayerState Track = new("Song", "Artist", "Album", 3, 180, true);
    private static readonly LyricsDocument Lyrics = new("QQ_1", "ok", "qqmusic:1", DateTimeOffset.UtcNow,
        [new LyricsLine(1, 8, "A synthetic lyric line")], 180);

    [Fact]
    public async Task OfflinePlaybackAndPickerReadOnlyTheEnabledCacheEvenOnRefresh()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AppleMusicLyrics.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            var cache = new ExternalLyricsCache(directory);
            cache.Configure(true, 1);
            var sources = new Sources();
            using var cached = new CachedExternalLyricsProvider(sources, cache);
            await using var runtime = sources.CreateRuntime(cached);
            runtime.ConfigureOnlineSources(false, false);

            var empty = await runtime.SnapshotAsync();
            Assert.Null((await runtime.SnapshotAsync()).Document);
            Assert.Empty((await runtime.SearchLyricsChoicesAsync(empty, refresh: true)).Choices);
            cache.Store(sources.Name, Track, Lyrics);
            var path = Assert.Single(Directory.GetFiles(directory));
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-1));
            var written = File.GetLastWriteTimeUtc(path);

            runtime.ConfigureOnlineSources(false, false, cacheEnabled: false);
            Assert.Empty((await runtime.SearchLyricsChoicesAsync(empty, refresh: true)).Choices);
            await runtime.SnapshotAsync();
            Assert.Null((await runtime.SnapshotAsync()).Document);
            runtime.ConfigureOnlineSources(false, false, cacheEnabled: true);
            await runtime.SnapshotAsync();
            Assert.Equal(Lyrics.LyricsId, (await runtime.SnapshotAsync()).Document?.LyricsId);

            var choice = Assert.Single((await runtime.SearchLyricsChoicesAsync(empty, refresh: true)).Choices);
            Assert.Equal(Lyrics.LyricsId, choice.Document.LyricsId);
            Assert.True(runtime.RequestLyricsRefresh(empty.TrackGeneration));
            await runtime.SnapshotAsync();
            Assert.Equal(Lyrics.LyricsId, (await runtime.SnapshotAsync()).Document?.LyricsId);
            Assert.Equal(written, File.GetLastWriteTimeUtc(path));

            cache.Configure(false, 1);
            Assert.Empty((await runtime.SearchLyricsChoicesAsync(empty, refresh: false)).Choices);
            Assert.Empty(sources.CatalogRequests);
            Assert.Empty(sources.ExternalRequests);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ReopeningOneSourceRechecksOnlyTheCurrentTrackAndDoesNotUndoAManualSelection()
    {
        var sources = new Sources();
        await using var runtime = sources.CreateRuntime();
        runtime.ConfigureOnlineSources(false, false);
        var first = await runtime.SnapshotAsync();
        Assert.Null((await runtime.SnapshotAsync()).Document);
        Assert.Empty(sources.ExternalRequests);

        runtime.ConfigureOnlineSources(false, true);
        await runtime.SnapshotAsync();
        var online = await runtime.SnapshotAsync();
        Assert.Equal(first.TrackGeneration, online.TrackGeneration);
        Assert.Equal(Lyrics.LyricsId, online.Document?.LyricsId);
        Assert.Single(sources.ExternalRequests);
        Assert.Empty(sources.CatalogRequests);

        var choice = new LyricsChoice(Lyrics with { LyricsId = "chosen" }, LyricsResolutionSource.ExternalProvider);
        Assert.True(runtime.RequestLyricsSelection(first.TrackGeneration, choice));
        Assert.True((await runtime.SnapshotAsync()).IsManualSelection);
        runtime.ConfigureOnlineSources(true, false);
        var selected = await runtime.SnapshotAsync();
        Assert.True(selected.IsManualSelection);
        Assert.Equal("chosen", selected.Document?.LyricsId);

        Assert.True(runtime.RequestLyricsSelection(first.TrackGeneration, null));
        await runtime.SnapshotAsync();
        Assert.Single(sources.CatalogRequests);
        Assert.Single(sources.ExternalRequests);
    }

    [Fact]
    public async Task DisablingAccessCancelsInFlightPlaybackAndPickerRequestsBeforeTheNextPoll()
    {
        var sources = new Sources { WaitForCancellation = true };
        await using var runtime = sources.CreateRuntime();
        var current = await runtime.SnapshotAsync();
        var picker = runtime.SearchLyricsChoicesAsync(current, refresh: true);
        Assert.Equal(2, sources.CatalogRequests.Count);
        Assert.Single(sources.ExternalRequests);

        runtime.ConfigureOnlineSources(true, false);
        Assert.True(sources.ExternalRequests[0].IsCancellationRequested);
        Assert.All(sources.CatalogRequests, token => Assert.False(token.IsCancellationRequested));
        runtime.ConfigureOnlineSources(false, false);
        Assert.All(sources.CatalogRequests, token => Assert.True(token.IsCancellationRequested));
        var results = await picker.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Empty(results.Choices);
        Assert.Equal(0, results.FailedSources);
        await runtime.SnapshotAsync();
        await runtime.SnapshotAsync();
        Assert.Equal(2, sources.CatalogRequests.Count);
        Assert.Single(sources.ExternalRequests);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task PlaybackAndPickerUseChinaNamesOnlyWithCatalogAccessAndFallBackOnFailure(bool enabled, bool fail)
    {
        var sources = new Sources { FailNames = fail };
        using var provider = new PlatformProbe();
        await using var runtime = sources.CreateRuntime(provider);
        runtime.ConfigureOnlineSources(enabled, true);
        var frame = await runtime.SnapshotAsync();
        var resolved = await runtime.SnapshotAsync();
        Assert.Equal(Track.Title, resolved.Player?.Title);
        Assert.Equal(Track.Artist, resolved.Player?.Artist);
        Assert.Equal(Lyrics.LyricsId, resolved.Document?.LyricsId);
        var picker = await runtime.SearchLyricsChoicesAsync(frame, refresh: true);
        Assert.Equal(0, picker.FailedSources);
        var expected = enabled && !fail ? Track with { Title = "歌名", Artist = "歌手" } : Track;
        Assert.Equal([expected, expected with { Position = frame.Player!.Position }], provider.Queries);
        Assert.Equal(enabled ? 2 : 0, sources.NameRequests.Count);
        runtime.ConfigureOnlineSources(true, false);
        await runtime.SearchLyricsChoicesAsync(frame, refresh: true);
        Assert.Equal(enabled ? 2 : 0, sources.NameRequests.Count);
        Assert.Equal(2, provider.Queries.Count);
    }

    [Fact]
    public async Task ClosingTheCatalogDuringALocalizedQueryCancelsOnlyTheLookup()
    {
        var sources = new Sources { DelayNames = true };
        using var provider = new PlatformProbe();
        await using var runtime = sources.CreateRuntime(provider);
        var frame = await runtime.SnapshotAsync();
        var picker = runtime.SearchLyricsChoicesAsync(frame, refresh: true);
        Assert.Equal(2, sources.NameRequests.Count);
        runtime.ConfigureOnlineSources(false, true);
        Assert.All(sources.NameRequests, token => Assert.True(token.IsCancellationRequested));
        Assert.Equal(0, (await picker.WaitAsync(TimeSpan.FromSeconds(3))).FailedSources);
        Assert.All(provider.Queries, query => Assert.Equal(Track, query with { Position = Track.Position }));
        Assert.NotEmpty(provider.Queries);
    }

    private sealed class PlatformProbe : PlatformLyricsProvider
    {
        public override string Name => "probe";
        public System.Collections.Concurrent.ConcurrentQueue<PlayerState> Queries { get; } = new();

        protected override Task<LyricsDocument?> FetchCoreAsync(PlayerState player, CancellationToken cancellationToken)
        {
            Queries.Enqueue(player);
            return Task.FromResult<LyricsDocument?>(Lyrics);
        }
    }

    private sealed class Sources : IPlayerSessionProvider, IPlayerMatchedLyricsProvider, ICatalogSongResolver, IExternalLyricsProvider
    {
        public string Name => "QQ Music";
        public List<CancellationToken> CatalogRequests { get; } = [];
        public List<CancellationToken> ExternalRequests { get; } = [];
        public List<CancellationToken> NameRequests { get; } = [];
        public bool FailNames { get; init; }
        public bool DelayNames { get; init; }
        public bool WaitForCancellation { get; init; }

        public LyricsRuntimeService CreateRuntime(IExternalLyricsProvider? provider = null) =>
            new(this, this, new LyricsSynchronizer(), catalogResolver: this) { ExternalLyricsProviders = [provider ?? this] };

        public Task<PlayerState?> GetCurrentPlayerStateAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<PlayerState?>(Track);

        public Task<LyricsDocument?> GetLatestLyricsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<LyricsDocument?>(null);

        public Task<IReadOnlyList<LyricsMatch>> FindCandidatesAsync(PlayerState player, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<LyricsMatch>>([]);

        public async Task<CatalogSongNames?> ResolveChinaNamesAsync(PlayerState player, CancellationToken cancellationToken)
        {
            NameRequests.Add(cancellationToken);
            if (DelayNames) await Task.Delay(Timeout.Infinite, cancellationToken);
            if (FailNames) throw new HttpRequestException("offline");
            return new("歌名", "歌手");
        }

        public async Task<IReadOnlyList<string>> ResolveLyricsIdCandidatesAsync(PlayerState player, CancellationToken cancellationToken = default)
        {
            CatalogRequests.Add(cancellationToken);
            if (WaitForCancellation) await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        }

        public async Task<LyricsDocument?> FetchAsync(PlayerState player, CancellationToken cancellationToken = default)
        {
            ExternalRequests.Add(cancellationToken);
            if (WaitForCancellation) await Task.Delay(Timeout.Infinite, cancellationToken);
            return Lyrics;
        }
    }
}
