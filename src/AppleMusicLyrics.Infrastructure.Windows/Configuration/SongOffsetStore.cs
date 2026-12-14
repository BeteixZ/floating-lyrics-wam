using System.Globalization;
using System.Text.Json;
using AppleMusicLyrics.Core.Abstractions;
using AppleMusicLyrics.Core.Models;

namespace AppleMusicLyrics.Infrastructure.Windows.Configuration;

/// <summary>
/// Keeps per-song offsets in one JSON file. Every save writes the whole file, so the store only
/// saves once it holds what the file holds: a file that exists but cannot be read (locked by
/// antivirus or a sync client) is read again later, and offsets set meanwhile wait in memory
/// and are merged in once it can be read, instead of replacing the file with only those.
/// </summary>
public sealed class SongOffsetStore : ISongOffsetStore
{
    private const int DefaultCapacity = 500;
    private readonly string _path;
    private readonly int _capacity;
    private readonly object _gate = new();
    // What the file holds plus later changes; null until the file has been read.
    private Dictionary<string, SongOffsetEntry>? _entries;
    // Offsets set while the file could not be read, waiting to be merged into it.
    private readonly Dictionary<string, SongOffsetEntry> _pending = new(StringComparer.Ordinal);
    // The file held invalid JSON: keep a copy before the first save replaces it.
    private bool _backUpBeforeSave;

    public SongOffsetStore(string path, int capacity = DefaultCapacity)
    {
        _path = path;
        _capacity = Math.Max(1, capacity);
    }

    /// <summary>Where a file with invalid JSON is copied before it is first replaced.</summary>
    public string CorruptBackupPath => _path + ".corrupt";

    public double? TryGetOffset(PlayerState player) => ReadOffset(player.Artist, player.Title, player);

    public double? TryGetOffset(string? artist, string? title) => ReadOffset(artist, title, null);

    private double? ReadOffset(string? artist, string? title, PlayerState? player)
    {
        var key = BuildKey(artist, title);
        if (key is null)
        {
            return null;
        }

        lock (_gate)
        {
            var entries = TryEnsureLoaded() ?? _pending;
            if (player is not null)
            {
                // Old artist/title entries remain the fallback until this recording is calibrated.
                key = FindRecordingKey(entries, player) ?? key;
            }
            if (!entries.TryGetValue(key, out var entry))
            {
                return null;
            }

            entry.LastUsedTicks = DateTimeOffset.UtcNow.UtcTicks;
            return entry.FollowDefault ? null : entry.Offset;
        }
    }

    /// <summary>
    /// Remembers the offset for this run and saves it. False when it could not be saved: the
    /// file could not be read or written. The offset then applies until the app exits, and is
    /// saved with the next change once the file can be read again.
    /// </summary>
    public bool RememberOffset(PlayerState player, double? offsetSeconds) =>
        WriteOffset(player.Artist, player.Title, offsetSeconds, player);

    public bool RememberOffset(string? artist, string? title, double offsetSeconds) =>
        WriteOffset(artist, title, offsetSeconds, null);

    private bool WriteOffset(string? artist, string? title, double? offsetSeconds, PlayerState? player)
    {
        var key = BuildKey(artist, title);
        if (key is null || !double.IsFinite(offsetSeconds ?? 0)
            || (player is not null && (!double.IsFinite(player.Duration) || player.Duration <= 0)))
        {
            return false;
        }

        lock (_gate)
        {
            var entry = new SongOffsetEntry
            {
                Offset = offsetSeconds ?? 0,
                FollowDefault = offsetSeconds is null,
                LastUsedTicks = DateTimeOffset.UtcNow.UtcTicks,
            };
            var entries = TryEnsureLoaded();
            if (player is not null)
            {
                var existing = FindRecordingKey(entries ?? _pending, player);
                if (entries is not null && entry.FollowDefault && !entries.ContainsKey(key))
                {
                    // A marker is only needed to mask an artist/title value from an older version.
                    if (existing is null) return true;
                    entries.Remove(existing);
                    return Save(entries);
                }
                key = existing ?? FormattableString.Invariant($"v2:{RecordingIdentity.Key(player)}:{player.Duration:R}");
            }
            if (entries is null)
            {
                // Saving now would replace every offset in the unread file with this one.
                _pending[key] = entry;
                Trim(_pending);
                return false;
            }

            entries[key] = entry;
            Trim(entries);
            return Save(entries);
        }
    }

