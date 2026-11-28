using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using AppleMusicLyrics.Core.Updates;

namespace AppleMusicLyrics.Infrastructure.Windows.Updates;

public enum UpdateFailure
{
    NoPackage,
    Network,
    DownloadTimeout,
    Verification,
    InvalidPackage,
    NotWritable,
}

public sealed class UpdateException(UpdateFailure failure, Exception? inner = null)
    : Exception($"Update failed: {failure}", inner)
{
    public UpdateFailure Failure { get; } = failure;
}

public readonly record struct UpdateDownloadProgress(double Fraction, bool Retrying = false);

public sealed class UpdateRollbackException(string backupDirectory)
    : IOException($"Could not fully restore the previous version. Its files are backed up in {backupDirectory}.")
{
    public string BackupDirectory { get; } = backupDirectory;
}

/// <summary>
/// Downloads, verifies, and installs a release package for the portable (unzipped) app.
/// <para>
/// Installing works in two processes. The running app stages the new version in
/// <c>%LOCALAPPDATA%\AppleMusicLyrics\updates\staging-&lt;version&gt;</c>, copies its OWN
/// executable to a helper folder, starts that copy with <see cref="ApplyArgument"/>, and exits.
/// The helper waits for the old process to exit, backs up the files it replaces, and starts the
/// new app. If an installation or restart fails, the helper restores the previous installation.
/// </para>
/// </summary>
public sealed class UpdateInstaller(string updatesRoot, TimeSpan? downloadIdleTimeout = null)
{
    public const string ExecutableName = "AppleMusicLyrics.App.exe";
    public const string ApplyArgument = "--apply-update";
    public const string UpdatedArgument = "--updated";
    public const string ReadyArgument = "--ready";
    /// <summary>
    /// Follows <see cref="UpdatedArgument"/> with a signal name. The updated app sets the signal
    /// once it has started, and the helper keeps the backup until then. Helpers from 1.0 and
    /// earlier pass no signal and only check that the app is still running after four seconds.
    /// </summary>
    public const string StartedArgument = "--started";
    private const string StagingPrefix = "staging-";
    private const string HelperPrefix = "helper-";
    private const string RollbackPrefix = "rollback-";
    private readonly TimeSpan _downloadIdleTimeout = downloadIdleTimeout ?? TimeSpan.FromSeconds(20);

    public string UpdatesRoot { get; } = updatesRoot;

