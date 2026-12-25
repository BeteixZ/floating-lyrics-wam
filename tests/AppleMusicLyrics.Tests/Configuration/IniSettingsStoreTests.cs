using System.Globalization;
using AppleMusicLyrics.Core.Configuration;
using AppleMusicLyrics.Infrastructure.Windows.Configuration;
using Xunit;

namespace AppleMusicLyrics.Tests.Configuration;

public sealed class IniSettingsStoreTests : IDisposable
{
    private readonly string _root;

    public IniSettingsStoreTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "AppleMusicLyrics.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void Load_UsesUnifiedCacheDefaultsUnlessExplicitlyConfigured(string? savedValue, bool enabled)
    {
        var path = Path.Combine(_root, "legacy-cache-language.ini");
        var store = new IniSettingsStore(path);
        Assert.True(store.Load().PersistExternalLyricsCache);

        File.WriteAllLines(path, savedValue is null
            ? ["[apple_music_lyrics]"]
            : ["[apple_music_lyrics]", $"PersistExternalLyricsCache={savedValue}"]);
        var loaded = store.Load();
        Assert.Equal("system", loaded.UiLanguage);
        Assert.Equal(64, loaded.ExternalLyricsCacheMaxMegabytes);
        Assert.Equal(enabled, loaded.PersistExternalLyricsCache);
    }

    [Fact]
    public void SaveLoad_PreservesPerSongOffsetToggle()
    {
        var path = Path.Combine(_root, "per-song-offset.ini");
        var store = new IniSettingsStore(path);
        Assert.True(new AppSettings().PerSongOffsetEnabled);
        store.Save(new AppSettings { PerSongOffsetEnabled = false });
        Assert.False(store.Load().PerSongOffsetEnabled);
    }

