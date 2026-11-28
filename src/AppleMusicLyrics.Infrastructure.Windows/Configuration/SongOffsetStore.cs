using System.Text.Json;
using AppleMusicLyrics.Core.Abstractions;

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

    public double? TryGetOffset(string? artist, string? title)
    {
        var key = BuildKey(artist, title);
        if (key is null)
        {
            return null;
        }

        lock (_gate)
        {
            var entries = TryEnsureLoaded() ?? _pending;
            if (!entries.TryGetValue(key, out var entry))
            {
                return null;
            }

            entry.LastUsedTicks = DateTimeOffset.UtcNow.UtcTicks;
            return entry.Offset;
        }
    }

    /// <summary>
    /// Remembers the offset for this run and saves it. False when it could not be saved: the
    /// file could not be read or written. The offset then applies until the app exits, and is
    /// saved with the next change once the file can be read again.
    /// </summary>
    public bool RememberOffset(string? artist, string? title, double offsetSeconds)
    {
        var key = BuildKey(artist, title);
        if (key is null || !double.IsFinite(offsetSeconds))
        {
            return false;
        }

        lock (_gate)
        {
            var entry = new SongOffsetEntry
            {
                Offset = offsetSeconds,
                LastUsedTicks = DateTimeOffset.UtcNow.UtcTicks,
            };
            var entries = TryEnsureLoaded();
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
            loaded[key] = entry;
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
            var json = File.ReadAllText(_path);
            var loaded = JsonSerializer.Deserialize<Dictionary<string, SongOffsetEntry>>(json);
            return loaded is null
                ? new Dictionary<string, SongOffsetEntry>(StringComparer.Ordinal)
                : new Dictionary<string, SongOffsetEntry>(loaded, StringComparer.Ordinal);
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

        public long LastUsedTicks { get; set; }
    }
}
