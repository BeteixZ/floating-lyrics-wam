using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using AppleMusicLyrics.App;
using AppleMusicLyrics.App.Controllers;
using Xunit;

namespace AppleMusicLyrics.Tests.Configuration;

[Collection("Localization")]
public sealed class HotkeyBindingsTests : IDisposable
{
    private readonly string _path = Path.Combine(AppContext.BaseDirectory, $"{Guid.NewGuid():N}.json");
    private readonly HashSet<int> _claimed = [];
    private readonly List<int> _attempts = [];
    private int? _busy;

    private HotkeyBindings CreateBindings() => new(_path, (id, _) =>
    {
        _attempts.Add(id);
        return id != _busy && _claimed.Add(id);
    }, id => Assert.True(_claimed.Remove(id)));

    [Fact]
    public void FirstRun_DoesNotRegisterOrPersistAnything()
    {
        using var bindings = CreateBindings();
        Assert.Null(bindings.Load());
        Assert.Equal(Enum.GetValues<HotkeyAction>().Length, bindings.Current.Count);
        Assert.All(bindings.Current.Values, binding => Assert.False(binding.Enabled));
        Assert.Empty(_attempts);
        Assert.False(File.Exists(_path));
    }

    [Fact]
    public void Editor_OnlyRegistersCheckedShortcutsAfterSave()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var bindings = CreateBindings();
                var window = new HotkeysWindow(bindings, null);
                try
                {
                    var list = (ItemsControl)window.FindName("Shortcuts");
                    // Hidden windows need not generate item containers. Lay out the editor's real
                    // template against its first row without showing a window or registering keys.
                    var presenter = new ContentPresenter { Content = list.Items[0], ContentTemplate = list.ItemTemplate };
                    presenter.ApplyTemplate();
                    presenter.Measure(new Size(520, 60));
                    presenter.Arrange(new Rect(0, 0, 520, 60));
                    presenter.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
                    presenter.UpdateLayout();
                    var toggle = (CheckBox)list.ItemTemplate.FindName("EnableShortcut", presenter);
                    var key = (ComboBox)list.ItemTemplate.FindName("KeySelector", presenter);
                    Assert.False(toggle.IsChecked);
                    Assert.False(key.IsEnabled);
                    Assert.Equal(Key.L, key.SelectedValue);
                    toggle.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
                    toggle.GetBindingExpression(ToggleButton.IsCheckedProperty)!.UpdateSource();
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
                    Assert.True(key.IsEnabled);
                    key.SetCurrentValue(Selector.SelectedValueProperty, Key.F6);
                    key.GetBindingExpression(Selector.SelectedValueProperty)!.UpdateSource();
                    Assert.Empty(_claimed);
                    ((Button)window.FindName("SaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.True(window.Saved);
                    Assert.Equal(Key.F6, bindings.Current[HotkeyAction.ToggleOverlay].MainKey);
                    Assert.Single(_claimed);
                }
                finally { if (!window.Saved) window.Close(); }
            }
            catch (Exception error) { failure = error; }
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(20))) throw new TimeoutException("Shortcut editor test timed out.");
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [Fact]
    public void SaveAndReload_RetainsDisabledChoicesAndReleasesOnlyActiveKeys()
    {
        var earlier = new HotkeyBinding(true, ModifierKeys.Control | ModifierKeys.Shift, Key.F4);
        var later = earlier with { Enabled = false, MainKey = Key.F5 };
        using (var bindings = CreateBindings())
        {
            var settings = new Dictionary<HotkeyAction, HotkeyBinding>(bindings.Current)
            {
                [HotkeyAction.Advance] = earlier,
                [HotkeyAction.Delay] = later,
            };
            Assert.Null(bindings.Save(settings));
            Assert.Equal(earlier.RegistrationId, Assert.Single(_claimed));
        }
        Assert.Empty(_claimed);
        using var reloaded = CreateBindings();
        Assert.Null(reloaded.Load());
        Assert.Equal(later, reloaded.Current[HotkeyAction.Delay]);
        Assert.True(reloaded.TryGetAction(earlier.RegistrationId, out var action));
        Assert.Equal(HotkeyAction.Advance, action);
        var disabled = new Dictionary<HotkeyAction, HotkeyBinding>(reloaded.Current)
        {
            [HotkeyAction.Advance] = earlier with { Enabled = false }
        };
        Assert.Null(reloaded.Save(disabled));
        Assert.Empty(_claimed);
    }

    [Fact]
    public void SwappingTwoShortcuts_NeverReleasesOrRegistersThemAgain()
    {
        using var bindings = CreateBindings();
        var left = new HotkeyBinding(true, ModifierKeys.Alt, Key.Left);
        var right = left with { MainKey = Key.Right };
        Assert.Null(bindings.Save(new() { [HotkeyAction.Advance] = left, [HotkeyAction.Delay] = right }));
        Assert.Null(bindings.Save(new() { [HotkeyAction.Advance] = right, [HotkeyAction.Delay] = left }));
        Assert.Equal(2, _attempts.Count);
        Assert.True(bindings.TryGetAction(left.RegistrationId, out var action));
        Assert.Equal(HotkeyAction.Delay, action);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DuplicateOrBusyShortcut_RollsBackNewRegistrationsAndPreservesOriginalFile(bool duplicate)
    {
        using var bindings = CreateBindings();
        var old = new HotkeyBinding(true, ModifierKeys.Control | ModifierKeys.Alt, Key.L);
        Assert.Null(bindings.Save(new() { [HotkeyAction.ToggleOverlay] = old }));
        var original = File.ReadAllText(_path);
        var first = old with { MainKey = Key.R };
        var second = duplicate ? first : old with { MainKey = Key.T };
        if (!duplicate) _busy = second.RegistrationId;

        var error = bindings.Save(new() { [HotkeyAction.Refresh] = first, [HotkeyAction.ToggleTranslation] = second });
        Assert.Contains(second.ToString(), error);
        Assert.Equal(old.RegistrationId, Assert.Single(_claimed));
        Assert.Equal(original, File.ReadAllText(_path));
        Assert.True(bindings.TryGetAction(old.RegistrationId, out var action));
        Assert.Equal(HotkeyAction.ToggleOverlay, action);
    }

    [Fact]
    public void LockedFile_RollsBackRegistrations()
    {
        using var bindings = CreateBindings();
        var old = new HotkeyBinding(true, ModifierKeys.Control, Key.F6);
        Assert.Null(bindings.Save(new() { [HotkeyAction.Refresh] = old }));
        using var locked = File.Open(_path, FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.NotNull(bindings.Save(new() { [HotkeyAction.Refresh] = old with { MainKey = Key.F7 } }));
        Assert.Equal(old.RegistrationId, Assert.Single(_claimed));
    }

    [Fact]
    public void BusyShortcutAtStartup_DoesNotPreventOtherActions()
    {
        var one = new HotkeyBinding(true, ModifierKeys.Alt, Key.PageUp);
        var two = one with { MainKey = Key.PageDown };
        using (var writer = CreateBindings())
            Assert.Null(writer.Save(new() { [HotkeyAction.Advance] = one, [HotkeyAction.Delay] = two }));
        _busy = one.RegistrationId;
        using var bindings = CreateBindings();
        Assert.Contains(one.ToString(), bindings.Load());
        Assert.Equal(two.RegistrationId, Assert.Single(_claimed));
        Assert.True(bindings.Current[HotkeyAction.Advance].Enabled);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"Advance":{"Enabled":true,"Modifiers":"None","MainKey":"A"}}""")]
    [InlineData("""{"Advance":{"Enabled":true,"Modifiers":"Control","MainKey":"F12"}}""")]
    public void BadSettings_NeverRegisterOrOverwrite(string json)
    {
        File.WriteAllText(_path, json);
        using var bindings = CreateBindings();
        Assert.NotNull(bindings.Load());
        Assert.Empty(_attempts);
        Assert.Equal(json, File.ReadAllText(_path));
    }

    public void Dispose() => File.Delete(_path);
}
