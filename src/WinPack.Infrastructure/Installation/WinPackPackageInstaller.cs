using Microsoft.Extensions.Logging;
using WinPack.Core.Abstractions;
using WinPack.Core.Enums;
using WinPack.Core.Exceptions;
using WinPack.Core.Interfaces;
using WinPack.Core.Models;
using WinPack.Core.Packages;
using WinPack.Infrastructure.FileSystem;
using WinPack.Infrastructure.Services;

namespace WinPack.Infrastructure.Installation;

public sealed class WinPackPackageInstaller : IPackageInstallationService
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
    private readonly ILogger<WinPackPackageInstaller> _logger;

    public WinPackPackageInstaller(
        IWinPackStoragePaths storagePaths,
        IApplicationRepository applicationRepository,
        IApplicationVersionRepository versionRepository,
        IApplicationRegistrationRepository registrationRepository,
        IPackageManifestStore manifestStore,
        SandboxEnvironmentService sandboxEnvironment,
        ICommandShimService commandShimService,
        ApplicationCurrentDirectoryService currentDirectoryService,
        StartMenuShortcutService shortcutService,
        ILogger<WinPackPackageInstaller> logger)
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

    public async Task<PackageInstallationResult> InstallAsync(
        string packagePath,
        IProgress<PackageInstallationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packagePath);
        cancellationToken.ThrowIfCancellationRequested();

        if (!File.Exists(packagePath))
        {
            throw new InvalidPackageException($"The package file '{packagePath}' does not exist.");
        }

        if (!string.Equals(Path.GetExtension(packagePath), PackageFormat.FileExtension, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidPackageException(
                $"'{Path.GetFileName(packagePath)}' is not a WinPack package. Packages use the {PackageFormat.FileExtension} extension.");
        }

        _logger.LogInformation("Installing package {PackagePath}", packagePath);
        progress?.Report(new PackageInstallationProgress(PackageInstallationStage.Validating));

        PackageLayout layout;
        try
        {
            layout = await Task.Run(() => PackageInspector.Inspect(packagePath, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidPackageException or ManifestValidationException or OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _logger.LogWarning(exception, "Could not read package {PackagePath}", packagePath);
            throw new InvalidPackageException($"The package could not be read. {exception.Message}", exception);
        }

        var manifest = layout.Manifest;
        var existingApplication = await _applicationRepository.GetByIdAsync(manifest.Id, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<ApplicationVersion>? existingVersions = null;
        if (existingApplication is not null)
        {
            existingVersions = await _versionRepository.GetByApplicationIdAsync(manifest.Id, cancellationToken).ConfigureAwait(false);
            if (existingVersions.Any(version => string.Equals(version.Version, manifest.Version, StringComparison.OrdinalIgnoreCase)))
            {
                throw new PackageAlreadyInstalledException(manifest.Id, manifest.Version);
            }
        }

        var finalDirectory = _storagePaths.GetVersionDirectory(manifest.Id, manifest.Version);
        if (Directory.Exists(finalDirectory))
        {
            throw new WinPackException(
                $"The version folder for {manifest.Name} {manifest.Version} already exists on disk. Remove '{finalDirectory}' and try again.");
        }

        await _commandShimService.ValidateCommandsAsync(manifest.Id, manifest, cancellationToken).ConfigureAwait(false);

        var previousActiveVersionRecord = existingVersions?.FirstOrDefault(version => version.IsActive);
        var previousActiveVersion = previousActiveVersionRecord?.Version;
        var previousActiveVersionDirectory = previousActiveVersionRecord?.Directory;
        PackageManifest? previousManifest = null;
        if (previousActiveVersion is not null)
        {
            previousManifest = await _manifestStore.ReadAsync(manifest.Id, previousActiveVersion, cancellationToken).ConfigureAwait(false);
        }

        var dataDirectory = _storagePaths.GetApplicationDataDirectory(manifest.Id);
        var cacheDirectory = _storagePaths.GetApplicationCacheDirectory(manifest.Id);
        var dataDirectoryExisted = Directory.Exists(dataDirectory);
        var cacheDirectoryExisted = Directory.Exists(cacheDirectory);
        var stagingDirectory = Path.Combine(_storagePaths.StagingDirectory, $"install-{Guid.NewGuid():N}");

        progress?.Report(new PackageInstallationProgress(PackageInstallationStage.Extracting, 0, layout.Files.Count));
        try
        {
            await Task.Run(
                () => PackageExtractor.Extract(packagePath, layout, stagingDirectory, progress, cancellationToken),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidPackageException or OperationCanceledException)
        {
            TryDeleteDirectory(stagingDirectory);
            throw;
        }
        catch (InvalidDataException exception)
        {
            TryDeleteDirectory(stagingDirectory);
            throw new InvalidPackageException($"The package payload is damaged. {exception.Message}", exception);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            TryDeleteDirectory(stagingDirectory);
            _logger.LogError(exception, "Could not extract package {PackagePath}", packagePath);
            throw new WinPackException($"The package could not be extracted. {exception.Message}", exception);
        }

        try
        {
            Directory.CreateDirectory(_storagePaths.GetApplicationVersionsDirectory(manifest.Id));
            Directory.Move(stagingDirectory, finalDirectory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            TryDeleteDirectory(stagingDirectory);
            _logger.LogError(exception, "Could not move the extracted package into {FinalDirectory}", finalDirectory);
            throw new WinPackException($"The extracted application could not be placed in '{finalDirectory}'. {exception.Message}", exception);
        }

        var now = DateTimeOffset.UtcNow;
        var executablePath = ManagedPaths.ResolveWithin(finalDirectory, manifest.Executable);
        var installedFiles = layout.Files.Select(file => file.RelativePath).ToList();
        var isUpdate = existingApplication is not null;
        var setupRelativePath = layout.Files
            .FirstOrDefault(file => string.Equals(file.RelativePath, PackageFormat.SetupExecutableName, StringComparison.OrdinalIgnoreCase))
            ?.RelativePath;

        var application = existingApplication is null
            ? new Application
            {
                Id = manifest.Id,
                Name = manifest.Name,
                Description = manifest.Description,
                Publisher = manifest.Publisher,
                CurrentVersion = manifest.Version,
                InstallDirectory = finalDirectory,
                ExecutablePath = executablePath,
                InstalledAt = now,
                UpdatedAt = now,
                InstallationType = InstallationType.WinPack,
                Status = ApplicationStatus.Installed,
            }
            : existingApplication with
            {
                Name = manifest.Name,
                Description = manifest.Description,
                Publisher = manifest.Publisher,
                CurrentVersion = manifest.Version,
                InstallDirectory = finalDirectory,
                ExecutablePath = executablePath,
                UpdatedAt = now,
                InstallationType = InstallationType.WinPack,
                Status = ApplicationStatus.Installed,
            };

        var version = new ApplicationVersion
        {
            ApplicationId = manifest.Id,
            Version = manifest.Version,
            Directory = finalDirectory,
            InstalledAt = now,
            IsActive = true,
        };

        var installationRecord = new InstallationRecord
        {
            ApplicationId = manifest.Id,
            InstalledFiles = installedFiles,
        };

        var metadataSaved = false;
        var registrationSaved = false;
        var currentDirectoryPrepared = false;
        var shortcutPrepared = false;

        try
        {
            _sandboxEnvironment.EnsureApplicationDirectories(manifest.Id);

            if (setupRelativePath is not null)
            {
                progress?.Report(new PackageInstallationProgress(PackageInstallationStage.RunningSetup));
                await SetupProcessExecutor.ExecuteAsync(
                    manifest,
                    ManagedPaths.ResolveWithin(finalDirectory, setupRelativePath),
                    finalDirectory,
                    _sandboxEnvironment.Build(manifest.Id, finalDirectory, manifest),
                    _logger,
                    cancellationToken).ConfigureAwait(false);
            }

            progress?.Report(new PackageInstallationProgress(PackageInstallationStage.Registering));

            await _manifestStore.SaveAsync(manifest, cancellationToken).ConfigureAwait(false);
            metadataSaved = true;

            await _registrationRepository.RegisterAsync(
                application,
                version,
                installationRecord,
                existingApplication is null,
                cancellationToken).ConfigureAwait(false);
            registrationSaved = true;

            currentDirectoryPrepared = true;
            await _currentDirectoryService.SynchronizeAsync(manifest.Id, finalDirectory, cancellationToken).ConfigureAwait(false);

            shortcutPrepared = true;
            await _shortcutService.SynchronizeAsync(
                application,
                manifest,
                existingApplication?.Name,
                cancellationToken).ConfigureAwait(false);

            await _commandShimService.SynchronizeAsync(
                manifest.Id,
                previousManifest,
                manifest,
                finalDirectory,
                cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await RollbackAsync(
                application,
                manifest,
                existingApplication,
                previousManifest,
                registrationSaved,
                previousActiveVersion,
                previousActiveVersionDirectory,
                metadataSaved,
                currentDirectoryPrepared,
                shortcutPrepared,
                finalDirectory,
                isUpdate,
                !dataDirectoryExisted,
                !cacheDirectoryExisted).ConfigureAwait(false);
            throw;
        }

        _logger.LogInformation(
            "Installed application {ApplicationId} version {Version} from {PackagePath}",
            manifest.Id,
            manifest.Version,
            packagePath);

        return new PackageInstallationResult
        {
            Manifest = manifest,
            Application = application,
            IsUpdate = isUpdate,
        };
    }

    private async Task RollbackAsync(
        Application application,
        PackageManifest manifest,
        Application? existingApplication,
        PackageManifest? previousManifest,
        bool registrationSaved,
        string? previousActiveVersion,
        string? previousActiveVersionDirectory,
        bool metadataSaved,
        bool currentDirectoryPrepared,
        bool shortcutPrepared,
        string finalDirectory,
        bool isUpdate,
        bool removeNewDataDirectory,
        bool removeNewCacheDirectory)
    {
        if (registrationSaved)
        {
            try
            {
                await _registrationRepository.RevertRegistrationAsync(
                    manifest.Id,
                    manifest.Version,
                    previousActiveVersion,
                    existingApplication,
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    exception,
                    "Could not roll back the database changes for {ApplicationId} {Version}",
                    manifest.Id,
                    manifest.Version);
            }
        }

        if (currentDirectoryPrepared)
        {
            try
            {
                if (previousActiveVersionDirectory is not null)
                {
                    await _currentDirectoryService.SynchronizeAsync(
                        manifest.Id,
                        previousActiveVersionDirectory,
                        CancellationToken.None).ConfigureAwait(false);
                }
                else
                {
                    _currentDirectoryService.Remove(manifest.Id);
                }
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "Could not restore the current folder link for application {ApplicationId}",
                    manifest.Id);
            }
        }

        if (shortcutPrepared)
        {
            try
            {
                if (existingApplication is not null && previousManifest is not null)
                {
                    await _shortcutService.SynchronizeAsync(
                        existingApplication,
                        previousManifest,
                        application.Name,
                        CancellationToken.None).ConfigureAwait(false);
                }
                else
                {
                    await _shortcutService.RemoveAsync(manifest.Id, manifest.Name, CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    exception,
                    "Could not restore the Start Menu shortcut for application {ApplicationId}",
                    manifest.Id);
            }
        }

        if (metadataSaved)
        {
            try
            {
                _manifestStore.Delete(manifest.Id, manifest.Version);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(
                    exception,
                    "Could not remove package metadata for {ApplicationId} {Version}",
                    manifest.Id,
                    manifest.Version);
            }
        }

        TryDeleteDirectory(finalDirectory);

        if (removeNewDataDirectory)
        {
            TryDeleteDirectory(_storagePaths.GetApplicationDataDirectory(manifest.Id));
        }

        if (removeNewCacheDirectory)
        {
            TryDeleteDirectory(_storagePaths.GetApplicationCacheDirectory(manifest.Id));
        }

        if (!isUpdate)
        {
            TryDeleteEmptyDirectory(_storagePaths.GetApplicationMetadataDirectory(manifest.Id));
            TryDeleteEmptyDirectory(_storagePaths.GetApplicationVersionsDirectory(manifest.Id));
            TryDeleteEmptyDirectory(_storagePaths.GetApplicationDirectory(manifest.Id));
        }
    }

    private void TryDeleteDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                DirectoryDeleter.DeleteRecursively(directory);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "Could not delete directory {Directory}", directory);
        }
    }

    private void TryDeleteEmptyDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: false);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
