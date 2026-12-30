using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using WinPack.Core.Abstractions;
using WinPack.Core.Enums;
using WinPack.Core.Exceptions;
using WinPack.Core.Interfaces;
using WinPack.Core.Models;
using WinPack.Core.Packages;
using WinPack.Core.Validation;
using WinPack.Infrastructure.FileSystem;
using WinPack.Infrastructure.Services;

namespace WinPack.Infrastructure.Installation;

public sealed class WinPackPackageInstaller : IPackageInstallationService
{
    private const int CopyBufferSize = 81920;

    private readonly IWinPackPaths _paths;
    private readonly IApplicationRepository _applicationRepository;
    private readonly IApplicationVersionRepository _versionRepository;
    private readonly IInstallationRepository _installationRepository;
    private readonly InstalledManifestStore _manifestStore;
    private readonly SandboxEnvironmentService _sandboxEnvironment;
    private readonly ICommandShimService _commandShimService;
    private readonly ILogger<WinPackPackageInstaller> _logger;

    public WinPackPackageInstaller(
        IWinPackPaths paths,
        IApplicationRepository applicationRepository,
        IApplicationVersionRepository versionRepository,
        IInstallationRepository installationRepository,
        InstalledManifestStore manifestStore,
        SandboxEnvironmentService sandboxEnvironment,
        ICommandShimService commandShimService,
        ILogger<WinPackPackageInstaller> logger)
    {
        _paths = paths;
        _applicationRepository = applicationRepository;
        _versionRepository = versionRepository;
        _installationRepository = installationRepository;
        _manifestStore = manifestStore;
        _sandboxEnvironment = sandboxEnvironment;
        _commandShimService = commandShimService;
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
            layout = await Task.Run(() => InspectPackage(packagePath, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidPackageException or ManifestValidationException or OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _logger.LogWarning(ex, "Could not read package {PackagePath}", packagePath);
            throw new InvalidPackageException($"The package could not be read. {ex.Message}", ex);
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

        var finalDirectory = _paths.GetVersionDirectory(manifest.Id, manifest.Version);
        if (Directory.Exists(finalDirectory))
        {
            throw new WinPackException(
                $"The version folder for {manifest.Name} {manifest.Version} already exists on disk. Remove '{finalDirectory}' and try again.");
        }

        await _commandShimService.ValidateCommandsAsync(manifest.Id, manifest, cancellationToken).ConfigureAwait(false);

        var previousActiveVersion = existingVersions?.FirstOrDefault(version => version.IsActive)?.Version;
        PackageManifest? previousManifest = null;
        if (previousActiveVersion is not null)
        {
            previousManifest = await _manifestStore.ReadAsync(manifest.Id, previousActiveVersion, cancellationToken).ConfigureAwait(false);
        }

        var dataDirectory = _paths.GetApplicationDataDirectory(manifest.Id);
        var cacheDirectory = _paths.GetApplicationCacheDirectory(manifest.Id);
        var dataDirectoryExisted = Directory.Exists(dataDirectory);
        var cacheDirectoryExisted = Directory.Exists(cacheDirectory);

        var stagingDirectory = Path.Combine(_paths.StagingDirectory, $"install-{Guid.NewGuid():N}");
        progress?.Report(new PackageInstallationProgress(PackageInstallationStage.Extracting, 0, layout.Files.Count));

        try
        {
            await Task.Run(
                () => ExtractPayload(packagePath, layout, stagingDirectory, progress, cancellationToken),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidPackageException or OperationCanceledException)
        {
            TryDeleteDirectory(stagingDirectory);
            throw;
        }
        catch (InvalidDataException ex)
        {
            TryDeleteDirectory(stagingDirectory);
            throw new InvalidPackageException($"The package payload is damaged. {ex.Message}", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDeleteDirectory(stagingDirectory);
            _logger.LogError(ex, "Could not extract package {PackagePath}", packagePath);
            throw new WinPackException($"The package could not be extracted. {ex.Message}", ex);
        }

        try
        {
            Directory.CreateDirectory(_paths.GetApplicationVersionsDirectory(manifest.Id));
            Directory.Move(stagingDirectory, finalDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDeleteDirectory(stagingDirectory);
            _logger.LogError(ex, "Could not move the extracted package into {FinalDirectory}", finalDirectory);
            throw new WinPackException($"The extracted application could not be placed in '{finalDirectory}'. {ex.Message}", ex);
        }

        var now = DateTimeOffset.UtcNow;
        var executablePath = ManagedPaths.Resolve(finalDirectory, manifest.Executable);
        var installedFiles = layout.Files.Select(file => file.RelativePath).ToList();
        var isUpdate = existingApplication is not null;
        var setupRelativePath = layout.Files
            .FirstOrDefault(file => string.Equals(file.RelativePath, PackageFormat.SetupExecutableName, StringComparison.OrdinalIgnoreCase))
            ?.RelativePath;

        var application = new Application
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
        };

        var metadataSaved = false;
        var applicationCreated = false;
        var versionAdded = false;

        try
        {
            _sandboxEnvironment.EnsureApplicationDirectories(manifest.Id);

            if (setupRelativePath is not null)
            {
                progress?.Report(new PackageInstallationProgress(PackageInstallationStage.RunningSetup));
                await RunSetupAsync(
                    manifest,
                    finalDirectory,
                    ManagedPaths.Resolve(finalDirectory, setupRelativePath),
                    cancellationToken).ConfigureAwait(false);
            }

            progress?.Report(new PackageInstallationProgress(PackageInstallationStage.Registering));

            await _manifestStore.SaveAsync(manifest, cancellationToken).ConfigureAwait(false);
            metadataSaved = true;

            if (existingApplication is null)
            {
                await _applicationRepository.AddAsync(application, cancellationToken).ConfigureAwait(false);
                applicationCreated = true;
            }
            else
            {
                application = existingApplication with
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
            }

            await _versionRepository.AddAsync(new ApplicationVersion
            {
                ApplicationId = manifest.Id,
                Version = manifest.Version,
                Directory = finalDirectory,
                InstalledAt = now,
                IsActive = true,
            }, cancellationToken).ConfigureAwait(false);
            versionAdded = true;

            if (existingApplication is not null)
            {
                await _applicationRepository.UpdateAsync(application, cancellationToken).ConfigureAwait(false);
            }

            await _installationRepository.SaveAsync(new InstallationRecord
            {
                ApplicationId = manifest.Id,
                InstalledFiles = installedFiles,
            }, cancellationToken).ConfigureAwait(false);

            await _commandShimService.SyncAsync(
                manifest.Id,
                previousManifest,
                manifest,
                finalDirectory,
                cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await RollbackAsync(
                manifest,
                existingApplication,
                applicationCreated,
                versionAdded,
                previousActiveVersion,
                metadataSaved,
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
        PackageManifest manifest,
        Application? existingApplication,
        bool applicationCreated,
        bool versionAdded,
        string? previousActiveVersion,
        bool metadataSaved,
        string finalDirectory,
        bool isUpdate,
        bool removeNewDataDirectory,
        bool removeNewCacheDirectory)
    {
        try
        {
            if (applicationCreated)
            {
                await _applicationRepository.DeleteAsync(manifest.Id, CancellationToken.None).ConfigureAwait(false);
            }
            else if (versionAdded && existingApplication is not null)
            {
                await _versionRepository.DeleteAsync(manifest.Id, manifest.Version, CancellationToken.None).ConfigureAwait(false);
                if (previousActiveVersion is not null)
                {
                    await _versionRepository.SetActiveAsync(manifest.Id, previousActiveVersion, CancellationToken.None).ConfigureAwait(false);
                }

                await _applicationRepository.UpdateAsync(existingApplication, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not roll back the database changes for {ApplicationId} {Version}", manifest.Id, manifest.Version);
        }

        if (metadataSaved)
        {
            try
            {
                _manifestStore.Delete(manifest.Id, manifest.Version);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Could not remove package metadata for {ApplicationId} {Version}", manifest.Id, manifest.Version);
            }
        }

        TryDeleteDirectory(finalDirectory);

        if (removeNewDataDirectory)
        {
            TryDeleteDirectory(_paths.GetApplicationDataDirectory(manifest.Id));
        }

        if (removeNewCacheDirectory)
        {
            TryDeleteDirectory(_paths.GetApplicationCacheDirectory(manifest.Id));
        }

        if (!isUpdate)
        {
            TryDeleteEmptyDirectory(_paths.GetApplicationMetadataDirectory(manifest.Id));
            TryDeleteEmptyDirectory(_paths.GetApplicationVersionsDirectory(manifest.Id));
            TryDeleteEmptyDirectory(_paths.GetApplicationDirectory(manifest.Id));
        }
    }

    private async Task RunSetupAsync(
        PackageManifest manifest,
        string finalDirectory,
        string setupPath,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = setupPath,
            WorkingDirectory = finalDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        foreach (var pair in _sandboxEnvironment.Build(manifest.Id, finalDirectory, manifest))
        {
            startInfo.Environment[pair.Key] = pair.Value;
        }

        _logger.LogInformation(
            "Running setup program for application {ApplicationId} version {Version}",
            manifest.Id,
            manifest.Version);

        Process? process;
        try
        {
            process = Process.Start(startInfo);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            throw new WinPackException($"The setup program for {manifest.Name} could not be started. {ex.Message}", ex);
        }

        if (process is null)
        {
            throw new WinPackException($"The setup program for {manifest.Name} could not be started.");
        }

        using (process)
        {
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            try
            {
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                TryKillProcess(process);
                throw;
            }

            var output = await outputTask.ConfigureAwait(false);
            var error = await errorTask.ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(output))
            {
                _logger.LogDebug("Setup output for {ApplicationId}: {Output}", manifest.Id, output);
            }

            if (!string.IsNullOrWhiteSpace(error))
            {
                _logger.LogWarning("Setup error output for {ApplicationId}: {Error}", manifest.Id, error);
            }

            if (process.ExitCode != 0)
            {
                throw new WinPackException(
                    $"The setup program for {manifest.Name} failed with exit code {process.ExitCode}.");
            }
        }
    }

    private static void TryKillProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
        {
        }
    }

    private static PackageLayout InspectPackage(string packagePath, CancellationToken cancellationToken)
    {
        using var archive = ZipFile.OpenRead(packagePath);

        var payloadPrefix = $"{PackageFormat.PayloadDirectoryName}/";
        var files = new List<PackagePayloadEntry>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ZipArchiveEntry? manifestEntry = null;
        long totalBytes = 0;

        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var normalizedName = entry.FullName.Replace('\\', '/');
            if (normalizedName.Length == 0)
            {
                throw new InvalidPackageException("The package contains an entry without a name.");
            }

            if (normalizedName[0] == '/' || normalizedName.Contains(':', StringComparison.Ordinal))
            {
                throw new InvalidPackageException($"The package entry '{entry.FullName}' has an invalid path.");
            }

            if (normalizedName.EndsWith('/'))
            {
                var directoryName = normalizedName[..^1];
                var isPayloadDirectory =
                    string.Equals(directoryName, PackageFormat.PayloadDirectoryName, StringComparison.OrdinalIgnoreCase) ||
                    (directoryName.StartsWith(payloadPrefix, StringComparison.OrdinalIgnoreCase) &&
                     WindowsPathRules.IsValidRelativePath(directoryName));

                if (!isPayloadDirectory)
                {
                    throw new InvalidPackageException($"The package contains an unexpected directory entry '{entry.FullName}'.");
                }

                continue;
            }

            if (string.Equals(normalizedName, PackageFormat.ManifestEntryName, StringComparison.OrdinalIgnoreCase))
            {
                if (manifestEntry is not null)
                {
                    throw new InvalidPackageException("The package contains more than one manifest entry.");
                }

                manifestEntry = entry;
                continue;
            }

            if (!normalizedName.StartsWith(payloadPrefix, StringComparison.OrdinalIgnoreCase) ||
                normalizedName.Length == payloadPrefix.Length)
            {
                throw new InvalidPackageException($"The package contains an unexpected entry '{entry.FullName}'.");
            }

            if (!WindowsPathRules.IsValidRelativePath(normalizedName))
            {
                throw new InvalidPackageException($"The package entry '{entry.FullName}' has an invalid path.");
            }

            var relativePath = normalizedName[payloadPrefix.Length..];
            if (!seenPaths.Add(relativePath))
            {
                throw new InvalidPackageException($"The package contains the entry '{entry.FullName}' more than once.");
            }

            if (files.Count >= PackageFormat.MaxPayloadEntries)
            {
                throw new InvalidPackageException($"The package contains more than {PackageFormat.MaxPayloadEntries} files.");
            }

            totalBytes += entry.Length;
            if (entry.Length < 0 || totalBytes > PackageFormat.MaxPayloadBytes)
            {
                throw new InvalidPackageException(
                    $"The package payload is larger than the supported maximum of {PackageFormat.MaxPayloadBytes / (1024 * 1024 * 1024)} GB.");
            }

            files.Add(new PackagePayloadEntry(entry.FullName, relativePath));
        }

        if (manifestEntry is null)
        {
            throw new InvalidPackageException($"The package does not contain a {PackageFormat.ManifestEntryName} manifest.");
        }

        var manifest = ReadManifest(manifestEntry);
        PackageManifestValidator.EnsureValid(manifest);

        var executable = manifest.Executable.Replace('\\', '/');
        if (!files.Any(file => string.Equals(file.RelativePath, executable, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidPackageException($"The package does not contain the executable '{manifest.Executable}'.");
        }

        foreach (var command in manifest.Commands)
        {
            var target = command.Target.Replace('\\', '/');
            if (!files.Any(file => string.Equals(file.RelativePath, target, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidPackageException(
                    $"The package does not contain the target '{command.Target}' for command '{command.Name}'.");
            }
        }

        return new PackageLayout(manifest, files);
    }

    private static PackageManifest ReadManifest(ZipArchiveEntry entry)
    {
        if (entry.Length > PackageFormat.MaxManifestBytes)
        {
            throw new InvalidPackageException($"The package manifest is larger than {PackageFormat.MaxManifestBytes / 1024} KB.");
        }

        string json;
        using (var stream = entry.Open())
        using (var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
        {
            var buffer = new char[PackageFormat.MaxManifestBytes + 1];
            var total = 0;
            while (total < buffer.Length)
            {
                var read = reader.Read(buffer, total, buffer.Length - total);
                if (read == 0)
                {
                    break;
                }

                total += read;
            }

            if (total > PackageFormat.MaxManifestBytes)
            {
                throw new InvalidPackageException($"The package manifest is larger than {PackageFormat.MaxManifestBytes / 1024} KB.");
            }

            json = new string(buffer, 0, total);
        }

        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidPackageException("The package manifest is empty.");
        }

        PackageManifest? manifest;
        try
        {
            manifest = PackageManifestJson.Deserialize(json);
        }
        catch (JsonException ex)
        {
            throw new InvalidPackageException($"The package manifest is not valid JSON. {ex.Message}", ex);
        }

        if (manifest is null)
        {
            throw new InvalidPackageException("The package manifest is empty.");
        }

        return manifest;
    }

    private static void ExtractPayload(
        string packagePath,
        PackageLayout layout,
        string stagingDirectory,
        IProgress<PackageInstallationProgress>? progress,
        CancellationToken cancellationToken)
    {
        var stagingRoot = Path.GetFullPath(stagingDirectory);
        var stagingPrefix = Path.EndsInDirectorySeparator(stagingRoot)
            ? stagingRoot
            : stagingRoot + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(stagingRoot);

        var entriesByName = layout.Files.ToDictionary(file => file.EntryName, StringComparer.Ordinal);
        var total = layout.Files.Count;
        var reportStep = Math.Max(1, total / 100);
        var completed = 0;
        long totalBytes = 0;

        using var archive = ZipFile.OpenRead(packagePath);
        var bytes = new byte[CopyBufferSize];

        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!entriesByName.TryGetValue(entry.FullName, out var payloadEntry))
            {
                continue;
            }

            var destination = ManagedPaths.Resolve(stagingRoot, payloadEntry.RelativePath);
            if (!destination.StartsWith(stagingPrefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidPackageException($"The package entry '{entry.FullName}' resolves outside the extraction directory.");
            }

            var parentDirectory = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(parentDirectory))
            {
                Directory.CreateDirectory(parentDirectory);
            }

            using (var source = entry.Open())
            using (var target = new FileStream(
                destination,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                CopyBufferSize,
                FileOptions.SequentialScan))
            {
                int read;
                while ((read = source.Read(bytes, 0, bytes.Length)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    totalBytes += read;
                    if (totalBytes > PackageFormat.MaxPayloadBytes)
                    {
                        throw new InvalidPackageException(
                            $"The package payload is larger than the supported maximum of {PackageFormat.MaxPayloadBytes / (1024 * 1024 * 1024)} GB.");
                    }

                    target.Write(bytes, 0, read);
                }
            }

            completed++;
            if (completed == total || completed % reportStep == 0)
            {
                progress?.Report(new PackageInstallationProgress(PackageInstallationStage.Extracting, completed, total));
            }
        }

        if (completed != total)
        {
            throw new InvalidPackageException("The package contents changed while it was being installed. Try again with a fresh copy of the package.");
        }

        var executablePath = ManagedPaths.Resolve(stagingRoot, layout.Manifest.Executable);
        if (!File.Exists(executablePath))
        {
            throw new InvalidPackageException($"The package does not contain the executable '{layout.Manifest.Executable}'.");
        }
    }

    private void TryDeleteDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not delete directory {Directory}", directory);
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

    private sealed record PackagePayloadEntry(string EntryName, string RelativePath);

    private sealed record PackageLayout(PackageManifest Manifest, IReadOnlyList<PackagePayloadEntry> Files);
}
