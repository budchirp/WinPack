using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using WinPack.Core.Abstractions;
using WinPack.Core.Enums;
using WinPack.Core.Exceptions;
using WinPack.Core.Interfaces;
using WinPack.Core.Models;
using WinPack.Infrastructure.FileSystem;

namespace WinPack.Infrastructure.Services;

public sealed class ApplicationLifecycleService : IApplicationLifecycleService
{
    private readonly IWinPackStoragePaths _storagePaths;
    private readonly IApplicationRepository _applicationRepository;
    private readonly IApplicationVersionRepository _versionRepository;
    private readonly IApplicationRegistrationRepository _registrationRepository;
    private readonly IPackageManifestStore _manifestStore;
    private readonly SandboxEnvironmentService _sandboxEnvironment;
    private readonly ICommandShimService _commandShimService;
    private readonly ApplicationCurrentDirectoryService _currentDirectoryService;
    private readonly StartMenuShortcutService _shortcutService;
    private readonly ILogger<ApplicationLifecycleService> _logger;

    public ApplicationLifecycleService(
        IWinPackStoragePaths storagePaths,
        IApplicationRepository applicationRepository,
        IApplicationVersionRepository versionRepository,
        IApplicationRegistrationRepository registrationRepository,
        IPackageManifestStore manifestStore,
        SandboxEnvironmentService sandboxEnvironment,
        ICommandShimService commandShimService,
        ApplicationCurrentDirectoryService currentDirectoryService,
        StartMenuShortcutService shortcutService,
        ILogger<ApplicationLifecycleService> logger)
    {
        _storagePaths = storagePaths;
        _applicationRepository = applicationRepository;
        _versionRepository = versionRepository;
        _registrationRepository = registrationRepository;
        _manifestStore = manifestStore;
        _sandboxEnvironment = sandboxEnvironment;
        _commandShimService = commandShimService;
        _currentDirectoryService = currentDirectoryService;
        _shortcutService = shortcutService;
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
        try
        {
            await _currentDirectoryService.SynchronizeAsync(application.Id, application.InstallDirectory, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(exception, "Could not prepare the current folder for application {ApplicationId}", application.Id);
        }

        var isCli = manifest?.Kind == PackageKind.Cli;
        var processStartInfo = new ProcessStartInfo
        {
            FileName = application.ExecutablePath,
            WorkingDirectory = isCli ? _sandboxEnvironment.GetHomeDirectory(application.Id) : application.InstallDirectory,
            UseShellExecute = false,
            CreateNoWindow = false,
        };

        if (!string.IsNullOrWhiteSpace(manifest?.LaunchArguments))
        {
            processStartInfo.Arguments = _sandboxEnvironment.ExpandVariables(
                application.Id,
                application.InstallDirectory,
                manifest.LaunchArguments);
        }

        foreach (var environmentVariable in _sandboxEnvironment.Build(application.Id, application.InstallDirectory, manifest))
        {
            processStartInfo.Environment[environmentVariable.Key] = environmentVariable.Value;
        }

        try
        {
            Process.Start(processStartInfo);
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            _logger.LogError(exception, "Could not start application {ApplicationId}", application.Id);
            throw new WinPackException($"{application.Name} could not be started. {exception.Message}", exception);
        }

        _logger.LogInformation("Launched application {ApplicationId} version {Version}", application.Id, application.CurrentVersion);
    }

    public async Task UninstallAsync(string applicationId, bool deleteUserData, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);

        var application = await GetRequiredApplicationAsync(applicationId, cancellationToken).ConfigureAwait(false);
        var activeManifest = await TryReadActiveManifestAsync(application, cancellationToken).ConfigureAwait(false);
        await StopApplicationProcessesAsync(applicationId, cancellationToken).ConfigureAwait(false);

        var directories = new List<string>();

        if (deleteUserData)
        {
            directories.Add(_storagePaths.GetApplicationDataDirectory(applicationId));
        }

        directories.Add(_storagePaths.GetApplicationCacheDirectory(applicationId));
        directories.Add(_storagePaths.GetApplicationDirectory(applicationId));
        directories.Add(_storagePaths.GetApplicationMetadataDirectory(applicationId));

        foreach (var directory in directories)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!Directory.Exists(directory))
            {
                continue;
            }

            try
            {
                await DirectoryDeleter.DeleteAsync(directory, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _logger.LogError(exception, "Could not remove directory {Directory} while uninstalling {ApplicationId}", directory, applicationId);
                throw new WinPackException(
                    $"WinPack could not remove '{directory}'. Close any running {application.Name} windows and try again.",
                    exception);
            }
        }

        await _applicationRepository.DeleteAsync(applicationId, cancellationToken).ConfigureAwait(false);

