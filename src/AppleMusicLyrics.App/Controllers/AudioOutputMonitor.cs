using System.Windows.Threading;
using AppleMusicLyrics.Infrastructure.Windows.Diagnostics;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;

namespace AppleMusicLyrics.App.Controllers;

/// <summary>Follows the Windows default playback endpoint. Audio is never opened or captured.</summary>
internal sealed class AudioOutputMonitor(Dispatcher dispatcher, Action<string?, string?> changed) : IDisposable
{
    private int _generation;
    private bool _subscribed;
    private bool _disposed;

    public void Start()
    {
        try
        {
            MediaDevice.DefaultAudioRenderDeviceChanged += OnChanged;
            _subscribed = true;
        }
        catch (Exception error)
        {
            ErrorLog.Report("Audio", "Could not subscribe to default playback changes", error);
        }
        Refresh();
    }

    private void OnChanged(object sender, DefaultAudioRenderDeviceChangedEventArgs args)
    {
        if (args.Role == AudioDeviceRole.Default) dispatcher.InvokeAsync(Refresh);
    }

    private async void Refresh()
    {
        if (_disposed) return;
        var generation = ++_generation;
        string? id = null;
        try
        {
            id = await Task.Run(() => MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default));
        }
        catch (Exception error)
        {
            ErrorLog.Report("Audio", "Could not read the default playback device", error);
        }
        if (_disposed || generation != _generation) return;
        if (string.IsNullOrWhiteSpace(id))
        {
            changed(null, null);
            return;
        }

        // Apply the correction immediately. A slow friendly-name lookup cannot delay it or
        // restore a previous device after another change.
        changed(id, null);
        string? name;
        try { name = (await DeviceInformation.CreateFromIdAsync(id)).Name; }
        catch (Exception) { return; }
        if (!_disposed && generation == _generation) changed(id, name);
    }

    public void Dispose()
    {
        _disposed = true;
        if (_subscribed) MediaDevice.DefaultAudioRenderDeviceChanged -= OnChanged;
    }
}
