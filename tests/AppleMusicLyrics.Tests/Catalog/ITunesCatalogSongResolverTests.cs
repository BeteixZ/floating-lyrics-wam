using System.Net;
using System.Net.Http;
using AppleMusicLyrics.Core.Matching;
using AppleMusicLyrics.Core.Models;
using AppleMusicLyrics.Infrastructure.Windows.Catalog;
using Xunit;

namespace AppleMusicLyrics.Tests.Catalog;

public sealed class ITunesCatalogSongResolverTests
{
    private static readonly PlayerState FishLeong = new("會呼吸的痛", "Fish Leong", "崇拜", 61, 272.973, true);
    private const string PlayingRelease = """
        {"results":[{"trackId":1097016179,"trackName":"會呼吸的痛","artistName":"Fish Leong","collectionName":"崇拜","trackTimeMillis":272973}]}
        """;

    [Fact]
    public async Task ChinaNamesReuseTheExactIdAndShareOneLookupAcrossProviders()
    {
        var handler = new StorefrontHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/search") return PlayingRelease;
            Assert.Equal("/lookup?id=1097016179&country=cn", request.RequestUri.PathAndQuery);
            return """
                {"results":[{"trackId":1,"trackName":"wrong","artistName":"wrong","trackTimeMillis":272973},
                  {"trackId":1097016179,"trackName":"会呼吸的痛","artistName":"梁静茹","trackTimeMillis":272973}]}
                """;
        });
        using var resolver = new ITunesCatalogSongResolver(messageHandler: handler);
        Assert.Equal(["AP_1097016179"], await resolver.ResolveLyricsIdCandidatesAsync(FishLeong));
        var names = await resolver.ResolveChinaNamesAsync(FishLeong);
        Assert.Equal("会呼吸的痛", names?.Title);
        Assert.Equal("梁静茹", names?.Artist);
        Assert.Equal(names, await resolver.ResolveChinaNamesAsync(FishLeong with { Position = 78 }));
        Assert.Equal(2, handler.RequestCount);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            resolver.ResolveChinaNamesAsync(FishLeong, new CancellationToken(true)));
    }

    [Theory]
    [InlineData(1, 272973, "梁静茹")]
    [InlineData(1097016179, 282973, "梁静茹")]
    [InlineData(1097016179, 0, "梁静茹")]
    [InlineData(1097016179, 272973, " ")]
    public async Task ChinaNamesRequireSameTrackCompatibleAudioAndBothNames(long id, int millis, string artist)
    {
        var handler = new StorefrontHandler(request => request.RequestUri!.AbsolutePath == "/search" ? PlayingRelease
            : $$"""{"results":[{"trackId":{{id}},"trackName":"会呼吸的痛","artistName":"{{artist}}","trackTimeMillis":{{millis}}}]}""");
        using var resolver = new ITunesCatalogSongResolver(messageHandler: handler);
        Assert.Null(await resolver.ResolveChinaNamesAsync(FishLeong));
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task ChinaNamesDoNotTrustPartialSearchMatches()
    {
        var handler = new StubHandler(PlayingRelease.Replace("會呼吸的痛", "會呼吸的痛 (现场)"));
        using var resolver = new ITunesCatalogSongResolver("us", messageHandler: handler);
        Assert.NotEmpty(await resolver.ResolveLyricsIdCandidatesAsync(FishLeong));
        Assert.Null(await resolver.ResolveChinaNamesAsync(FishLeong));
        Assert.Equal(1, handler.RequestCount);
    }

    [Theory]
    [InlineData("Welcome to Taichung City", "Flesh Juicer", 103222, 1545337667, true)]
    [InlineData("Welcome to Taichung City", "Flesh Juicer", 183111, 1545337667, false)]
    [InlineData("Welcome to Taichung City", "Flesh Juicer", 0, 1545337667, false)]
    [InlineData("Welcome to Taichung City", "Another Artist", 103222, 1545337667, false)]
    [InlineData("Another Song", "Flesh Juicer", 103222, 1545337667, false)]
    [InlineData("Welcome to Taichung City", "Flesh Juicer", 103222, 1545337668, false)]
    public async Task VerifyCachedLyricsIdsAsync_RequiresRequestedIdAndExactMetadataAndAudioDuration(
        string title, string artist, int milliseconds, long id, bool accepted)
    {
        var handler = new StorefrontHandler(request =>
        {
            Assert.Equal("/lookup", request.RequestUri!.AbsolutePath);
            Assert.Contains("id=1545337667", request.RequestUri.Query);
            return System.Text.Json.JsonSerializer.Serialize(new
            {
                results = new[] { new { trackId = id, trackName = title, artistName = artist,
                    collectionName = "Golden Taizi Bro", trackTimeMillis = milliseconds } },
            });
        });
        using var resolver = new ITunesCatalogSongResolver("us", messageHandler: handler);
        var player = new PlayerState("Welcome to Taichung City", "Flesh Juicer", "Golden Taizi Bro", 33, 103.222, true);

        var result = await resolver.VerifyCachedLyricsIdsAsync(player, ["AP_1545337667-zh-Hant"]);

        Assert.Equal(accepted ? new[] { "AP_1545337667" } : Array.Empty<string>(), result);
        Assert.Equal(1, handler.RequestCount);
        if (accepted)
        {
            Assert.Equal(result, await resolver.ResolveLyricsIdCandidatesAsync(player));
            Assert.Equal(1, handler.RequestCount);
        }
    }

    [Fact]
    public async Task VerifyCachedLyricsIdsAsync_DoesNotReuseUnrelatedSearchOrVerificationIds()
    {
        var handler = new StorefrontHandler(request =>
        {
            var query = request.RequestUri!.Query;
            var id = request.RequestUri.AbsolutePath == "/search" ? 111
                : query.Contains("country=us", StringComparison.Ordinal) ? 0
                : query.Contains("id=222", StringComparison.Ordinal) ? 222 : 333;
            return id == 0 ? "{\"results\":[]}"
                : System.Text.Json.JsonSerializer.Serialize(new
                {
                    results = new[] { new { trackId = id, trackName = "Song", artistName = "Artist",
                        collectionName = "Album", trackTimeMillis = 180000 } },
                });
        });
        using var resolver = new ITunesCatalogSongResolver("us,cn", messageHandler: handler);
        var player = new PlayerState("Song", "Artist", "Album", 1, 180, true);

        Assert.Equal(["AP_111"], await resolver.ResolveLyricsIdCandidatesAsync(player));
        Assert.Equal(["AP_222"], await resolver.VerifyCachedLyricsIdsAsync(player, ["AP_222-zh-Hant"]));
        Assert.Equal(3, handler.RequestCount);
        Assert.Equal(["AP_222"], await resolver.VerifyCachedLyricsIdsAsync(player, ["AP_222"]));
        Assert.Equal(3, handler.RequestCount);
        Assert.Equal(["AP_333"], await resolver.VerifyCachedLyricsIdsAsync(player, ["AP_333"]));
        Assert.Equal(5, handler.RequestCount);
        Assert.Equal(["AP_222"], await resolver.VerifyCachedLyricsIdsAsync(player, ["AP_222"]));
        Assert.Equal(5, handler.RequestCount);
    }

    [Fact]
    public async Task VerifyCachedLyricsIdsAsync_ContinuesAfterAFailedStorefrontAndRetriesItLater()
    {
        var handler = new StorefrontHandler(request => request.RequestUri!.Query.Contains("country=us", StringComparison.Ordinal)
            ? throw new HttpRequestException("rate limited", null, HttpStatusCode.TooManyRequests)
            : System.Text.Json.JsonSerializer.Serialize(new
            {
                results = new[] { new { trackId = 222, trackName = "Song", artistName = "Artist",
                    collectionName = "Album", trackTimeMillis = 180000 } },
            }));
        using var resolver = new ITunesCatalogSongResolver("us,cn", messageHandler: handler);
        var player = new PlayerState("Song", "Artist", "Album", 1, 180, true);

        Assert.Equal(["AP_222"], await resolver.VerifyCachedLyricsIdsAsync(player, ["AP_222"]));
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task VerifyCachedLyricsIdsAsync_ReportsFailuresWithoutRememberingThemAsMisses()
    {
        var failing = true;
        var handler = new StorefrontHandler(_ => failing
            ? throw new HttpRequestException("offline")
            : "{\"results\":[]}");
        using var resolver = new ITunesCatalogSongResolver("us", messageHandler: handler);
        var player = new PlayerState("Song", "Artist", "Album", 1, 180, true);

        await Assert.ThrowsAsync<AggregateException>(() => resolver.VerifyCachedLyricsIdsAsync(player, ["AP_222"]));
        failing = false;
        Assert.Empty(await resolver.VerifyCachedLyricsIdsAsync(player, ["AP_222"]));
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task VerifyCachedLyricsIdsAsync_BoundsRequestsAndSkipsKnownMisses()
    {
        var handler = new StorefrontHandler(_ => "{\"results\":[]}");
        using var resolver = new ITunesCatalogSongResolver("us,cn", messageHandler: handler);
        var player = new PlayerState("Song", "Artist", "Album", 1, 180, true);
        var cached = Enumerable.Range(1, 1000).Select(id => "AP_" + id).ToArray();

        Assert.Empty(await resolver.VerifyCachedLyricsIdsAsync(player, cached));
        // Two batches of 100 ids, each looked up in two storefronts.
        Assert.Equal(4, handler.RequestCount);
        Assert.Empty(await resolver.VerifyCachedLyricsIdsAsync(player, cached.Take(ITunesCatalogSongResolver.MaxVerifiedLookupIds).ToArray()));
        Assert.Equal(4, handler.RequestCount);
    }

    [Fact]
    public void CatalogLyricsId_RoundTripsTheCatalogSongId()
    {
        Assert.Equal("AP_1892545101", CatalogLyricsId.FromCatalogId(1892545101));
        Assert.Equal(1892545101, CatalogLyricsId.ToCatalogId("AP_1892545101"));
        Assert.Equal(6808333042, CatalogLyricsId.ToCatalogId("AP_6808333042-en"));
        Assert.Equal(6808333042, CatalogLyricsId.ToCatalogId("AP_6808333042-zh-Hant"));
        Assert.True(CatalogLyricsId.Matches("AP_6808333042-en", "AP_6808333042"));
        Assert.False(CatalogLyricsId.Matches("AP_6808333042-en", "AP_6808333048"));
        Assert.Null(CatalogLyricsId.ToCatalogId("1892545101"));
        Assert.Null(CatalogLyricsId.ToCatalogId("AP_not-a-number"));
        Assert.Null(CatalogLyricsId.ToCatalogId("AP_6808333042-"));
        Assert.Null(CatalogLyricsId.ToCatalogId(null));
    }

    [Fact]
    public async Task ResolveLyricsIdCandidatesAsync_RanksTheMatchingReleaseFirst()
    {
        // Shaped after a real response: the same recording appears several times under different
        // catalog ids, which is exactly why duration alone cannot pick the right cache file.
        var handler = new StubHandler("""
        {
          "resultCount": 3,
          "results": [
            {"trackId": 6784831924, "trackName": "I Feel So Free", "artistName": "Madonna",
             "collectionName": "I Feel So Free - Single", "trackTimeMillis": 303530},
            {"trackId": 1892545101, "trackName": "I Feel So Free", "artistName": "Madonna",
             "collectionName": "CONFESSIONS II", "trackTimeMillis": 299480},
            {"trackId": 6767687986, "trackName": "I Feel So Free (Peggy Gou Energy Mix)",
             "artistName": "Madonna & Peggy Gou",
             "collectionName": "I Feel So Free (Peggy Gou Energy Mix) - Single", "trackTimeMillis": 267510}
          ]
        }
        """);

        using var resolver = new ITunesCatalogSongResolver("us", cachePath: null, messageHandler: handler);
        var player = new PlayerState("I Feel So Free", "Madonna", "CONFESSIONS II", 10.0, 299.48, true);

        var candidates = await resolver.ResolveLyricsIdCandidatesAsync(player);

        Assert.Equal("AP_1892545101", candidates[0]);
        Assert.Contains("AP_6784831924", candidates);
    }

    [Fact]
    public async Task ResolveLyricsIdCandidatesAsync_StopsAtTheFirstStorefrontThatMatches()
    {
        var handler = new StubHandler("""
        {"resultCount": 1, "results": [
          {"trackId": 1, "trackName": "Song", "artistName": "Artist",
           "collectionName": "Album", "trackTimeMillis": 180000}
        ]}
        """);

        using var resolver = new ITunesCatalogSongResolver("us,cn,jp,gb", cachePath: null, messageHandler: handler);
        var player = new PlayerState("Song", "Artist", "Album", 0.0, 180.0, true);

        var candidates = await resolver.ResolveLyricsIdCandidatesAsync(player);

        Assert.Equal(["AP_1"], candidates);
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task ResolveLyricsIdCandidatesAsync_CachesResultsSoARepeatIsOffline()
    {
        var cachePath = Path.Combine(Path.GetTempPath(), "AppleMusicLyrics.Tests", Guid.NewGuid().ToString("N"), "catalog.json");
        var handler = new StubHandler("""
        {"resultCount": 1, "results": [
          {"trackId": 42, "trackName": "Song", "artistName": "Artist",
           "collectionName": "Album", "trackTimeMillis": 180000}
        ]}
        """);

        var player = new PlayerState("Song", "Artist", "Album", 0.0, 180.0, true);

        try
        {
            using (var resolver = new ITunesCatalogSongResolver("us", cachePath, messageHandler: handler))
            {
                Assert.Equal(["AP_42"], await resolver.ResolveLyricsIdCandidatesAsync(player));
                Assert.Equal(["AP_42"], await resolver.ResolveLyricsIdCandidatesAsync(player));
                Assert.Equal(1, handler.RequestCount);
            }

            // A fresh resolver reads the persisted answer instead of going back to the network.
            var offline = new StubHandler(statusCode: HttpStatusCode.ServiceUnavailable);
            using (var resolver = new ITunesCatalogSongResolver("us", cachePath, messageHandler: offline))
            {
                Assert.Equal(["AP_42"], await resolver.ResolveLyricsIdCandidatesAsync(player));
                Assert.Equal(0, offline.RequestCount);
            }
        }
        finally
        {
            var directory = Path.GetDirectoryName(cachePath);
            if (directory is not null && Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ResolveLyricsIdCandidatesAsync_ThrowsWhenTheLookupFails()
    {
        var handler = new StubHandler(statusCode: HttpStatusCode.ServiceUnavailable);

        using var resolver = new ITunesCatalogSongResolver("us", cachePath: null, messageHandler: handler);
        var player = new PlayerState("Song", "Artist", "Album", 0.0, 180.0, true);

        await Assert.ThrowsAsync<HttpRequestException>(() => resolver.ResolveLyricsIdCandidatesAsync(player));
    }

    [Fact]
    public async Task ResolveLyricsIdCandidatesAsync_ThrowsWhenTheNetworkThrows()
    {
        var handler = new ThrowingHandler();

        using var resolver = new ITunesCatalogSongResolver("us", cachePath: null, messageHandler: handler);
        var player = new PlayerState("Song", "Artist", "Album", 0.0, 180.0, true);

        await Assert.ThrowsAsync<HttpRequestException>(() => resolver.ResolveLyricsIdCandidatesAsync(player));
    }

    [Fact]
    public async Task ResolveLyricsIdCandidatesAsync_IgnoresResultsWithADifferentTitle()
    {
        var handler = new StubHandler("""
        {"resultCount": 1, "results": [
          {"trackId": 7, "trackName": "A Completely Different Song", "artistName": "Artist",
           "collectionName": "Album", "trackTimeMillis": 180000}
        ]}
        """);

        using var resolver = new ITunesCatalogSongResolver("us", cachePath: null, messageHandler: handler);
        var player = new PlayerState("Song", "Artist", "Album", 0.0, 180.0, true);

        Assert.Empty(await resolver.ResolveLyricsIdCandidatesAsync(player));
    }

    [Fact]
    public async Task ResolveLyricsIdCandidatesAsync_RejectsTheFullSongForAnIntro()
    {
        var handler = new StubHandler("""
        {"resultCount": 1, "results": [
          {"trackId": 1, "trackName": "Family Tree", "artistName": "Ethel Cain",
           "collectionName": "Preacher’s Daughter", "trackTimeMillis": 430000}
        ]}
        """);
        using var resolver = new ITunesCatalogSongResolver("us", cachePath: null, messageHandler: handler);
        var player = new PlayerState("Family Tree (Intro)", "Ethel Cain", "Preacher’s Daughter", 0, 221, true);

        Assert.Empty(await resolver.ResolveLyricsIdCandidatesAsync(player));
    }

    [Fact]
    public async Task ResolveLyricsIdCandidatesAsync_RejectsADifferentArtistEvenWhenTitleAndDurationMatch()
    {
        var handler = new StubHandler("""
        {"resultCount": 1, "results": [
          {"trackId": 7, "trackName": "Song", "artistName": "Someone Else",
           "collectionName": "Album", "trackTimeMillis": 180000}
        ]}
        """);
        using var resolver = new ITunesCatalogSongResolver("us", cachePath: null, messageHandler: handler);
        var player = new PlayerState("Song", "Artist", "Album", 0, 180, true);

        Assert.Empty(await resolver.ResolveLyricsIdCandidatesAsync(player));
    }

    [Fact]
    public async Task ResolveLyricsIdCandidatesAsync_ContinuesStorefrontsAfterAnExactTitleWithTheWrongDuration()
    {
        var handler = new StorefrontHandler(request => request.RequestUri!.Query.Contains("country=us", StringComparison.Ordinal)
            ? """
              {"resultCount": 1, "results": [
                {"trackId": 1, "trackName": "Family Tree (Intro)", "artistName": "Ethel Cain",
                 "collectionName": "Preacher’s Daughter", "trackTimeMillis": 430000}
              ]}
              """
            : """
              {"resultCount": 1, "results": [
                {"trackId": 2, "trackName": "Family Tree (Intro)", "artistName": "Ethel Cain",
                 "collectionName": "Preacher’s Daughter", "trackTimeMillis": 221000}
              ]}
              """);
        using var resolver = new ITunesCatalogSongResolver("us,cn,jp", cachePath: null, messageHandler: handler);
        var player = new PlayerState("Family Tree (Intro)", "Ethel Cain", "Preacher’s Daughter", 0, 221, true);

        Assert.Equal(["AP_2"], await resolver.ResolveLyricsIdCandidatesAsync(player));
        Assert.Equal(2, handler.RequestCount);
    }

    [Fact]
    public async Task ResolveLyricsIdCandidatesAsync_IgnoresLegacyCachedIdsAndPersistsTheValidatedKey()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AppleMusicLyrics.Tests", Guid.NewGuid().ToString("N"));
        var cachePath = Path.Combine(directory, "catalog.json");
        Directory.CreateDirectory(directory);
        File.WriteAllText(cachePath, """{"familytreeintro|ethelcain|preachersdaughter|221":["AP_1"]}""");
        var handler = new StubHandler("""
        {"resultCount": 1, "results": [
          {"trackId": 2, "trackName": "Family Tree (Intro)", "artistName": "Ethel Cain",
           "collectionName": "Preacher’s Daughter", "trackTimeMillis": 221000}
        ]}
        """);
        var player = new PlayerState("Family Tree (Intro)", "Ethel Cain", "Preacher’s Daughter", 0, 221, true);
        try
        {
            using (var resolver = new ITunesCatalogSongResolver("us", cachePath, messageHandler: handler))
            {
                Assert.Equal(["AP_2"], await resolver.ResolveLyricsIdCandidatesAsync(player));
                Assert.Equal(1, handler.RequestCount);
            }
            using (var cache = System.Text.Json.JsonDocument.Parse(File.ReadAllText(cachePath)))
            {
                // Preserve the old entry without trusting it. No user cache file is deleted.
                Assert.Equal("AP_1", cache.RootElement.GetProperty("familytreeintro|ethelcain|preachersdaughter|221")[0].GetString());
                Assert.Equal("AP_2", cache.RootElement.GetProperty("v2|familytreeintro|ethelcain|preachersdaughter|221")[0].GetString());
            }
            var offline = new StubHandler(statusCode: HttpStatusCode.ServiceUnavailable);
            using (var resolver = new ITunesCatalogSongResolver("us", cachePath, messageHandler: offline))
            {
                Assert.Equal(["AP_2"], await resolver.ResolveLyricsIdCandidatesAsync(player));
                Assert.Equal(0, offline.RequestCount);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Cache_WhenFullEvictsTheOldestEntryAndKeepsEachNewTrack()
    {
        // Full cache: once full, the previous code evicted the entry added just before each new one.
        var path = Path.Combine(Path.GetTempPath(), "aml-catalog-" + Guid.NewGuid().ToString("N") + ".json");
        var old = Enumerable.Range(0, ITunesCatalogSongResolver.MaxCacheEntries)
            .ToDictionary(index => $"v2|old{index}|artist|album|180", index => new[] { $"AP_{index + 1}" });
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(old));
        static PlayerState Track(string title) => new(title, "Charli xcx", "BRAT", 30, 134, true);
        var handler = new StorefrontHandler(request => System.Text.Json.JsonSerializer.Serialize(new
        {
            results = new[] { new { trackId = Uri.UnescapeDataString(request.RequestUri!.Query).Contains("360") ? 360L : 777L,
                trackName = Uri.UnescapeDataString(request.RequestUri!.Query).Contains("360") ? "360" : "Club classics",
                artistName = "Charli xcx", collectionName = "BRAT", trackTimeMillis = 134000 } },
        }));
        try
        {
            using (var resolver = new ITunesCatalogSongResolver("us", path, messageHandler: handler))
            {
                Assert.Equal(["AP_360"], await resolver.ResolveLyricsIdCandidatesAsync(Track("360")));
                Assert.Equal(["AP_777"], await resolver.ResolveLyricsIdCandidatesAsync(Track("Club classics")));
            }

            var saved = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(path))!;
            Assert.Equal(ITunesCatalogSongResolver.MaxCacheEntries, saved.Count);
            Assert.Contains("v2|360|charlixcx|brat|134", saved.Keys);
            Assert.Contains("v2|clubclassics|charlixcx|brat|134", saved.Keys);
            Assert.DoesNotContain("v2|old0|artist|album|180", saved.Keys);
            Assert.DoesNotContain("v2|old1|artist|album|180", saved.Keys);
            Assert.Contains("v2|old2|artist|album|180", saved.Keys);

            // Both tracks answer from the reloaded cache without a network request.
            var requests = handler.RequestCount;
            using var reloaded = new ITunesCatalogSongResolver("us", path, messageHandler: handler);
            Assert.Equal(["AP_360"], await reloaded.ResolveLyricsIdCandidatesAsync(Track("360")));
            Assert.Equal(requests, handler.RequestCount);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class StorefrontHandler(Func<HttpRequestMessage, string> payload) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload(request)),
            });
        }
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly string _payload;
        private readonly HttpStatusCode _statusCode;

        public StubHandler(string payload = "{\"resultCount\":0,\"results\":[]}", HttpStatusCode statusCode = HttpStatusCode.OK)
        {
            _payload = payload;
            _statusCode = statusCode;
        }

        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            return Task.FromResult(new HttpResponseMessage(_statusCode)
            {
                Content = new StringContent(_payload),
            });
        }
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            throw new HttpRequestException("offline");
        }
    }
}
