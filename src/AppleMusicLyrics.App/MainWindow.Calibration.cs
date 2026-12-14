using System.Windows;
using AppleMusicLyrics.App.Controllers;
using AppleMusicLyrics.App.Localization;
using AppleMusicLyrics.Core.Configuration;
using AppleMusicLyrics.Core.Models;

namespace AppleMusicLyrics.App;

public partial class MainWindow
{
    private AudioOutputMonitor? _audioOutput;
    private string? _audioId;
    private string? _audioName;
    private HotkeyController? _hotkeys;
    private SettingsWindow? _settingsWindow;

    private void OnAudioOutputChanged(string? id, string? name)
    {
        _audioId = id;
        _audioName = name;
        if (_settingsWindow is not null)
            _settingsWindow.SetAudioDevice(id, name);
        else
            _runtimeService.DeviceOffsetSeconds = _settings.GetDeviceOffset(id);
    }

    private void Calibrate_OnClick(object sender, RoutedEventArgs e) => OpenSettingsWindow(calibrate: true);

    private void SaveSongOffset(PlayerState player, double? value)
    {
        if (!_runtimeService.SetSongOffset(player, value))
            ReportSettingsSaveFailure("Could not save the song offset. It applies until the app exits.", null);
    }

    private void HandleHotkey(HotkeyAction action)
    {
        if (_isClosed || _settingsWindow is not null) return;
        switch (action)
        {
            case HotkeyAction.ToggleOverlay:
                ToggleOverlayVisibility();
                break;
            case HotkeyAction.ToggleClickThrough:
                SetClickThrough(!_settings.ClickThrough);
                break;
            case HotkeyAction.Refresh:
                RefreshCurrentLyrics();
                break;
            case HotkeyAction.ToggleTranslation:
                _settings.ShowTranslation = !_settings.ShowTranslation;
                _runtimeService.PreferTranslations = _settings.ShowTranslation;
                ApplyAppearanceSettings();
                PersistCurrentSettings();
                break;
            case HotkeyAction.Advance:
            case HotkeyAction.Delay:
                var snapshot = _runtimeService.GetFrameSnapshot();
                if (_runtimeRefreshFailed || !snapshot.CanManageLyrics || snapshot.Player is not { } player) return;
                if (!_settings.PerSongOffsetEnabled)
                {
                    var text = LocalizationManager.Instance;
                    _trayIconController.ShowNotification(text.Text("Settings.Section.Timing"),
                        text.Text("Settings.Timing.EnablePerSong"), () => OpenSettingsWindow(calibrate: true));
                    return;
                }
                // Read the last edit, even if a second keypress precedes the next playback poll.
                var offset = _runtimeService.GetSongOffset(player) ?? _settings.LyricsOffsetSeconds;
                var step = action == HotkeyAction.Advance ? 0.05 : -0.05;
                SaveSongOffset(player, Math.Round(Math.Clamp(offset + step, -2, 3), 2));
                break;
        }
    }
}