    [Fact]
    public void Load_LockedFileFallsBackToDefaults()
    {
        var path = Path.Combine(_root, "locked.ini");
        File.WriteAllLines(path, ["[apple_music_lyrics]", "UiLanguage=zh-CN"]);
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var loaded = new IniSettingsStore(path).Load();
            Assert.Equal(new AppSettings().UiLanguage, loaded.UiLanguage);
        }
    }

    [Theory]
    [InlineData("zh-CN", 1)]
    [InlineData("en-US", 1024)]
    public void SaveLoadAndClone_PreserveLanguageAndUnifiedCacheCapacity(string language, int capacity)
    {
        var path = Path.Combine(_root, "cache-language.ini");
        var store = new IniSettingsStore(path);
        store.Save(new AppSettings
        {
            UiLanguage = language,
            PersistExternalLyricsCache = true,
            ExternalLyricsCacheMaxMegabytes = capacity,
        });
        var loaded = store.Load();
        var clone = loaded.Clone();
        Assert.Contains($"UiLanguage={language}", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Contains($"ExternalLyricsCacheMaxMegabytes={capacity}", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Equal(language, loaded.UiLanguage);
        Assert.Equal(capacity, loaded.ExternalLyricsCacheMaxMegabytes);
        Assert.Equal(language, clone.UiLanguage);
        Assert.Equal(capacity, clone.ExternalLyricsCacheMaxMegabytes);
        Assert.True(clone.PersistExternalLyricsCache);
        clone.UiLanguage = "system";
        clone.ExternalLyricsCacheMaxMegabytes = 64;
        Assert.Equal(language, loaded.UiLanguage);
        Assert.Equal(capacity, loaded.ExternalLyricsCacheMaxMegabytes);
    }

    [Fact]
    public void SaveLoadAndClone_PreserveWordHighlightAndTranslationChoices()
    {
        var store = new IniSettingsStore(Path.Combine(_root, "rich-lyrics.ini"));
        Assert.True(new AppSettings().WordHighlightEnabled);
        Assert.True(new AppSettings().ShowTranslation);
        store.Save(new AppSettings { WordHighlightEnabled = false, ShowTranslation = false });
        var loaded = store.Load().Clone();
        Assert.False(loaded.WordHighlightEnabled);
        Assert.False(loaded.ShowTranslation);
    }

    [Fact]
    public void Load_PrePlacementFileKeepsItsAbsolutePositionButAFreshFileUsesTheDefaultAnchor()
    {
        var path = Path.Combine(_root, "legacy-placement.ini");
        File.WriteAllLines(path, ["[apple_music_lyrics]", "WindowX=486", "WindowY=1016", "PureModeWindowX=1030",
            "PureModeWindowY=1068"]);
        var legacy = new IniSettingsStore(path).Load();
        Assert.Equal(-1.0, legacy.WindowRelativeCenterX);
        Assert.Equal(-1.0, legacy.PureModeRelativeCenterY);
        Assert.Equal(1030, legacy.PureModeWindowX);

        File.WriteAllLines(path, ["[apple_music_lyrics]", "FontFamily=Optima"]);
        var fresh = new IniSettingsStore(path).Load();
        Assert.Equal(AppSettings.DefaultRelativeCenterX, fresh.WindowRelativeCenterX);
        Assert.Equal(AppSettings.DefaultRelativeCenterY, fresh.PureModeRelativeCenterY);
    }

    [Fact]
    public void Load_LegacyFontSettingsUseIndependentChineseDefault()
    {
        var path = Path.Combine(_root, "legacy-font.ini");
        File.WriteAllLines(path, ["[apple_music_lyrics]", "FontFamily=Arial"]);
        var settings = new IniSettingsStore(path).Load();
        Assert.Equal("Arial", settings.FontFamily);
        Assert.Equal("Microsoft YaHei UI", settings.ChineseFontFamily);
    }

    [Fact]
    public void SaveLoadAndClone_PreserveIndependentChineseFont()
    {
        var path = Path.Combine(_root, "independent-fonts.ini");
        var store = new IniSettingsStore(path);
        store.Save(new AppSettings { FontFamily = "Optima", ChineseFontFamily = "SimSun" });
        var loaded = store.Load();
        var clone = loaded.Clone();
        Assert.Contains("ChineseFontFamily=SimSun", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Equal("Optima", loaded.FontFamily);
        Assert.Equal("SimSun", loaded.ChineseFontFamily);
        Assert.Equal("SimSun", clone.ChineseFontFamily);
        clone.ChineseFontFamily = "Microsoft YaHei UI";
        Assert.Equal("SimSun", loaded.ChineseFontFamily);
    }

    [Fact]
    public void Load_LegacySettingsUseIndependentTranslationTypographyDefaults()
    {
        var path = Path.Combine(_root, "legacy-translation-font.ini");
        File.WriteAllLines(path, ["[apple_music_lyrics]", "FontFamily=Arial", "ChineseFontFamily=SimSun"]);
        var settings = new IniSettingsStore(path).Load();
        Assert.Equal("Arial", settings.FontFamily);
        Assert.Equal("SimSun", settings.ChineseFontFamily);
        Assert.Equal("Microsoft YaHei UI", settings.TranslationFontFamily);
        Assert.Equal(20, settings.TranslationFontSize);
    }

    [Fact]
    public void SaveLoadAndClone_PreserveIndependentTranslationTypography()
    {
        var path = Path.Combine(_root, "translation-font.ini");
        var store = new IniSettingsStore(path);
        store.Save(new AppSettings
        {
            FontFamily = "Optima",
            ChineseFontFamily = "SimSun",
            TranslationFontFamily = "DengXian",
            TranslationFontSize = 27.5,
        });
        var loaded = store.Load();
        var clone = loaded.Clone();
        Assert.Contains("TranslationFontFamily=DengXian", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Contains("TranslationFontSize=27.5", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Equal("DengXian", loaded.TranslationFontFamily);
        Assert.Equal(27.5, loaded.TranslationFontSize);
        Assert.Equal("DengXian", clone.TranslationFontFamily);
        Assert.Equal(27.5, clone.TranslationFontSize);
        Assert.Equal("Optima", clone.FontFamily);
        Assert.Equal("SimSun", clone.ChineseFontFamily);
        clone.TranslationFontFamily = "Microsoft YaHei UI";
        clone.TranslationFontSize = 10;
        Assert.Equal("DengXian", loaded.TranslationFontFamily);
        Assert.Equal(27.5, loaded.TranslationFontSize);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsOverlaySettings()
    {
        var path = Path.Combine(_root, "settings.ini");
        var store = new IniSettingsStore(path);
        var settings = new AppSettings
        {
            WindowX = 320,
            WindowY = 180,
            WindowWidth = 960,
            WindowHeight = 260,
            LyricsOffsetSeconds = 0.31,
            MaxCurrentFontSize = 52,
            ContextFontSize = 28,
            FontFamily = "Aptos",
            CurrentLineColor = "#F7F7F7",
            ContextLineColor = "#B7BDC7",
            PausedLineColor = "#8A8F99",
            GlowColor = "#FFF6BF",
            GlowOpacity = 0.58,
            SingleLineMode = true,
            TwoLineMode = false,
            ShowDebugPanel = true,
            PureMode = true,
            ClickThrough = true,
            AutoHideNoLyrics = true,
            OverlayOpacity = 0.72,
            PureModeDragOpacity = 0.84,
            BackgroundAlpha = 96,
            HoverFadeEnabled = true,
            HoverFadeDuration = 0.45,
            HoverFadeMinOpacity = 0.15,
        };

        store.Save(settings);
        var loaded = store.Load();

        Assert.Equal(320, loaded.WindowX);
        Assert.Equal(180, loaded.WindowY);
        Assert.Equal(960, loaded.WindowWidth);
        Assert.Equal(260, loaded.WindowHeight);
        Assert.Equal(0.31, loaded.LyricsOffsetSeconds);
        Assert.Equal(52, loaded.MaxCurrentFontSize);
        Assert.Equal(28, loaded.ContextFontSize);
        Assert.Equal("Aptos", loaded.FontFamily);
        Assert.Equal("#F7F7F7", loaded.CurrentLineColor);
        Assert.Equal("#B7BDC7", loaded.ContextLineColor);
        Assert.Equal("#8A8F99", loaded.PausedLineColor);
        Assert.Equal("#FFF6BF", loaded.GlowColor);
        Assert.Equal(0.58, loaded.GlowOpacity);
        Assert.True(loaded.SingleLineMode);
        Assert.False(loaded.TwoLineMode);
        Assert.True(loaded.ShowDebugPanel);
        Assert.True(loaded.PureMode);
        Assert.True(loaded.ClickThrough);
        Assert.True(loaded.AutoHideNoLyrics);
        Assert.Equal(0.72, loaded.OverlayOpacity);
        Assert.Equal(0.84, loaded.PureModeDragOpacity);
        Assert.Equal(96, loaded.BackgroundAlpha);
        Assert.True(loaded.HoverFadeEnabled);
        Assert.Equal(0.45, loaded.HoverFadeDuration);
        Assert.Equal(0.15, loaded.HoverFadeMinOpacity);
    }

    [Fact]
    public void SaveAndLoad_HoverFadeDefaultsAreCorrect()
    {
        var settings = new AppSettings();
        Assert.True(settings.HoverFadeEnabled);
        Assert.Equal(0.3, settings.HoverFadeDuration);
        Assert.Equal(0.05, settings.HoverFadeMinOpacity);
        Assert.Equal(0.79, settings.PureModeDragOpacity);
    }

    [Fact]
    public void Clone_CopiesHoverFadeSettings()
    {
        var original = new AppSettings
        {
            HoverFadeEnabled = true,
            HoverFadeDuration = 0.5,
            HoverFadeMinOpacity = 0.2,
            PureModeDragOpacity = 0.86,
        };

        var clone = original.Clone();

        Assert.True(clone.HoverFadeEnabled);
        Assert.Equal(0.5, clone.HoverFadeDuration);
        Assert.Equal(0.2, clone.HoverFadeMinOpacity);
        Assert.Equal(0.86, clone.PureModeDragOpacity);

        clone.HoverFadeEnabled = false;
        clone.PureModeDragOpacity = 0.4;
        Assert.True(original.HoverFadeEnabled);
        Assert.Equal(0.86, original.PureModeDragOpacity);
    }

    [Fact]
    public void SaveLoadAndClone_PreserveNonAppleMediaSessionOptIn()
    {
        var path = Path.Combine(_root, "settings.ini");
        var store = new IniSettingsStore(path);
        var settings = new AppSettings
        {
            AllowNonAppleMediaSessions = true,
        };

        store.Save(settings);
        var loaded = store.Load();
        var clone = loaded.Clone();

        Assert.True(loaded.AllowNonAppleMediaSessions);
        Assert.True(clone.AllowNonAppleMediaSessions);
        Assert.False(new AppSettings().AllowNonAppleMediaSessions);
    }

    [Fact]
    public void SaveLoadAndClone_PreserveLowConfidenceLyricsOptIn()
    {
        var path = Path.Combine(_root, "settings.ini");
        var store = new IniSettingsStore(path);
        var settings = new AppSettings
        {
            AllowLowConfidenceLyrics = true,
        };

        store.Save(settings);
        var loaded = store.Load();
        var clone = loaded.Clone();

        Assert.True(loaded.AllowLowConfidenceLyrics);
        Assert.True(clone.AllowLowConfidenceLyrics);
        Assert.False(new AppSettings().AllowLowConfidenceLyrics);
    }

    [Fact]
    public void SaveLoadAndClone_PreservePerMonitorPlacement()
    {
        var path = Path.Combine(_root, "settings.ini");
        var store = new IniSettingsStore(path);
        var settings = new AppSettings
        {
            WindowPlacementVersion = 1,
            WindowMonitorId = @"\\.\DISPLAY2",
            WindowRelativeCenterX = 0.8,
            WindowRelativeCenterY = 0.7,
            PureModeMonitorId = @"\\.\DISPLAY1",
            PureModeRelativeCenterX = 0.4,
            PureModeRelativeCenterY = 0.9,
        };

        store.Save(settings);
        var loaded = store.Load();
        var clone = loaded.Clone();

        Assert.Equal(1, loaded.WindowPlacementVersion);
        Assert.Equal(@"\\.\DISPLAY2", loaded.WindowMonitorId);
        Assert.Equal(0.8, loaded.WindowRelativeCenterX);
        Assert.Equal(0.7, loaded.WindowRelativeCenterY);
        Assert.Equal(@"\\.\DISPLAY1", clone.PureModeMonitorId);
        Assert.Equal(0.4, clone.PureModeRelativeCenterX);
        Assert.Equal(0.9, clone.PureModeRelativeCenterY);
    }

    [Fact]
    public void SaveAndLoad_UsesInvariantNumbersUnderNonEnglishCulture()
    {
        var path = Path.Combine(_root, "settings.ini");
        var store = new IniSettingsStore(path);
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            store.Save(new AppSettings { LyricsOffsetSeconds = 0.78 });
            var loaded = store.Load();

            Assert.Contains("LyricsOffsetSeconds=0.78", File.ReadAllText(path), StringComparison.Ordinal);
            Assert.Equal(0.78, loaded.LyricsOffsetSeconds);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public void Load_IgnoresMalformedNumbersAndUsesLastDuplicateButRejectsInvalidNetworkSwitch()
    {
        var path = Path.Combine(_root, "settings.ini");
        File.WriteAllLines(
            path,
            [
                "[apple_music_lyrics]",
                "WindowX=not-a-number",
                "WindowY=240",
                "LyricsOffsetSeconds=0.25",
                "LyricsOffsetSeconds=0.91",
                "ExternalLyricsEnabled=not-a-boolean",
            ]);

        var store = new IniSettingsStore(path);
        var loaded = store.Load();

        Assert.Equal(new AppSettings().WindowX, loaded.WindowX);
        Assert.Equal(240, loaded.WindowY);
        Assert.Equal(0.91, loaded.LyricsOffsetSeconds);
        Assert.True(store.LoadFailed);
        Assert.False(loaded.ExternalLyricsEnabled);
    }

    [Fact]
    public void Load_IgnoresRetiredAndUnknownKeys()
    {
        var path = Path.Combine(_root, "settings.ini");
        File.WriteAllLines(
            path,
            [
                "[apple_music_lyrics]",
                "LyricsPollInterval=1.5",
                "CliRenderInterval=0.1",
                "UiRefreshInterval=0.05",
                "PreviewLineCount=8",
                "FutureSetting=preserved-by-a-newer-version",
                "PlayerPollInterval=0.4",
            ]);

        var loaded = new IniSettingsStore(path).Load();

        Assert.Equal(0.4, loaded.PlayerPollInterval);
    }

    [Fact]
    public void SaveLoadAndClone_PreserveOnlineAndNativeOffsetSettings()
    {
        var path = Path.Combine(_root, "settings.ini");
        var store = new IniSettingsStore(path);
        var settings = new AppSettings
        {
            ApplyNativeLyricOffset = false,
            CatalogLookupEnabled = false,
            CatalogStorefronts = "jp,us",
            CatalogLookupTimeoutSeconds = 4.5,
            ExternalLyricsEnabled = false,
            ExternalLyricsTimeoutSeconds = 8.5,
            PersistExternalLyricsCache = false,
        };

        store.Save(settings);
        var clone = store.Load().Clone();

        Assert.False(clone.ApplyNativeLyricOffset);
        Assert.False(clone.CatalogLookupEnabled);
        Assert.Equal("jp,us", clone.CatalogStorefronts);
        Assert.Equal(4.5, clone.CatalogLookupTimeoutSeconds);
        Assert.False(clone.ExternalLyricsEnabled);
        Assert.Equal(8.5, clone.ExternalLyricsTimeoutSeconds);
        Assert.False(clone.PersistExternalLyricsCache);
        Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
    }

    [Theory]
    [InlineData("PlayerPollInterval=NaN")]
    [InlineData("PlayerPollInterval=Infinity")]
    [InlineData("PlayerPollInterval=-0.5")]
    [InlineData("HoverFadeDuration=NaN")]
    [InlineData("MaxCurrentFontSize=1e300")]
    [InlineData("OverlayOpacity=-Infinity")]
    [InlineData("BackgroundAlpha=900")]
    // Math.Clamp(x, 12, ContextFontSize) throws when the maximum is below 12.
    [InlineData("ContextFontSize=11")]
    [InlineData("MaxCurrentFontSize=8")]
    public void Load_InvalidNumberKeepsTheDefaultAndOtherValues(string line)
    {
        // NaN passes double.TryParse and Math.Clamp, then fails in TimeSpan.FromSeconds while the
        // main window is built: one bad value used to stop the app from starting at all.
        var path = Path.Combine(_root, "invalid-number.ini");
        File.WriteAllLines(path, ["[apple_music_lyrics]", line, "FontFamily=Arial", "LyricsOffsetSeconds=0.5"]);

        var loaded = new IniSettingsStore(path).Load();
        var defaults = new AppSettings();
        var name = line[..line.IndexOf('=')];
        var property = typeof(AppSettings).GetProperty(name)!;

        Assert.Equal(property.GetValue(defaults), property.GetValue(loaded));
        Assert.Equal("Arial", loaded.FontFamily);
        Assert.Equal(0.5, loaded.LyricsOffsetSeconds);
    }

    [Fact]
    public void Load_ValuesSavedByTheAppStayWithinBounds()
    {
        var path = Path.Combine(_root, "slider-extremes.ini");
        var store = new IniSettingsStore(path);
        store.Save(new AppSettings
        {
            PlayerPollInterval = 0.05,
            LyricsOffsetSeconds = -0.2,
            MaxCurrentFontSize = 72,
            ContextFontSize = 12,
            TranslationFontSize = 48,
            GlowOpacity = 0,
            OverlayOpacity = 0.2,
            BackgroundAlpha = 255,
            HoverFadeDuration = 1,
            HoverFadeMinOpacity = 0.5,
            ExternalLyricsCacheMaxMegabytes = 1024,
        });

        var loaded = store.Load();

        Assert.Equal(0.05, loaded.PlayerPollInterval);
        Assert.Equal(-0.2, loaded.LyricsOffsetSeconds);
        Assert.Equal(72, loaded.MaxCurrentFontSize);
        Assert.Equal(12, loaded.ContextFontSize);
        Assert.Equal(255, loaded.BackgroundAlpha);
        Assert.Equal(1024, loaded.ExternalLyricsCacheMaxMegabytes);
    }

    [Fact]
    public void Save_LeavesAFileThatCouldNotBeReadUnchanged()
    {
        var path = Path.Combine(_root, "locked.ini");
        File.WriteAllLines(path, ["[apple_music_lyrics]", "FontFamily=Arial", "LyricsOffsetSeconds=0.4"]);
        var original = File.ReadAllText(path);
        var store = new IniSettingsStore(path);

        AppSettings loaded;
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            loaded = store.Load();
        }

        Assert.True(store.LoadFailed);
        Assert.IsAssignableFrom<IOException>(store.LoadError);
        Assert.Equal(new AppSettings().FontFamily, loaded.FontFamily);
        // The defaults the app ran on must not replace the user's real settings at exit.
        Assert.Throws<IOException>(() => store.Save(loaded));
        Assert.Equal(original, File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(_root, "*.tmp"));

        var reloaded = store.Load();
        Assert.False(store.LoadFailed);
        Assert.Equal("Arial", reloaded.FontFamily);
        store.Save(reloaded);
    }

    [Fact]
    public void Load_RetriesABrieflyLockedFile()
    {
        var path = Path.Combine(_root, "briefly-locked.ini");
        File.WriteAllLines(path, ["[apple_music_lyrics]", "FontFamily=Arial"]);
        using var lockStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        var retries = 0;
        var store = new IniSettingsStore(path, _ =>
        {
            // Release only after the first read encounters the real file lock.
            retries++;
            lockStream.Dispose();
        });

        var loaded = store.Load();

        Assert.Equal(1, retries);
        Assert.False(store.LoadFailed);
        Assert.Equal("Arial", loaded.FontFamily);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }
}