        try
        {
            await _commandShimService.RemoveAsync(applicationId, activeManifest, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Could not remove command shims for application {ApplicationId}", applicationId);
        }

        try
        {
            await _shortcutService.RemoveAsync(applicationId, application.Name, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Could not remove the Start Menu shortcut for application {ApplicationId}", applicationId);
        }

        _logger.LogInformation("Uninstalled application {ApplicationId}", applicationId);
    }

    public async Task ActivateVersionAsync(string applicationId, string version, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        var application = await GetRequiredApplicationAsync(applicationId, cancellationToken).ConfigureAwait(false);
        var versions = await _versionRepository.GetByApplicationIdAsync(applicationId, cancellationToken).ConfigureAwait(false);
        var targetVersion = versions.FirstOrDefault(applicationVersion => string.Equals(applicationVersion.Version, version, StringComparison.OrdinalIgnoreCase));

        if (targetVersion is null)
        {
            throw new EntityNotFoundException(nameof(ApplicationVersion), $"{applicationId}@{version}");
        }

        if (targetVersion.IsActive)
        {
            return;
        }

        var manifest = await _manifestStore.ReadAsync(applicationId, targetVersion.Version, cancellationToken).ConfigureAwait(false);
        if (manifest is null)
        {
            throw new WinPackException(
                $"The package metadata for {application.Name} version {targetVersion.Version} is missing. Reinstall the application to repair it.");
        }

        var executablePath = ManagedPaths.ResolveWithin(targetVersion.Directory, manifest.Executable);
        if (!File.Exists(executablePath))
        {
            throw new WinPackException(
                $"The executable for {application.Name} version {targetVersion.Version} was not found at '{executablePath}'. Reinstall the application to repair it.");
        }

        await _commandShimService.ValidateCommandsAsync(applicationId, manifest, cancellationToken).ConfigureAwait(false);
        _sandboxEnvironment.EnsureApplicationDirectories(applicationId);

        var previousActiveVersionRecord = versions.FirstOrDefault(applicationVersion => applicationVersion.IsActive);
        var previousActiveVersion = previousActiveVersionRecord?.Version;
        var previousActiveVersionDirectory = previousActiveVersionRecord?.Directory;
        var previousManifest = previousActiveVersion is null
            ? null
            : await _manifestStore.ReadAsync(applicationId, previousActiveVersion, cancellationToken).ConfigureAwait(false);

        var updatedApplication = application with
        {
            CurrentVersion = targetVersion.Version,
            InstallDirectory = targetVersion.Directory,
            ExecutablePath = executablePath,
            Status = ApplicationStatus.Installed,
        };

        await _registrationRepository.ActivateVersionAsync(
            updatedApplication,
            targetVersion.Version,
            cancellationToken).ConfigureAwait(false);

        var currentDirectoryPrepared = false;
        var shortcutPrepared = false;
        try
        {
            currentDirectoryPrepared = true;
            await _currentDirectoryService.SynchronizeAsync(applicationId, targetVersion.Directory, cancellationToken).ConfigureAwait(false);

            shortcutPrepared = true;
            await _shortcutService.SynchronizeAsync(updatedApplication, manifest, cancellationToken: cancellationToken).ConfigureAwait(false);

            await _commandShimService.SynchronizeAsync(
                applicationId,
                previousManifest,
                manifest,
                targetVersion.Directory,
                cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            if (shortcutPrepared)
            {
                await RestoreShortcutAsync(
                    updatedApplication,
                    previousManifest,
                    manifest.Name).ConfigureAwait(false);
            }

            if (currentDirectoryPrepared)
            {
                await RestoreCurrentDirectoryAsync(
                    applicationId,
                    previousActiveVersionDirectory).ConfigureAwait(false);
            }

            await RestorePreviousActivationAsync(application, previousActiveVersion).ConfigureAwait(false);
            throw;
        }

        _logger.LogInformation("Activated version {Version} of application {ApplicationId}", targetVersion.Version, applicationId);
    }

    private async Task RestoreShortcutAsync(
        Application application,
        PackageManifest? previousManifest,
        string currentApplicationName)
    {
        try
        {
            if (previousManifest is not null)
            {
                await _shortcutService.SynchronizeAsync(
                    application,
                    previousManifest,
                    currentApplicationName,
                    CancellationToken.None).ConfigureAwait(false);
            }
            else
            {
                await _shortcutService.RemoveAsync(application.Id, currentApplicationName, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Could not restore the Start Menu shortcut for application {ApplicationId}",
                application.Id);
        }
    }

    private async Task RestoreCurrentDirectoryAsync(string applicationId, string? previousVersionDirectory)
    {
        try
        {
            if (previousVersionDirectory is not null)
            {
                await _currentDirectoryService.SynchronizeAsync(
                    applicationId,
                    previousVersionDirectory,
                    CancellationToken.None).ConfigureAwait(false);
            }
            else
            {
                _currentDirectoryService.Remove(applicationId);
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Could not restore the current folder link for application {ApplicationId}", applicationId);
        }
    }

    private async Task RestorePreviousActivationAsync(Application originalApplication, string? previousActiveVersion)
    {
        if (previousActiveVersion is null)
        {
            return;
        }

        try
        {
            await _registrationRepository.ActivateVersionAsync(
                originalApplication,
                previousActiveVersion,
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Could not restore version {Version} of application {ApplicationId}",
                previousActiveVersion,
                originalApplication.Id);
        }
    }

    private async Task StopApplicationProcessesAsync(string applicationId, CancellationToken cancellationToken)
    {
        var applicationDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_storagePaths.GetApplicationDirectory(applicationId)));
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
                catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    _logger.LogWarning(exception, "Could not stop process {ProcessId} for application {ApplicationId}", process.Id, applicationId);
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
                catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
                {
                    _logger.LogWarning(exception, "Could not wait for process {ProcessId} of application {ApplicationId} to exit", process.Id, applicationId);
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

            await Task.Delay(200, cancellationToken).ConfigureAwait(false);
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
            catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or NotSupportedException or ArgumentException)
            {
            }

            process.Dispose();
        }

        return processes;
    }

    private async Task<PackageManifest?> TryReadActiveManifestAsync(Application application, CancellationToken cancellationToken)
    {
        try
        {
            return await _manifestStore.ReadAsync(application.Id, application.CurrentVersion, cancellationToken).ConfigureAwait(false);
        }
        catch (WinPackException exception)
        {
            _logger.LogWarning(exception, "Could not read metadata for application {ApplicationId} while uninstalling", application.Id);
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
