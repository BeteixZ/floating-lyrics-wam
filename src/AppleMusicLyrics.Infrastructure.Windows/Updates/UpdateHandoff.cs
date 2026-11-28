using System.Diagnostics;

namespace AppleMusicLyrics.Infrastructure.Windows.Updates;

/// <summary>How an updated app's first start ended, as seen by the update helper.</summary>
public enum UpdatedStartup
{
    /// <summary>The app confirmed it started and is still running.</summary>
    Confirmed,
    /// <summary>The app exited before it confirmed, or right after.</summary>
    Exited,
    /// <summary>The app is running but did not confirm in time; it may be stuck.</summary>
    TimedOut,
}

/// <summary>
/// Named-event handshakes between the app and the update helper. The same signals confirm the
/// updated app's first start: see <see cref="WaitForStartup"/>.
/// <para>
/// Confirms that the update helper has taken over before the running app exits. Without it, a
/// helper that cannot start the installation (another update holds the lock) would leave the
/// user with no running app and no update. The app creates a named event, passes its name with
/// <see cref="UpdateInstaller.ReadyArgument"/>, and exits only after the helper sets it.
/// </para>
/// </summary>
public static class UpdateHandoff
{
    private const string Prefix = "AppleMusicLyrics_UpdateReady_";
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);

    public static string NewSignalName() => Prefix + Guid.NewGuid().ToString("N");

    public static bool IsValidSignalName(string? name) =>
        name is { Length: > 0 } && name.StartsWith(Prefix, StringComparison.Ordinal)
        && name.Length == Prefix.Length + 32 && name[Prefix.Length..].All(Uri.IsHexDigit);

    public static EventWaitHandle CreateSignal(string name) =>
        new(initialState: false, EventResetMode.ManualReset, name);

    /// <summary>Called by the helper once it holds the update lock. False if nobody is waiting.</summary>
    public static bool SignalReady(string? name)
    {
        if (!IsValidSignalName(name) || !EventWaitHandle.TryOpenExisting(name!, out var signal)) return false;
        using (signal) return signal.Set();
    }

    /// <summary>
    /// How long the helper waits for the updated app to confirm it started before it stops the
    /// app and restores the previous version. A normal start confirms within seconds.
    /// </summary>
    public static readonly TimeSpan StartupConfirmationTimeout = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Run by the helper after it started the updated app with <see cref="UpdateInstaller.StartedArgument"/>:
    /// waits until the app sets <paramref name="started"/> once its window has loaded and it is
    /// tracking playback. The helper keeps the previous version's backup until then.
    /// </summary>
    public static UpdatedStartup WaitForStartup(WaitHandle started, Func<bool> appHasExited, TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            // An app that confirmed and then died at once did not start.
            if (started.WaitOne(0)) return appHasExited() ? UpdatedStartup.Exited : UpdatedStartup.Confirmed;
            if (appHasExited()) return UpdatedStartup.Exited;
            var remaining = timeout - watch.Elapsed;
            if (remaining <= TimeSpan.Zero) return UpdatedStartup.TimedOut;
            started.WaitOne(remaining < PollInterval ? remaining : PollInterval);
        }
    }

    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// Waits until the helper reports it has taken over. False when it exits first or does not
    /// answer within <paramref name="timeout"/>; the caller then keeps running.
    /// </summary>
    public static async Task<bool> WaitForHelperAsync(WaitHandle ready, Func<bool> helperHasExited, TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            // A helper that signalled and then died installs nothing: keep running.
            if (ready.WaitOne(0)) return !helperHasExited();
            if (helperHasExited()) return false;
            if (watch.Elapsed >= timeout) return false;
            await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken).ConfigureAwait(false);
        }
    }
}
