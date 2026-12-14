using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AppleMusicLyrics.Core.Configuration;

/// <summary>Signed corrections for Windows playback endpoints, stored in integer milliseconds.</summary>
public static class AudioCalibration
{
    private static string Key(string id) => Convert.ToHexStringLower(
        SHA256.HashData(Encoding.UTF8.GetBytes(id.Trim().ToUpperInvariant())));

    public static double GetDeviceOffset(this AppSettings settings, string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return 0;
        var milliseconds = Read(settings.AudioDeviceOffsets).GetValueOrDefault(Key(deviceId));
        return Math.Abs((long)milliseconds) <= 2000 ? milliseconds / 1000.0 : 0;
    }

    public static void SetDeviceOffset(this AppSettings settings, string? deviceId, double seconds)
    {
        if (string.IsNullOrWhiteSpace(deviceId) || !double.IsFinite(seconds)) return;
        var offsets = Read(settings.AudioDeviceOffsets);
        var key = Key(deviceId);
        var value = (int)Math.Round(Math.Clamp(seconds, -2, 2) * 1000);
        if (value == 0) offsets.Remove(key);
        else offsets[key] = value;
        settings.AudioDeviceOffsets = offsets.Count == 0 ? string.Empty : JsonSerializer.Serialize(offsets);
    }

    private static Dictionary<string, int> Read(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return [];
        try { return JsonSerializer.Deserialize<Dictionary<string, int>>(value) ?? []; }
        catch (JsonException) { return []; }
    }
}
