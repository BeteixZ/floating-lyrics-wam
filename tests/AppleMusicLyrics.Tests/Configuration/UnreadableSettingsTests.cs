using AppleMusicLyrics.App.Composition;
using AppleMusicLyrics.Infrastructure.Windows.Configuration;
using Xunit;

namespace AppleMusicLyrics.Tests.Configuration;

public sealed class UnreadableSettingsTests : IDisposable
{
    private readonly string _root;

    public UnreadableSettingsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "AppleMusicLyrics.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [Fact]
    public void ASettingsFileThatCannotBeReadKeepsTheRunOffline()
    {
        // The user turned network access off; the defaults would turn it back on.
        var path = Path.Combine(_root, "settings.ini");
        File.WriteAllLines(path,
        [
            "[apple_music_lyrics]",
            "CatalogLookupEnabled=false",
            "ExternalLyricsEnabled=false",
            "CheckForUpdates=false",
        ]);
        var store = new IniSettingsStore(path);

        Core.Configuration.AppSettings settings;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            settings = AppCompositionRoot.LoadSettings(store);
        }

        Assert.True(store.LoadFailed);
        Assert.False(settings.CatalogLookupEnabled);
        Assert.False(settings.ExternalLyricsEnabled);
        Assert.False(settings.CheckForUpdates);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ; comments only")]
    [InlineData("[apple_music_lyrics]")]
    [InlineData("[apple_music_lyrics\nFontFamily=Arial")]
    [InlineData("[another_app]\nFontFamily=Arial")]
    [InlineData("[apple_music_lyrics]\nFontFamily=Arial\nCatalogLookupEnabled=fal")]
    [InlineData("[apple_music_lyrics]\nFontFamily=Arial\nExternalLyricsEnabled=")]
    [InlineData("[apple_music_lyrics]\nFontFamily=Arial\nCheckForUpdates=invalid")]
    [InlineData("[apple_music_lyrics]\nFontFamily=Arial\nCheckForUpdates")]
    public void DamagedSettingsStayOfflineAndAreNotOverwritten(string contents)
    {
        var path = Path.Combine(_root, "settings.ini");
        File.WriteAllText(path, contents);
        var store = new IniSettingsStore(path);

        var settings = AppCompositionRoot.LoadSettings(store);

        Assert.True(store.LoadFailed);
        Assert.IsType<InvalidDataException>(store.LoadError);
        Assert.False(settings.CatalogLookupEnabled);
        Assert.False(settings.ExternalLyricsEnabled);
        Assert.False(settings.CheckForUpdates);
        Assert.Throws<IOException>(() => store.Save(settings));
        Assert.Equal(contents, File.ReadAllText(path));
    }

    [Fact]
    public void ValidLegacySettingsCanOmitNetworkSwitches()
    {
        var path = Path.Combine(_root, "settings.ini");
        File.WriteAllLines(path, ["[apple_music_lyrics]", "FontFamily=Arial"]);
        var store = new IniSettingsStore(path);

        var settings = AppCompositionRoot.LoadSettings(store);

        Assert.False(store.LoadFailed);
        Assert.Equal("Arial", settings.FontFamily);
        Assert.True(settings.CatalogLookupEnabled);
        Assert.True(settings.ExternalLyricsEnabled);
        Assert.True(settings.CheckForUpdates);
        store.Save(settings);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AReadableSettingsFileKeepsTheUsersNetworkChoices(bool enabled)
    {
        var path = Path.Combine(_root, "settings.ini");
        File.WriteAllLines(path,
        [
            "[apple_music_lyrics]",
            $"CatalogLookupEnabled={enabled}",
            $"ExternalLyricsEnabled={enabled}",
            $"CheckForUpdates={enabled}",
        ]);
        var store = new IniSettingsStore(path);

        var settings = AppCompositionRoot.LoadSettings(store);

        Assert.False(store.LoadFailed);
        Assert.Equal(enabled, settings.CatalogLookupEnabled);
        Assert.Equal(enabled, settings.ExternalLyricsEnabled);
        Assert.Equal(enabled, settings.CheckForUpdates);
    }

    [Fact]
    public void AFirstRunUsesTheDefaults()
    {
        var store = new IniSettingsStore(Path.Combine(_root, "absent.ini"));

        var settings = AppCompositionRoot.LoadSettings(store);

        Assert.False(store.LoadFailed);
        Assert.True(settings.CatalogLookupEnabled);
        Assert.True(settings.ExternalLyricsEnabled);
        Assert.True(settings.CheckForUpdates);
    }

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
    }
}