    /// <summary>
    /// Downloads <paramref name="release"/>'s package, checks its size and SHA-256 digest, and
    /// extracts it to a fresh staging folder. Returns that folder.
    /// </summary>
    public async Task<string> DownloadAndStageAsync(HttpClient httpClient, ReleaseInfo release,
        IProgress<UpdateDownloadProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var asset = release.Package ?? throw new UpdateException(UpdateFailure.NoPackage);
        var name = $"{SafeName(release.Version.ToString())}-{Guid.NewGuid():N}";
        var download = Path.Combine(UpdatesRoot, $"{name}.zip.part");
        var staging = Path.Combine(UpdatesRoot, StagingPrefix + name);
        var staged = false;

        try
        {
            Directory.CreateDirectory(UpdatesRoot);
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    await DownloadVerifiedAsync(httpClient, asset, download, progress, cancellationToken).ConfigureAwait(false);
                    break;
                }
                catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested)
                {
                    if (attempt > 0) throw new UpdateException(UpdateFailure.DownloadTimeout, error);
                    progress?.Report(new(0, Retrying: true));
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            // ExtractToDirectory rejects entries that would land outside the destination.
            ZipFile.ExtractToDirectory(download, staging);
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(Path.Combine(staging, ExecutableName)))
                throw new UpdateException(UpdateFailure.InvalidPackage);
            staged = true;
        }
        catch (HttpRequestException error)
        {
            throw new UpdateException(UpdateFailure.Network, error);
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            throw new UpdateException(UpdateFailure.InvalidPackage, error);
        }
        finally
        {
            TryDelete(download);
            if (!staged) TryDeleteDirectory(staging);
        }

        return staging;
    }

    private async Task DownloadVerifiedAsync(HttpClient httpClient, ReleaseAsset asset, string path,
        IProgress<UpdateDownloadProgress>? progress, CancellationToken cancellationToken)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        idle.CancelAfter(_downloadIdleTimeout);
        using var response = await httpClient.GetAsync(asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead,
            idle.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var expected = asset.Size > 0 ? asset.Size : response.Content.Headers.ContentLength ?? 0;

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long received = 0;
        idle.CancelAfter(_downloadIdleTimeout);
        await using var input = await response.Content.ReadAsStreamAsync(idle.Token).ConfigureAwait(false);
        idle.CancelAfter(Timeout.InfiniteTimeSpan);
        await using (var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            var buffer = new byte[81920];
            while (true)
            {
                idle.CancelAfter(_downloadIdleTimeout);
                var read = await input.ReadAsync(buffer.AsMemory(), idle.Token).ConfigureAwait(false);
                idle.CancelAfter(Timeout.InfiniteTimeSpan);
                if (read == 0) break;
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                hash.AppendData(buffer, 0, read);
                received += read;
                if (expected > 0) progress?.Report(new(Math.Min(1.0, received / (double)expected)));
            }
        }

        if (asset.Size > 0 && received != asset.Size) throw new UpdateException(UpdateFailure.Verification);
        // A package without a published digest is never installed.
        if (asset.Sha256 is not { Length: 64 } digest
            || !string.Equals(Convert.ToHexStringLower(hash.GetHashAndReset()), digest, StringComparison.OrdinalIgnoreCase))
        {
            throw new UpdateException(UpdateFailure.Verification);
        }
    }

    /// <summary>True when the app can replace its own files in <paramref name="directory"/>.</summary>
    public static bool CanWriteTo(string directory)
    {
        try
        {
            var probe = Path.Combine(directory, $".update-probe-{Guid.NewGuid():N}");
            using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Copies the running executable (<paramref name="currentExecutable"/>) to a fresh helper
    /// folder outside the install folder, so it can replace the install folder's files. Returns
    /// the helper's path.
    /// </summary>
    public string PrepareHelper(string currentExecutable)
    {
        var directory = Path.Combine(UpdatesRoot, HelperPrefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var helper = Path.Combine(directory, ExecutableName);
        File.Copy(currentExecutable, helper, overwrite: true);
        return helper;
    }

    /// <summary>
    /// Start information for <paramref name="helperExecutable"/> to copy
    /// <paramref name="stagingDirectory"/> into <paramref name="installDirectory"/> once
    /// <paramref name="processId"/> has exited.
    /// </summary>
    public static ProcessStartInfo CreateApplyStartInfo(string helperExecutable, string stagingDirectory,
        string installDirectory, int processId, string? readySignalName = null)
    {
        var start = new ProcessStartInfo(helperExecutable)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(helperExecutable)!,
        };
        start.ArgumentList.Add(ApplyArgument);
        start.ArgumentList.Add("--source");
        start.ArgumentList.Add(stagingDirectory);
        start.ArgumentList.Add("--target");
        start.ArgumentList.Add(installDirectory);
        start.ArgumentList.Add("--pid");
        start.ArgumentList.Add(processId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (readySignalName is not null)
        {
            start.ArgumentList.Add(ReadyArgument);
            start.ArgumentList.Add(readySignalName);
        }
        return start;
    }

    /// <summary>Parses the arguments <see cref="CreateApplyStartInfo"/> produces.</summary>
    public static bool TryParseApplyArguments(IReadOnlyList<string> args, out string sourceDirectory,
        out string targetDirectory, out int processId) =>
        TryParseApplyArguments(args, out sourceDirectory, out targetDirectory, out processId, out _);

    /// <summary>Also returns the signal the helper sets once it has taken over the update.</summary>
    public static bool TryParseApplyArguments(IReadOnlyList<string> args, out string sourceDirectory,
        out string targetDirectory, out int processId, out string? readySignalName)
    {
        sourceDirectory = string.Empty;
        targetDirectory = string.Empty;
        processId = 0;
        readySignalName = null;
        if (args.Count == 0 || args[0] != ApplyArgument) return false;
        for (var index = 1; index + 1 < args.Count; index += 2)
        {
            if (args[index] == "--source") sourceDirectory = args[index + 1];
            else if (args[index] == "--target") targetDirectory = args[index + 1];
            else if (args[index] == "--pid") _ = int.TryParse(args[index + 1], out processId);
            else if (args[index] == ReadyArgument && UpdateHandoff.IsValidSignalName(args[index + 1]))
                readySignalName = args[index + 1];
        }
        return sourceDirectory.Length > 0 && targetDirectory.Length > 0;
    }

    /// <summary>The signal an updated app sets once it has started, or null when none was passed.</summary>
    public static string? FindStartedSignal(IReadOnlyList<string> args)
    {
        for (var index = 0; index + 1 < args.Count; index++)
        {
            if (args[index] == StartedArgument && UpdateHandoff.IsValidSignalName(args[index + 1]))
                return args[index + 1];
        }

        return null;
    }

    /// <summary>
    /// Backup folders an installation left behind. A helper deletes its backup once the new
    /// version is running or the old one is restored, so a remaining folder after no helper is
    /// active means an update was interrupted or could not be rolled back completely.
    /// </summary>
    public IReadOnlyList<string> FindLeftoverBackups()
    {
        try
        {
            return Directory.Exists(UpdatesRoot)
                ? Directory.GetDirectories(UpdatesRoot, RollbackPrefix + "*")
                : [];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// Runs inside the helper: waits for the old app to exit, then copies
    /// <paramref name="sourceDirectory"/> over <paramref name="targetDirectory"/>. Both folders must
    /// contain the app, so a tampered argument cannot spray files into another folder.
    /// </summary>
    /// <summary>
    /// The checks <see cref="Apply"/> makes before touching anything. The helper runs them
    /// before telling the running app it may exit, so a staged package that went missing (an
    /// antivirus quarantine, say) leaves the old app running instead of closing it for nothing.
    /// </summary>
    public static bool CanApply(string sourceDirectory, string targetDirectory, out string problem)
    {
        var source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourceDirectory));
        var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetDirectory));
        problem = !File.Exists(Path.Combine(source, ExecutableName))
            ? $"Refusing to install: {source} does not contain {ExecutableName}."
            : !File.Exists(Path.Combine(target, ExecutableName))
                ? $"Refusing to install: {target} does not contain {ExecutableName}."
                : IsInside(source, target) || IsInside(target, source)
                    ? "The staging and installation folders overlap."
                    : string.Empty;
        return problem.Length == 0;
    }

    public static bool Apply(string sourceDirectory, string targetDirectory, int processId, TimeSpan waitTimeout,
        Action<string> log, Func<bool>? startUpdatedApplication = null)
    {
        var source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourceDirectory));
        var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetDirectory));
        if (!CanApply(source, target, out var problem))
        {
            log(problem);
            return false;
        }

        if (!WaitForExit(processId, waitTimeout))
        {
            log($"Process {processId} did not exit in time. Installation was skipped.");
            return false;
        }
        // Checked again: the staged files can disappear while the old app is closing.
        if (!CanApply(source, target, out problem))
        {
            log(problem);
            return false;
        }

        // Keep backups separate from staging and helper folders. The restarted app cleans those
        // folders on startup, while this helper may still need to roll back.
        var backup = Path.Combine(Path.GetDirectoryName(source)!, $"{RollbackPrefix}{Guid.NewGuid():N}");
        var transaction = new UpdateFileTransaction(target, backup);
        try
        {
            Directory.CreateDirectory(backup);
            var files = Directory.GetFiles(source, "*", SearchOption.AllDirectories);
            var executable = Path.Combine(source, ExecutableName);
            // Without the new executable the old one would start and pass for a successful update.
            if (!files.Contains(executable, StringComparer.OrdinalIgnoreCase))
                throw new IOException($"The staged package lost {ExecutableName}.");
            foreach (var file in files.OrderBy(file => file.Equals(executable, StringComparison.OrdinalIgnoreCase))
                         .ThenBy(file => file, StringComparer.OrdinalIgnoreCase))
                transaction.Replace(file, Path.GetRelativePath(source, file));

            if (startUpdatedApplication is not null && !startUpdatedApplication())
                throw new IOException("The updated application did not start.");
        }
        catch (Exception error)
        {
            log($"Update failed: {error.Message}");
            if (!transaction.RollBack(log)) throw new UpdateRollbackException(backup);
            TryDeleteDirectory(backup);
            log("The previous installation is intact.");
            return false;
        }

        TryDeleteDirectory(backup);
        log($"Installed {source} into {target}.");
        return true;
    }

    private static bool IsInside(string directory, string parent)
    {
        var relative = Path.GetRelativePath(parent, directory);
        return !Path.IsPathRooted(relative) && relative != ".."
            && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    /// <summary>Removes staging and helper folders and partial downloads, except the folder the current process runs from.</summary>
    public void CleanUp(string? keepDirectory = null)
    {
        if (!Directory.Exists(UpdatesRoot)) return;
        var keep = keepDirectory is null ? null : Path.GetFullPath(keepDirectory).TrimEnd('\\');
        foreach (var directory in Directory.EnumerateDirectories(UpdatesRoot, StagingPrefix + "*")
            .Concat(Directory.EnumerateDirectories(UpdatesRoot, HelperPrefix + "*")))
        {
            if (keep is not null && string.Equals(Path.GetFullPath(directory).TrimEnd('\\'), keep, StringComparison.OrdinalIgnoreCase))
                continue;
            TryDeleteDirectory(directory);
        }
        foreach (var part in Directory.EnumerateFiles(UpdatesRoot, "*.zip.part")) TryDelete(part);
    }

    private static bool WaitForExit(int processId, TimeSpan timeout)
    {
        if (processId <= 0) return true;
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.WaitForExit(timeout);
        }
        catch (ArgumentException)
        {
            return true; // Already exited.
        }
    }

    private static string SafeName(string value) =>
        string.Concat(value.Select(character => char.IsLetterOrDigit(character) || character is '.' or '-' ? character : '_'));

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { Directory.Delete(path, recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}
