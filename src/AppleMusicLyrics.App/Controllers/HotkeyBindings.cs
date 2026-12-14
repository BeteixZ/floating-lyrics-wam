using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Input;
using AppleMusicLyrics.App.Localization;

namespace AppleMusicLyrics.App.Controllers;

internal enum HotkeyAction { ToggleOverlay, ToggleClickThrough, Advance, Delay, Refresh, ToggleTranslation }

internal readonly record struct HotkeyBinding(bool Enabled, ModifierKeys Modifiers, Key MainKey)
{
    // Restrict global shortcuts to explicit combinations. Never intercept an ordinary typed key.
    public static readonly IReadOnlyDictionary<ModifierKeys, string> ModifierNames = new Dictionary<ModifierKeys, string>
    {
        [ModifierKeys.Control | ModifierKeys.Alt] = "Ctrl + Alt",
        [ModifierKeys.Control | ModifierKeys.Shift] = "Ctrl + Shift",
        [ModifierKeys.Alt | ModifierKeys.Shift] = "Alt + Shift",
        [ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift] = "Ctrl + Alt + Shift",
        [ModifierKeys.Control] = "Ctrl",
        [ModifierKeys.Alt] = "Alt",
    };

    public static readonly IReadOnlyDictionary<Key, string> KeyNames = BuildKeyNames();

    private static Dictionary<Key, string> BuildKeyNames()
    {
        var keys = new Dictionary<Key, string>();
        for (var key = Key.A; key <= Key.Z; key++) keys[key] = key.ToString();
        for (var key = Key.D0; key <= Key.D9; key++) keys[key] = key.ToString()[1..];
        // F12 is reserved for the debugger.
        for (var key = Key.F1; key <= Key.F11; key++) keys[key] = key.ToString();
        foreach (var key in new[] { Key.Left, Key.Right, Key.Up, Key.Down, Key.Home, Key.End, Key.Space })
            keys[key] = key.ToString();
        keys[Key.PageUp] = "PgUp";
        keys[Key.PageDown] = "PgDn";
        return keys;
    }

    // Each chord has its own application-local ID. Swapping actions on two registered chords
    // changes only their dispatch targets, with no window in which another app can claim them.
    [JsonIgnore]
    public int RegistrationId => 0x4000 | ((int)Modifiers << 8) | KeyInterop.VirtualKeyFromKey(MainKey);

    public override string ToString() => $"{ModifierNames[Modifiers]} + {KeyNames[MainKey]}";
}

/// <summary>Owns the active registrations and commits changes only after the whole edit succeeds.</summary>
internal sealed class HotkeyBindings(string path, Func<int, HotkeyBinding, bool> register, Action<int> unregister)
    : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        WriteIndented = true,
    };

    private static Dictionary<HotkeyAction, HotkeyBinding> Defaults()
    {
        const ModifierKeys modifiers = ModifierKeys.Control | ModifierKeys.Alt;
        return new()
        {
            [HotkeyAction.ToggleOverlay] = new(false, modifiers, Key.L),
            [HotkeyAction.ToggleClickThrough] = new(false, modifiers, Key.P),
            [HotkeyAction.Advance] = new(false, modifiers, Key.PageUp),
            [HotkeyAction.Delay] = new(false, modifiers, Key.PageDown),
            [HotkeyAction.Refresh] = new(false, modifiers, Key.R),
            [HotkeyAction.ToggleTranslation] = new(false, modifiers, Key.T),
        };
    }

    private readonly LocalizationManager _text = LocalizationManager.Instance;
    private Dictionary<int, HotkeyAction> _active = [];
    public IReadOnlyDictionary<HotkeyAction, HotkeyBinding> Current { get; private set; } = Defaults();

    public bool TryGetAction(int id, out HotkeyAction action) => _active.TryGetValue(id, out action);

    public string? Load()
    {
        try
        {
            var saved = JsonSerializer.Deserialize<Dictionary<HotkeyAction, HotkeyBinding>>(
                File.ReadAllText(path), JsonOptions) ?? throw new JsonException();
            var settings = Defaults();
            foreach (var (action, binding) in saved)
            {
                if (!settings.ContainsKey(action) || !HotkeyBinding.ModifierNames.ContainsKey(binding.Modifiers)
                    || !HotkeyBinding.KeyNames.ContainsKey(binding.MainKey)) throw new JsonException();
                settings[action] = binding;
            }
            Current = settings;
            return Apply(settings, persist: false);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return _text.Text("Hotkeys.ReadFailed");
        }
    }

    public string? Save(Dictionary<HotkeyAction, HotkeyBinding> settings) => Apply(settings, persist: true);

    private string? Apply(Dictionary<HotkeyAction, HotkeyBinding> settings, bool persist)
    {
        var next = new Dictionary<int, HotkeyAction>();
        var committed = false;
        string? warning = null;
        try
        {
            foreach (var (action, binding) in settings)
            {
                if (!binding.Enabled) continue;
                var id = binding.RegistrationId;
                if (next.ContainsKey(id)) return _text.Format("Hotkeys.Duplicate", binding);
                if (!_active.ContainsKey(id) && !register(id, binding))
                {
                    warning ??= _text.Format("Hotkeys.Unavailable", binding);
                    if (persist) return warning;
                    // At startup keep the other saved shortcuts available.
                    continue;
                }
                next.Add(id, action);
            }

            if (persist) WriteSettings(settings);
            foreach (var id in _active.Keys)
                if (!next.ContainsKey(id)) unregister(id);
            _active = next;
            Current = new Dictionary<HotkeyAction, HotkeyBinding>(settings);
            committed = true;
            return warning;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return _text.Text("Hotkeys.SaveFailed");
        }
        finally
        {
            if (!committed)
                foreach (var id in next.Keys)
                    if (!_active.ContainsKey(id)) unregister(id);
        }
    }

    private void WriteSettings(Dictionary<HotkeyAction, HotkeyBinding> settings)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public void Dispose()
    {
        foreach (var id in _active.Keys) unregister(id);
        _active.Clear();
    }
}