    private static string? FindRecordingKey(Dictionary<string, SongOffsetEntry> entries, PlayerState player) =>
        FindRecordingKey(entries, $"v2:{RecordingIdentity.Key(player)}:", player.Duration);

    private static string? FindRecordingKey(Dictionary<string, SongOffsetEntry> entries, string prefix, double duration)
    {
        string? match = null;
        var best = double.PositiveInfinity;
        foreach (var key in entries.Keys)
        {
            if (!key.StartsWith(prefix, StringComparison.Ordinal)
                || !double.TryParse(key.AsSpan(prefix.Length), NumberStyles.Float, CultureInfo.InvariantCulture, out var saved))
                continue;
            var distance = Math.Abs(saved - duration);
            if (distance <= RecordingIdentity.DurationToleranceSeconds && distance < best)
            {
                best = distance;
                match = key;
            }
        }
        return match;
    }

    private void Trim(Dictionary<string, SongOffsetEntry> entries)
    {
        while (entries.Count > _capacity)
        {
            var oldest = entries.OrderBy(pair => pair.Value.LastUsedTicks).First().Key;
            entries.Remove(oldest);
        }
    }

    // Null while the file exists but cannot be read; it is tried again on the next call.
    private Dictionary<string, SongOffsetEntry>? TryEnsureLoaded()
    {
        if (_entries is not null)
        {
            return _entries;
        }

        var loaded = Load();
        if (loaded is null)
        {
            return null;
        }

        foreach (var (key, entry) in _pending)
        {
            var target = key;
            var cut = key.LastIndexOf(':');
            if (cut == 67 && key.StartsWith("v2:", StringComparison.Ordinal)
                && double.TryParse(key.AsSpan(cut + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var duration))
                target = FindRecordingKey(loaded, key[..(cut + 1)], duration) ?? key;
            loaded[target] = entry;
        }

        _pending.Clear();
        Trim(loaded);
        _entries = loaded;
        return _entries;
    }

    private Dictionary<string, SongOffsetEntry>? Load()
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(_path));
            if (json.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException();

            // Decode one song at a time. A bad value must neither reach Trim nor discard the
            // other songs when the next save rewrites the file.
            var loaded = new Dictionary<string, SongOffsetEntry>(StringComparer.Ordinal);
            foreach (var property in json.RootElement.EnumerateObject())
            {
                if (!string.IsNullOrWhiteSpace(property.Name) && ReadEntry(property.Value) is { } entry)
                    loaded[property.Name] = entry;
                else
                    _backUpBeforeSave = true;
            }
            return loaded;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            // Only a file that is really absent means no offsets were saved yet.
            return new Dictionary<string, SongOffsetEntry>(StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            // A hand-edited or damaged file must not break playback. Start empty, but keep a
            // copy of it before it is replaced.
            _backUpBeforeSave = true;
            return new Dictionary<string, SongOffsetEntry>(StringComparer.Ordinal);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Locked or not readable right now: try again later instead of starting empty.
            return null;
        }
    }

    private static SongOffsetEntry? ReadEntry(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(nameof(SongOffsetEntry.Offset), out _))
            return null;

        try
        {
            var entry = value.Deserialize<SongOffsetEntry>();
            return entry is not null && double.IsFinite(entry.Offset)
                && entry.LastUsedTicks >= 0 && entry.LastUsedTicks <= DateTime.MaxValue.Ticks ? entry : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private bool Save(Dictionary<string, SongOffsetEntry> entries)
    {
        var temporaryPath = $"{_path}.{Guid.NewGuid():N}.tmp";
        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            if (_backUpBeforeSave)
            {
                if (File.Exists(_path))
                {
                    File.Copy(_path, CorruptBackupPath, overwrite: true);
                }

                _backUpBeforeSave = false;
            }

            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(entries));
            File.Move(temporaryPath, _path, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The offsets stay in memory and are saved with the next change.
            return false;
        }
        finally
        {
            try
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static string? BuildKey(string? artist, string? title)
    {
        var normalizedArtist = Normalize(artist);
        var normalizedTitle = Normalize(title);
        if (normalizedArtist.Length == 0 && normalizedTitle.Length == 0)
        {
            return null;
        }

        return normalizedArtist + "|" + normalizedTitle;
    }

    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .ToLowerInvariant();
    }

    private sealed class SongOffsetEntry
    {
        public double Offset { get; set; }

        public bool FollowDefault { get; set; }

        public long LastUsedTicks { get; set; }
    }
}
