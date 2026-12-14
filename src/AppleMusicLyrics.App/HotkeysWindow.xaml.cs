using System.Windows;
using System.Windows.Input;
using AppleMusicLyrics.App.Controllers;
using AppleMusicLyrics.App.Localization;

namespace AppleMusicLyrics.App;

internal partial class HotkeysWindow : Window
{
    private readonly HotkeyBindings _bindings;
    private readonly ShortcutRow[] _rows;
    public bool Saved { get; private set; }

    public HotkeysWindow(HotkeyBindings bindings, string? warning)
    {
        InitializeComponent();
        _bindings = bindings;
        _rows = bindings.Current.Select(pair => new ShortcutRow(pair.Key, pair.Value)).ToArray();
        Shortcuts.ItemsSource = _rows;
        Status.Text = warning ?? string.Empty;
        LocalizationManager.Instance.LanguageChanged += OnLanguageChanged;
        Closed += (_, _) => LocalizationManager.Instance.LanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged(object? sender, EventArgs e) => Shortcuts.Items.Refresh();

    private void Cancel_OnClick(object sender, RoutedEventArgs e) => Close();

    private void Save_OnClick(object sender, RoutedEventArgs e)
    {
        var settings = _rows.ToDictionary(row => row.Action,
            row => new HotkeyBinding(row.Enabled, row.Modifiers, row.MainKey));
        if (_bindings.Save(settings) is { } message)
        {
            Status.Text = message;
            return;
        }
        Saved = true;
        Close();
    }

    private sealed class ShortcutRow(HotkeyAction action, HotkeyBinding binding)
    {
        public HotkeyAction Action { get; } = action;
        public string Name => LocalizationManager.Instance.Text($"Hotkeys.{Action}");
        public bool Enabled { get; set; } = binding.Enabled;
        public ModifierKeys Modifiers { get; set; } = binding.Modifiers;
        public Key MainKey { get; set; } = binding.MainKey;
        public IReadOnlyDictionary<ModifierKeys, string> ModifierOptions => HotkeyBinding.ModifierNames;
        public IReadOnlyDictionary<Key, string> KeyOptions => HotkeyBinding.KeyNames;
    }
}
