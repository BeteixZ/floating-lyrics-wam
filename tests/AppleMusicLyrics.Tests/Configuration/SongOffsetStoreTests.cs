using AppleMusicLyrics.Core.Configuration;
using AppleMusicLyrics.Core.Models;
using AppleMusicLyrics.Infrastructure.Windows.Configuration;
using Xunit;

namespace AppleMusicLyrics.Tests.Configuration;

public sealed class SongOffsetStoreTests : IDisposable
{
    private readonly string _root;

    public SongOffsetStoreTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "AppleMusicLyrics.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [Fact]
    public void RecordingOffsets_OverrideLegacyWithoutAffectingOtherEditions()
    {
        var path = Path.Combine(_root, "offsets.json");
        var track = new PlayerState("Song", "Artist", "Album", 0, 180, false, "AppleMusic");
        var other = track with { Album = "Live" };
        var store = new SongOffsetStore(path);
        Assert.True(store.RememberOffset("Artist", "Song", 0.6));
        Assert.True(store.RememberOffset(track, 1.2));
        Assert.True(store.RememberOffset(track with { Duration = 182 }, 1.4));
        var loaded = new SongOffsetStore(path);
        Assert.Equal(1.2, loaded.TryGetOffset(track with { Duration = 180.8, Album = "ALBUM" }));
        Assert.Equal(1.4, loaded.TryGetOffset(track with { Duration = 181.1 }));
        Assert.Equal(0.6, loaded.TryGetOffset(other));
        Assert.Equal(0.6, loaded.TryGetOffset(track with { SourceAppId = "Other" }));
        Assert.True(loaded.RememberOffset(track, null));
        loaded = new SongOffsetStore(path);
        Assert.Null(loaded.TryGetOffset(track));
        Assert.Equal(1.4, loaded.TryGetOffset(track with { Duration = 182 }));
        Assert.Equal(0.6, loaded.TryGetOffset(other));
    }

    [Fact]
    public void RecordingOffsets_ResetDuringFileLockMergesWhenTheDurationWasRefined()
    {
        var path = Path.Combine(_root, "offsets.json");
        var track = new PlayerState("Song", "Artist", "Album", 0, 180, false);
        Assert.True(new SongOffsetStore(path).RememberOffset(track, 1.2));
        var store = new SongOffsetStore(path);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.False(store.RememberOffset(track with { Duration = 180.5 }, null));
        Assert.True(store.RememberOffset(track with { Album = "Other" }, 0.3));
        Assert.Null(new SongOffsetStore(path).TryGetOffset(track));
        Assert.False(store.RememberOffset(track with { Duration = 0 }, 0.5));
    }

    [Fact]
    public void DeviceCalibration_RoundTripsIndependentlyAndUsesNoPlainEndpointIds()
    {
        var path = Path.Combine(_root, "settings.ini");
        var store = new IniSettingsStore(path);
        var settings = new AppSettings();
        settings.SetDeviceOffset("Speakers", 0.12);
        settings.SetDeviceOffset("Headphones", -0.23);
        settings.SetDeviceOffset(null, 1.0);
        store.Save(settings.Clone());
        Assert.DoesNotContain("Headphones", File.ReadAllText(path), StringComparison.OrdinalIgnoreCase);
        settings = store.Load();
        Assert.Equal(-0.23, settings.GetDeviceOffset("headphones"));
        Assert.Equal(0.12, settings.GetDeviceOffset("Speakers"));
        Assert.Equal(0, settings.GetDeviceOffset("HDMI"));
        Assert.Equal(0, settings.GetDeviceOffset(null));
        settings.SetDeviceOffset("Headphones", 0);
        Assert.Equal(0, settings.GetDeviceOffset("Headphones"));
        Assert.Equal(0.12, settings.GetDeviceOffset("Speakers"));
        settings.AudioDeviceOffsets = "{broken";
        Assert.Equal(0, settings.GetDeviceOffset("Speakers"));
    }

    [Fact]
    public void RememberAndGet_RoundTripsOffset()
    {
        var store = new SongOffsetStore(Path.Combine(_root, "offsets.json"));
        store.RememberOffset("Artist", "Song", 1.25);
        Assert.Equal(1.25, store.TryGetOffset("Artist", "Song"));
        Assert.Null(store.TryGetOffset("Artist", "Other"));
    }

    [Fact]
    public void Get_NormalizesCaseAndWhitespace()
    {
        var store = new SongOffsetStore(Path.Combine(_root, "offsets.json"));
        store.RememberOffset("  The   Artist ", "Some Song", 0.5);
        Assert.Equal(0.5, store.TryGetOffset("the artist", "some  song"));
    }

    [Fact]
    public void Get_MissingFile_ReturnsNull()
    {
        var store = new SongOffsetStore(Path.Combine(_root, "absent.json"));
        Assert.Null(store.TryGetOffset("Artist", "Song"));
    }

    [Fact]
    public void Get_CorruptFile_ReturnsNullAndRecovers()
    {
        var path = Path.Combine(_root, "corrupt.json");
        File.WriteAllText(path, "{ not json");
        var store = new SongOffsetStore(path);
        Assert.Null(store.TryGetOffset("Artist", "Song"));
        store.RememberOffset("Artist", "Song", 0.9);
        Assert.Equal(0.9, store.TryGetOffset("Artist", "Song"));
    }

