using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using WinPack.Core.Abstractions;
using WinPack.Core.Enums;
using WinPack.Core.Exceptions;
using WinPack.Core.Interfaces;
using WinPack.Core.Models;
using WinPack.Infrastructure.FileSystem;
using WinPack.Infrastructure.Installation;

namespace WinPack.Infrastructure.Services;

public sealed class ApplicationLifecycleService : IApplicationLifecycleService
{
    private readonly IWinPackPaths _paths;
    private readonly IApplicationRepository _applicationRepository;
    private readonly IApplicationVersionRepository _versionRepository;
    private readonly InstalledManifestStore _manifestStore;
    private readonly SandboxEnvironmentService _sandboxEnvironment;
    private readonly ICommandShimService _commandShimService;
    private readonly ILogger<ApplicationLifecycleService> _logger;

    public ApplicationLifecycleService(
        IWinPackPaths paths,
        IApplicationRepository applicationRepository,
        IApplicationVersionRepository versionRepository,
        InstalledManifestStore manifestStore,
        SandboxEnvironmentService sandboxEnvironment,
        ICommandShimService commandShimService,
        ILogger<ApplicationLifecycleService> logger)
    {
        _paths = paths;
        _applicationRepository = applicationRepository;
        _versionRepository = versionRepository;
        _manifestStore = manifestStore;
        _sandboxEnvironment = sandboxEnvironment;
        _commandShimService = commandShimService;
        _logger = logger;
    }

    public async Task LaunchAsync(string applicationId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);

        var application = await GetRequiredApplicationAsync(applicationId, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        if (!File.Exists(application.ExecutablePath))
        {
            throw new WinPackException(
                $"The executable for {application.Name} was not found at '{application.ExecutablePath}'. Reinstall the application to repair it.");
        }

        var manifest = await _manifestStore.ReadAsync(application.Id, application.CurrentVersion, cancellationToken).ConfigureAwait(false);
        _sandboxEnvironment.EnsureApplicationDirectories(application.Id);

        var isCli = manifest?.Kind == PackageKind.Cli;
        var startInfo = new ProcessStartInfo
        {
            FileName = application.ExecutablePath,
            WorkingDirectory = isCli ? _sandboxEnvironment.GetHomeDirectory(application.Id) : application.InstallDirectory,
            UseShellExecute = false,
            CreateNoWindow = false,
        };

        if (!string.IsNullOrWhiteSpace(manifest?.LaunchArguments))
        {
            startInfo.Arguments = _sandboxEnvironment.ExpandVariables(
                application.Id,
                application.InstallDirectory,
                manifest.LaunchArguments);
        }

        foreach (var pair in _sandboxEnvironment.Build(application.Id, application.InstallDirectory, manifest))
        {
            startInfo.Environment[pair.Key] = pair.Value;
        }

        try
        {
            Process.Start(startInfo);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            _logger.LogError(ex, "Could not start application {ApplicationId}", application.Id);
            throw new WinPackException($"{application.Name} could not be started. {ex.Message}", ex);
        }

        _logger.LogInformation("Launched application {ApplicationId} version {Version}", application.Id, application.CurrentVersion);
    }

    public async Task UninstallAsync(string applicationId, bool deleteUserData, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);

        var application = await GetRequiredApplicationAsync(applicationId, cancellationToken).ConfigureAwait(false);
        var activeManifest = await TryReadActiveManifestAsync(application, cancellationToken).ConfigureAwait(false);
        StopApplicationProcesses(applicationId, cancellationToken);

        var directories = new List<string>();

        if (deleteUserData)
        {
            directories.Add(_paths.GetApplicationDataDirectory(applicationId));
        }

        directories.Add(_paths.GetApplicationCacheDirectory(applicationId));
        directories.Add(_paths.GetApplicationDirectory(applicationId));
        directories.Add(_paths.GetApplicationMetadataDirectory(applicationId));

