using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using AppleMusicLyrics.App.Composition;

namespace AppleMusicLyrics.App.Controllers;

internal sealed class HotkeyController : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModNoRepeat = 0x4000;
    private readonly HwndSource _source;
    private readonly HotkeyBindings _bindings;
    private readonly Action<HotkeyAction> _execute;
    private HotkeysWindow? _window;
    private string? _startupWarning;
    private bool _disposed;

    public HotkeyController(HwndSource source, Action<HotkeyAction> execute, Action<string> reportWarning)
    {
        _source = source;
        _execute = execute;
        var hwnd = source.Handle;
        _bindings = new HotkeyBindings(AppCompositionRoot.GetWritableDataPath("hotkeys.json"),
            (id, binding) => RegisterHotKey(hwnd, id, (uint)binding.Modifiers | ModNoRepeat,
                (uint)KeyInterop.VirtualKeyFromKey(binding.MainKey)),
            id => UnregisterHotKey(hwnd, id));
        source.AddHook(HandleMessage);
        _startupWarning = _bindings.Load();
        if (_startupWarning is not null) reportWarning(_startupWarning);
    }

    public void ShowSettings()
    {
        if (_disposed) return;
        if (_window is null)
        {
            _window = new HotkeysWindow(_bindings, _startupWarning);
            _window.Closed += (_, _) =>
            {
                if (_window?.Saved == true) _startupWarning = null;
                _window = null;
            };
            _window.Show();
        }
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private IntPtr HandleMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WmHotkey || !_bindings.TryGetAction((int)wParam, out var action)) return IntPtr.Zero;
        handled = true;
        if (_window is null)
        {
            _source.Dispatcher.InvokeAsync(() =>
            {
                if (!_disposed && _window is null) _execute(action);
            });
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!_source.IsDisposed) _source.RemoveHook(HandleMessage);
        _bindings.Dispose();
        _window?.Close();
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
}