    [Fact]
    public void Get_SkipsDamagedEntriesBeforeEvictionAndPreservesValidSongsOnSave()
    {
        var path = Path.Combine(_root, "offsets.json");
        const string original = """
            {
              "artist|first": {"Offset": 0.25, "LastUsedTicks": 1},
              "artist|empty": null,
              "artist|missing": {},
              "artist|text": {"Offset": "bad"},
              "artist|overflow": {"Offset": 1e999},
              "artist|invalidtime": {"Offset": 0.5, "LastUsedTicks": -1},
              "artist|second": {"Offset": 0}
            }
            """;
        File.WriteAllText(path, original);
        var store = new SongOffsetStore(path, capacity: 3);
        Assert.Equal(0.25, store.TryGetOffset("Artist", "First"));
        Assert.Equal(0.0, store.TryGetOffset("Artist", "Second"));
        foreach (var title in new[] { "Empty", "Missing", "Text", "Overflow", "InvalidTime" })
            Assert.Null(store.TryGetOffset("Artist", title));

        Assert.True(store.RememberOffset("Artist", "Third", 0.9));
        Assert.Equal(original, File.ReadAllText(store.CorruptBackupPath));
        var reloaded = new SongOffsetStore(path);
        Assert.Equal(0.25, reloaded.TryGetOffset("Artist", "First"));
        Assert.Equal(0.0, reloaded.TryGetOffset("Artist", "Second"));
        Assert.Equal(0.9, reloaded.TryGetOffset("Artist", "Third"));
    }

    [Fact]
    public void Remember_PersistsAcrossInstances()
    {
        var path = Path.Combine(_root, "offsets.json");
        new SongOffsetStore(path).RememberOffset("Artist", "Song", 1.1);
        Assert.Equal(1.1, new SongOffsetStore(path).TryGetOffset("Artist", "Song"));
    }

    [Fact]
    public void Remember_EvictsLeastRecentlyUsedBeyondCapacity()
    {
        var store = new SongOffsetStore(Path.Combine(_root, "offsets.json"), capacity: 2);
        store.RememberOffset("Artist", "First", 0.1);
        store.RememberOffset("Artist", "Second", 0.2);
        store.RememberOffset("Artist", "Third", 0.3);
        Assert.Null(store.TryGetOffset("Artist", "First"));
        Assert.Equal(0.2, store.TryGetOffset("Artist", "Second"));
        Assert.Equal(0.3, store.TryGetOffset("Artist", "Third"));
    }

    [Fact]
    public void Remember_IgnoresEmptyIdentityAndNonFiniteOffset()
    {
        var path = Path.Combine(_root, "offsets.json");
        var store = new SongOffsetStore(path);
        store.RememberOffset(null, "  ", 0.5);
        store.RememberOffset("Artist", "Song", double.NaN);
        Assert.Null(store.TryGetOffset(null, ""));
        Assert.Null(store.TryGetOffset("Artist", "Song"));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Remember_WhileTheFileIsLocked_KeepsItAndMergesLater()
    {
        var path = Path.Combine(_root, "offsets.json");
        var writer = new SongOffsetStore(path);
        writer.RememberOffset("Artist", "First", 0.1);
        writer.RememberOffset("Artist", "Second", 0.2);
        var original = File.ReadAllText(path);

        var store = new SongOffsetStore(path);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Null(store.TryGetOffset("Artist", "First"));
            Assert.False(store.RememberOffset("Artist", "Third", 0.3));
            // Applies for this run even though it could not be saved.
            Assert.Equal(0.3, store.TryGetOffset("Artist", "Third"));
        }

        Assert.Equal(original, File.ReadAllText(path));
        Assert.Equal(0.1, store.TryGetOffset("Artist", "First"));
        Assert.Equal(0.3, store.TryGetOffset("Artist", "Third"));

        Assert.True(store.RememberOffset("Artist", "Fourth", 0.4));
        var reloaded = new SongOffsetStore(path);
        Assert.Equal(0.1, reloaded.TryGetOffset("Artist", "First"));
        Assert.Equal(0.2, reloaded.TryGetOffset("Artist", "Second"));
        Assert.Equal(0.3, reloaded.TryGetOffset("Artist", "Third"));
        Assert.Equal(0.4, reloaded.TryGetOffset("Artist", "Fourth"));
    }

    [Fact]
    public void Remember_ReportsAFailedWriteAndSavesWithTheNextChange()
    {
        var path = Path.Combine(_root, "offsets.json");
        var store = new SongOffsetStore(path);
        Assert.True(store.RememberOffset("Artist", "First", 0.1));

        // Readable but not replaceable: the atomic move onto it fails.
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.False(store.RememberOffset("Artist", "Second", 0.2));
            Assert.Equal(0.2, store.TryGetOffset("Artist", "Second"));
        }

        Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
        Assert.True(store.RememberOffset("Artist", "Third", 0.3));
        var reloaded = new SongOffsetStore(path);
        Assert.Equal(0.1, reloaded.TryGetOffset("Artist", "First"));
        Assert.Equal(0.2, reloaded.TryGetOffset("Artist", "Second"));
        Assert.Equal(0.3, reloaded.TryGetOffset("Artist", "Third"));
    }

    [Fact]
    public void Remember_KeepsACopyOfACorruptFileBeforeReplacingIt()
    {
        var path = Path.Combine(_root, "corrupt.json");
        File.WriteAllText(path, "{ not json");
        var store = new SongOffsetStore(path);

        Assert.True(store.RememberOffset("Artist", "Song", 0.9));

        Assert.Equal("{ not json", File.ReadAllText(store.CorruptBackupPath));
        Assert.Equal(0.9, new SongOffsetStore(path).TryGetOffset("Artist", "Song"));
    }

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
    }
}