        foreach (var directory in directories)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!Directory.Exists(directory))
            {
                continue;
            }

            try
            {
                DeleteDirectoryWithRetry(directory, cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogError(ex, "Could not remove directory {Directory} while uninstalling {ApplicationId}", directory, applicationId);
                throw new WinPackException(
                    $"WinPack could not remove '{directory}'. Close any running {application.Name} windows and try again.",
                    ex);
            }
        }

        await _applicationRepository.DeleteAsync(applicationId, cancellationToken).ConfigureAwait(false);

        try
        {
            await _commandShimService.RemoveAsync(applicationId, activeManifest, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not remove command shims for application {ApplicationId}", applicationId);
        }

        _logger.LogInformation("Uninstalled application {ApplicationId}", applicationId);
    }

    public async Task ActivateVersionAsync(string applicationId, string version, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        var application = await GetRequiredApplicationAsync(applicationId, cancellationToken).ConfigureAwait(false);
        var versions = await _versionRepository.GetByApplicationIdAsync(applicationId, cancellationToken).ConfigureAwait(false);
        var target = versions.FirstOrDefault(item => string.Equals(item.Version, version, StringComparison.OrdinalIgnoreCase));

        if (target is null)
        {
            throw new EntityNotFoundException(nameof(ApplicationVersion), $"{applicationId}@{version}");
        }

        if (target.IsActive)
        {
            return;
        }

        var manifest = await _manifestStore.ReadAsync(applicationId, target.Version, cancellationToken).ConfigureAwait(false);
        if (manifest is null)
        {
            throw new WinPackException(
                $"The package metadata for {application.Name} version {target.Version} is missing. Reinstall the application to repair it.");
        }

        var executablePath = ManagedPaths.Resolve(target.Directory, manifest.Executable);
        if (!File.Exists(executablePath))
        {
            throw new WinPackException(
                $"The executable for {application.Name} version {target.Version} was not found at '{executablePath}'. Reinstall the application to repair it.");
        }

        await _commandShimService.ValidateCommandsAsync(applicationId, manifest, cancellationToken).ConfigureAwait(false);
        _sandboxEnvironment.EnsureApplicationDirectories(applicationId);

        var previousActiveVersion = versions.FirstOrDefault(item => item.IsActive)?.Version;
        var previousManifest = previousActiveVersion is null
            ? null
            : await _manifestStore.ReadAsync(applicationId, previousActiveVersion, cancellationToken).ConfigureAwait(false);

        var updated = application with
        {
            CurrentVersion = target.Version,
            InstallDirectory = target.Directory,
            ExecutablePath = executablePath,
            Status = ApplicationStatus.Installed,
        };

        await _versionRepository.SetActiveAsync(applicationId, target.Version, cancellationToken).ConfigureAwait(false);

        try
        {
            await _applicationRepository.UpdateAsync(updated, cancellationToken).ConfigureAwait(false);
            await _commandShimService.SyncAsync(
                applicationId,
                previousManifest,
                manifest,
                target.Directory,
                cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await RestorePreviousActivationAsync(application, previousActiveVersion).ConfigureAwait(false);
            throw;
        }

        _logger.LogInformation("Activated version {Version} of application {ApplicationId}", target.Version, applicationId);
    }

    private async Task RestorePreviousActivationAsync(Application original, string? previousActiveVersion)
    {
        if (previousActiveVersion is not null)
        {
            try
            {
                await _versionRepository.SetActiveAsync(original.Id, previousActiveVersion, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not restore version {Version} of application {ApplicationId}", previousActiveVersion, original.Id);
            }
        }

        try
        {
            await _applicationRepository.UpdateAsync(original, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not restore application record for {ApplicationId}", original.Id);
        }
    }

    private void StopApplicationProcesses(string applicationId, CancellationToken cancellationToken)
    {
        var applicationDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_paths.GetApplicationDirectory(applicationId)));
        var directoryPrefix = Path.EndsInDirectorySeparator(applicationDirectory)
            ? applicationDirectory
            : applicationDirectory + Path.DirectorySeparatorChar;
        var deadline = DateTime.UtcNow.AddSeconds(5);
        var logged = false;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var processes = FindApplicationProcesses(directoryPrefix);
            if (processes.Count == 0)
            {
                return;
            }

            if (!logged)
            {
                _logger.LogInformation(
                    "Stopping {ProcessCount} running process(es) for application {ApplicationId}",
                    processes.Count,
                    applicationId);
                logged = true;
            }

            foreach (var process in processes)
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    _logger.LogWarning(ex, "Could not stop process {ProcessId} for application {ApplicationId}", process.Id, applicationId);
                }
            }

            foreach (var process in processes)
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.WaitForExit(5000);
                    }
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
                {
                    _logger.LogWarning(ex, "Could not wait for process {ProcessId} of application {ApplicationId} to exit", process.Id, applicationId);
                }
                finally
                {
                    process.Dispose();
                }
            }

            if (DateTime.UtcNow >= deadline)
            {
                return;
            }

            Thread.Sleep(200);
        }
    }

    private static List<Process> FindApplicationProcesses(string directoryPrefix)
    {
        var processes = new List<Process>();

        foreach (var process in Process.GetProcesses())
        {
            try
            {
                var executablePath = process.MainModule?.FileName;
                if (executablePath is not null &&
                    Path.GetFullPath(executablePath).StartsWith(directoryPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    processes.Add(process);
                    continue;
                }
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException or ArgumentException)
            {
            }

            process.Dispose();
        }

        return processes;
    }

    private void DeleteDirectoryWithRetry(string directory, CancellationToken cancellationToken)
    {
        const int maxAttempts = 10;

        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!Directory.Exists(directory))
            {
                return;
            }

            try
            {
                DeleteDirectory(directory);
                return;
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < maxAttempts)
            {
                Thread.Sleep(300);
            }
        }
    }

    private static void DeleteDirectory(string directory)
    {
        var attributes = File.GetAttributes(directory);
        if ((attributes & FileAttributes.ReadOnly) != 0)
        {
            File.SetAttributes(directory, attributes & ~FileAttributes.ReadOnly);
        }

        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            if ((attributes & FileAttributes.Directory) != 0)
            {
                Directory.Delete(directory, recursive: false);
            }
            else
            {
                File.Delete(directory);
            }

            return;
        }

        if ((attributes & FileAttributes.Directory) == 0)
        {
            File.SetAttributes(directory, attributes & ~FileAttributes.ReadOnly);
            File.Delete(directory);
            return;
        }

        foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
        {
            DeleteDirectory(entry);
        }

        Directory.Delete(directory, recursive: false);
    }

    private async Task<PackageManifest?> TryReadActiveManifestAsync(Application application, CancellationToken cancellationToken)
    {
        try
        {
            return await _manifestStore.ReadAsync(application.Id, application.CurrentVersion, cancellationToken).ConfigureAwait(false);
        }
        catch (WinPackException ex)
        {
            _logger.LogWarning(ex, "Could not read metadata for application {ApplicationId} while uninstalling", application.Id);
            return null;
        }
    }

    private async Task<Application> GetRequiredApplicationAsync(string applicationId, CancellationToken cancellationToken)
    {
        var application = await _applicationRepository.GetByIdAsync(applicationId, cancellationToken).ConfigureAwait(false);
        if (application is null)
        {
            throw new EntityNotFoundException(nameof(Application), applicationId);
        }

        return application;
    }
}
