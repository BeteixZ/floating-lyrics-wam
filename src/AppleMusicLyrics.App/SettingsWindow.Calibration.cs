using System.Windows;
using System.Windows.Threading;
using AppleMusicLyrics.Core.Configuration;

namespace AppleMusicLyrics.App;

public partial class SettingsWindow
{
    private string? _deviceId;
    private string? _deviceName;
    private bool _syncingTiming;

    internal event Action<double, bool, double?, double>? TimingChanged;
    internal int? EditedTrack { get; init; }

    internal void ObserveTrack(int generation)
    {
        if (EditedTrack == generation || _songOffset is null || TrackChangedHint.Visibility == Visibility.Visible) return;
        // Keep earlier edits bound to the original recording, never the new playback target.
        SongOffsetPanel.IsEnabled = false;
        TrackChangedHint.Visibility = Visibility.Visible;
    }

    internal void ShowCalibration()
    {
        LyricsTab.IsSelected = true;
        Dispatcher.InvokeAsync(() => CalibrationCard.BringIntoView(), DispatcherPriority.Loaded);
    }

    internal void LockOfflineSettings()
    {
        CatalogCheckBox.IsEnabled = OnlineCheckBox.IsEnabled = CheckForUpdatesCheckBox.IsEnabled = false;
        NetworkHint.Text = _localization.Text("Settings.Online.Locked");
    }

    internal void SetAudioDevice(string? id, string? name)
    {
        _deviceId = id;
        _deviceName = name;
        _syncingTiming = true;
        DeviceOffsetSlider.Value = Settings.GetDeviceOffset(id);
        _syncingTiming = false;
        PreviewTiming();
    }

    private void UpdateDeviceLabels()
    {
        var available = !string.IsNullOrWhiteSpace(_deviceId);
        DeviceOffsetSlider.IsEnabled = ResetDeviceButton.IsEnabled = available;
        DeviceNameText.Text = !available ? _localization.Text("Settings.Timing.Unavailable")
            : _deviceName ?? _localization.Text("Settings.Timing.DefaultOutput");
        DeviceOffsetValueText.Text = _localization.Format("Settings.Unit.SignedSeconds", DeviceOffsetSlider.Value);
    }

    private void OnTimingSliderChanged(object sender)
    {
        if (_syncingTiming) return;
        if (sender == SongOffsetSlider) _songOverride = Math.Round(SongOffsetSlider.Value, 2);
        if (sender == DeviceOffsetSlider) Settings.SetDeviceOffset(_deviceId, DeviceOffsetSlider.Value);
        PreviewTiming();
    }

    private void PreviewTiming()
    {
        var global = Math.Round(LyricsOffsetSlider.Value, 2);
        if (global == _globalOffsetBaseline) global = Settings.LyricsOffsetSeconds;
        if (_songOverride is null)
        {
            _syncingTiming = true;
            SongOffsetSlider.Value = global;
            _syncingTiming = false;
        }
        UpdateSliderLabels();
        TimingChanged?.Invoke(global, Settings.PerSongOffsetEnabled, _songOverride,
            Math.Round(DeviceOffsetSlider.Value, 2));
    }

    private void TimingToggle_OnClick(object sender, RoutedEventArgs e) => PreviewTiming();

    private void AdjustSong_OnClick(object sender, RoutedEventArgs e) =>
        SongOffsetSlider.Value = Math.Round(SongOffsetSlider.Value + (sender == AdvanceSongButton ? 0.05 : -0.05), 2);

    private void ResetSongOffset_OnClick(object sender, RoutedEventArgs e)
    {
        _songOverride = null;
        PreviewTiming();
    }

    private void ResetDevice_OnClick(object sender, RoutedEventArgs e) => DeviceOffsetSlider.Value = 0;
}
