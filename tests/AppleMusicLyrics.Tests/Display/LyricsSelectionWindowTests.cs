using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AppleMusicLyrics.App;
using AppleMusicLyrics.Application.Services;
using AppleMusicLyrics.Core.Abstractions;
using AppleMusicLyrics.Core.Models;
using AppleMusicLyrics.Core.Sync;
using AppleMusicLyrics.Infrastructure.Windows.Configuration;
using Xunit;

namespace AppleMusicLyrics.Tests.Display;

[Collection("Localization")]
public sealed class LyricsSelectionWindowTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Import_PreviewsWithoutApplyingAndRespectsRememberAndAutomatic(bool remember) =>
        OnSta(async (runtime, window, path) =>
        {
            await window.ImportFileAsync(path);
            var preview = (TextBox)window.FindName("PreviewTextBox");
            Assert.Contains("first line", preview.Text);
            Assert.Null((await runtime.SnapshotAsync()).Document);
            Assert.Null(runtime.SongLyricsChoices!.Load(Track));

            await window.ImportFileAsync(path + ".missing.lrc");
            Assert.Equal(Visibility.Visible, ((TextBlock)window.FindName("ImportStatusText")).Visibility);
            Assert.Contains("first line", preview.Text);
            File.Delete(path);
            ((CheckBox)window.FindName("RememberChoiceCheckBox")).IsChecked = remember;
            Click(window, "UseButton");

            var selected = await runtime.SnapshotAsync();
            Assert.True(selected.IsManualSelection);
            Assert.Equal(remember, selected.HasRememberedLyrics);
            Assert.Equal(LyricsResolutionSource.LocalFile, selected.Resolution.Source);
            Assert.Equal("first line", selected.ActiveLyric.CurrentLine?.Text);
            Assert.Equal(remember, runtime.SongLyricsChoices.Load(Track) is not null);

            var restored = new LyricsSelectionWindow(runtime, selected);
            try
            {
                Click(restored, "AutomaticButton");
                Assert.False((await runtime.SnapshotAsync()).IsManualSelection);
                Assert.Null(runtime.SongLyricsChoices.Load(Track));
            }
            finally { restored.Close(); }
        });

    [Fact]
    public Task Import_RescanKeepsTheLocalPreviewAndFollowsPlaybackAfterTextSelection() =>
        OnSta(async (runtime, window, path) =>
        {
            await window.ImportFileAsync(path);
            var preview = (TextBox)window.FindName("PreviewTextBox");
            preview.Select(0, 1);
            Click(window, "RetryButton");
            var retry = (Button)window.FindName("RetryButton");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!retry.IsEnabled) await Task.Delay(10, timeout.Token);
            Assert.Equal("▶", preview.SelectedText);
            var later = runtime.GetFrameSnapshot() with { Player = Track with { Position = 6 } };
            var initial = preview.Text;
            window.ObserveTrack(later);
            Assert.Equal(initial, preview.Text);
            preview.Select(0, 0);
            window.ObserveTrack(later);
            Assert.NotEqual(initial, preview.Text);
            Assert.Contains("second line", preview.Text);
        });

    [Fact]
    public Task Import_ChangingTrackDisablesTheOldWindow() => OnSta(async (runtime, window, path) =>
    {
        await window.ImportFileAsync(path);
        Assert.True(((Button)window.FindName("UseButton")).IsEnabled);
        window.ObserveTrack(runtime.GetFrameSnapshot() with { TrackGeneration = window.TrackGeneration + 1 });
        Assert.False(((Button)window.FindName("ImportButton")).IsEnabled);
        Assert.False(((Button)window.FindName("UseButton")).IsEnabled);
        Click(window, "UseButton");
        Assert.Null(runtime.SongLyricsChoices!.Load(Track));
        Assert.False((await runtime.SnapshotAsync()).IsManualSelection);
    });

    private static readonly PlayerState Track = new("Song", "Artist", "Album", 2, 180, false);

    private static void Click(Window window, string name) =>
        ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static Task OnSta(Func<LyricsRuntimeService, LyricsSelectionWindow, string, Task> test)
    {
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            _ = dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    var directory = Directory.CreateTempSubdirectory("aml-import-window-");
                    try
                    {
                        var path = Path.Combine(directory.FullName, "song.lrc");
                        File.WriteAllText(path, "[00:01]first line\n[00:04]second line");
                        var player = new OfflinePlayer();
                        await using var runtime = new LyricsRuntimeService(player, player, new LyricsSynchronizer())
                        {
                            SongLyricsChoices = new SongLyricsChoiceStore(directory.FullName),
                        };
                        var window = new LyricsSelectionWindow(runtime, await runtime.SnapshotAsync());
                        try { await test(runtime, window, path); }
                        finally { window.Close(); }
                    }
                    finally { directory.Delete(recursive: true); }
                    completed.SetResult();
                }
                catch (Exception error) { completed.SetException(error); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completed.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    private sealed class OfflinePlayer : ILyricsDocumentProvider, IPlayerSessionProvider
    {
        public Task<LyricsDocument?> GetLatestLyricsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<LyricsDocument?>(null);

        public Task<PlayerState?> GetCurrentPlayerStateAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<PlayerState?>(Track);
    }
}
