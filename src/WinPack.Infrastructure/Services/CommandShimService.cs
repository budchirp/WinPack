using System.Runtime.Versioning;
using System.Text;
using Microsoft.Extensions.Logging;
using WinPack.Core.Abstractions;
using WinPack.Core.Enums;
using WinPack.Core.Exceptions;
using WinPack.Core.Interfaces;
using WinPack.Core.Models;
using WinPack.Core.Packages;
using WinPack.Infrastructure.FileSystem;

namespace WinPack.Infrastructure.Services;

[SupportedOSPlatform("windows")]
public sealed class CommandShimService : ICommandShimService
{
    private static readonly UTF8Encoding Utf8WithoutBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IWinPackStoragePaths _storagePaths;
    private readonly IApplicationRepository _applicationRepository;
    private readonly IApplicationVersionRepository _versionRepository;
    private readonly IPackageManifestStore _manifestStore;
    private readonly SandboxEnvironmentService _sandboxEnvironment;
    private readonly UserPathManager _userPathManager;
    private readonly ILogger<CommandShimService> _logger;

    public CommandShimService(
        IWinPackStoragePaths storagePaths,
        IApplicationRepository applicationRepository,
        IApplicationVersionRepository versionRepository,
        IPackageManifestStore manifestStore,
        SandboxEnvironmentService sandboxEnvironment,
        UserPathManager userPathManager,
        ILogger<CommandShimService> logger)
    {
        _storagePaths = storagePaths;
        _applicationRepository = applicationRepository;
        _versionRepository = versionRepository;
        _manifestStore = manifestStore;
        _sandboxEnvironment = sandboxEnvironment;
        _userPathManager = userPathManager;
        _logger = logger;
    }

    public async Task ValidateCommandsAsync(
        string applicationId,
        PackageManifest manifest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);
        ArgumentNullException.ThrowIfNull(manifest);
        cancellationToken.ThrowIfCancellationRequested();

        if (manifest.Commands.Count == 0)
        {
            return;
        }

        var applications = await _applicationRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        foreach (var application in applications)
        {
            if (string.Equals(application.Id, applicationId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var activeVersion = await _versionRepository.GetActiveAsync(application.Id, cancellationToken).ConfigureAwait(false);
            if (activeVersion is null)
            {
                continue;
            }

            var otherManifest = await _manifestStore.ReadAsync(application.Id, activeVersion.Version, cancellationToken).ConfigureAwait(false);
            if (otherManifest is null)
            {
                continue;
            }

            foreach (var command in manifest.Commands)
            {
                var conflict = otherManifest.Commands.FirstOrDefault(
                    existing => string.Equals(existing.Name, command.Name, StringComparison.OrdinalIgnoreCase));
                if (conflict is not null)
                {
                    throw new WinPackException(
                        $"The command '{command.Name}' is already provided by {application.Name}.");
                }
            }
        }
    }

    public async Task SynchronizeAsync(
        string applicationId,
        PackageManifest? previousManifest,
        PackageManifest manifest,
        string installDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(installDirectory);
        cancellationToken.ThrowIfCancellationRequested();

        await ValidateCommandsAsync(applicationId, manifest, cancellationToken).ConfigureAwait(false);

        var nextCommands = manifest.Commands;
        var previousCommands = previousManifest?.Commands ?? [];
        var nextNames = nextCommands.Select(command => command.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var affectedNames = previousCommands
            .Select(command => command.Name)
            .Concat(nextNames)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var launcherShimPath = _storagePaths.GetApplicationLauncherShimPath(applicationId);

        var backups = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in affectedNames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await BackupShimAsync(_storagePaths.GetCommandShimPath(name), backups, cancellationToken).ConfigureAwait(false);
        }

        await BackupShimAsync(launcherShimPath, backups, cancellationToken).ConfigureAwait(false);

        try
        {
            foreach (var command in previousCommands)
            {
                if (!nextNames.Contains(command.Name))
                {
                    DeleteShim(_storagePaths.GetCommandShimPath(command.Name));
                }
            }

            foreach (var command in nextCommands)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var content = BuildShim(applicationId, installDirectory, manifest, command);
                WriteShim(_storagePaths.GetCommandShimPath(command.Name), content);
            }

            WriteShim(launcherShimPath, BuildLauncherShim(applicationId));

            if (_userPathManager.EnsureDirectory(_storagePaths.CommandShimDirectory))
            {
                _logger.LogInformation("Added {CommandShimDirectory} to the user PATH", _storagePaths.CommandShimDirectory);
            }
        }
        catch (Exception exception)
        {
            RestoreShims(backups);
            if (exception is WinPackException or OperationCanceledException)
            {
                throw;
            }

            _logger.LogError(exception, "Could not update command shims for application {ApplicationId}", applicationId);
            throw new WinPackException($"WinPack could not update the commands for {manifest.Name}. {exception.Message}", exception);
        }
    }

    public async Task RemoveAsync(
        string applicationId,
        PackageManifest? manifest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);
        cancellationToken.ThrowIfCancellationRequested();

        var names = manifest?.Commands.Select(command => command.Name).ToHashSet(StringComparer.OrdinalIgnoreCase)
            ?? await FindOwnedShimNamesAsync(applicationId, cancellationToken).ConfigureAwait(false);
        var launcherShimPath = _storagePaths.GetApplicationLauncherShimPath(applicationId);

        try
        {
            foreach (var name in names)
            {
                cancellationToken.ThrowIfCancellationRequested();
                DeleteShim(_storagePaths.GetCommandShimPath(name));
            }

            DeleteShim(launcherShimPath);
            RemoveBinFromPathIfUnused();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or WinPackException)
        {
            _logger.LogWarning(exception, "Could not remove command shims for application {ApplicationId}", applicationId);
            throw new WinPackException($"WinPack could not remove the commands for '{applicationId}'. {exception.Message}", exception);
        }
    }

    public async Task ReconcileAsync(CancellationToken cancellationToken = default)
    {
        var applications = await _applicationRepository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        foreach (var application in applications)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var activeVersion = await _versionRepository.GetActiveAsync(application.Id, cancellationToken).ConfigureAwait(false);
                if (activeVersion is null)
                {
                    continue;
                }

                var manifest = await _manifestStore.ReadAsync(application.Id, activeVersion.Version, cancellationToken).ConfigureAwait(false);
                if (manifest is null)
                {
                    continue;
                }

                await SynchronizeAsync(
                    application.Id,
                    manifest,
                    manifest,
                    activeVersion.Directory,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogWarning(exception, "Could not refresh command shims for application {ApplicationId}", application.Id);
            }
        }
    }

    private async Task BackupShimAsync(
        string path,
        IDictionary<string, byte[]?> backups,
        CancellationToken cancellationToken)
    {
        backups[path] = File.Exists(path)
            ? await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false)
            : null;
    }

    private async Task<HashSet<string>> FindOwnedShimNamesAsync(string applicationId, CancellationToken cancellationToken)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(_storagePaths.CommandShimDirectory))
        {
            return names;
        }

        var marker = $"set \"WINPACK_APP_ID={applicationId}\"";
        foreach (var path in Directory.EnumerateFiles(_storagePaths.CommandShimDirectory, $"*{PackageFormat.CommandShimExtension}"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var content = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            if (content.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                names.Add(Path.GetFileNameWithoutExtension(path));
            }
        }

        return names;
    }

    private string BuildShim(
        string applicationId,
        string installDirectory,
        PackageManifest manifest,
        PackageCommand command)
    {
        var builder = new StringBuilder();
        builder.AppendLine("@echo off");
        builder.AppendLine("setlocal EnableExtensions DisableDelayedExpansion");
        builder
            .Append("set \"PATH=")
            .Append(EscapeBatchSetValue(installDirectory))
            .AppendLine(";%PATH%\"");

        foreach (var environmentVariable in _sandboxEnvironment.Build(
                     applicationId,
                     installDirectory,
                     manifest,
                     preserveUserProfile: manifest.Kind == PackageKind.Cli))
        {
            if (string.Equals(environmentVariable.Key, "PATH", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            builder
                .Append("set \"")
                .Append(environmentVariable.Key)
                .Append('=')
                .Append(EscapeBatchSetValue(environmentVariable.Value))
                .AppendLine("\"");
        }

        var targetPath = ManagedPaths.ResolveWithin(installDirectory, command.Target);
        var extension = Path.GetExtension(command.Target);
        if (string.Equals(extension, ".cmd", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(extension, ".bat", StringComparison.OrdinalIgnoreCase))
        {
            builder.Append("call ");
        }

        builder
            .Append('"')
            .Append(EscapeBatchCommandPath(targetPath))
            .AppendLine("\" %*");
        builder.AppendLine("exit /b %ERRORLEVEL%");
        return builder.ToString();
    }

    private static string BuildLauncherShim(string applicationId)
    {
        var builder = new StringBuilder();
        builder.AppendLine("@echo off");
        builder.AppendLine("setlocal");
        builder.Append("\"%~dp0winpack.exe\" launch \"").Append(applicationId).AppendLine("\"");
        builder.AppendLine("exit /b %ERRORLEVEL%");
        return builder.ToString();
    }

    private static string EscapeBatchSetValue(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            switch (character)
            {
                case '%':
                    builder.Append("%%");
                    break;
                case '^':
                case '&':
                case '|':
                case '<':
                case '>':
                case '(':
                case ')':
                    builder.Append('^').Append(character);
                    break;
                default:
                    builder.Append(character);
                    break;
            }
        }

        return builder.ToString();
    }

    private static string EscapeBatchCommandPath(string value) => value.Replace("%", "%%", StringComparison.Ordinal);

    private static void WriteShim(string path, string content)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporaryPath, content, Utf8WithoutBom);
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                try
                {
                    File.Delete(temporaryPath);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }

    private static void DeleteShim(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private void RemoveBinFromPathIfUnused()
    {
        if (!Directory.Exists(_storagePaths.CommandShimDirectory))
        {
            return;
        }

        if (Directory.EnumerateFiles(_storagePaths.CommandShimDirectory, $"*{PackageFormat.CommandShimExtension}").Any())
        {
            return;
        }

        if (File.Exists(Path.Combine(_storagePaths.CommandShimDirectory, "winpack.exe")))
        {
            return;
        }

        if (_userPathManager.RemoveDirectory(_storagePaths.CommandShimDirectory))
        {
            _logger.LogInformation("Removed {CommandShimDirectory} from the user PATH", _storagePaths.CommandShimDirectory);
        }

        try
        {
            if (!Directory.EnumerateFileSystemEntries(_storagePaths.CommandShimDirectory).Any())
            {
                Directory.Delete(_storagePaths.CommandShimDirectory);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void RestoreShims(IReadOnlyDictionary<string, byte[]?> backups)
    {
        foreach (var (path, content) in backups)
        {
            try
            {
                if (content is null)
                {
                    DeleteShim(path);
                }
                else
                {
                    var directory = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(directory))
                    {
                        Directory.CreateDirectory(directory);
                    }

                    File.WriteAllBytes(path, content);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or WinPackPathException)
            {
                _logger.LogWarning(exception, "Could not restore command shim {ShimPath}", path);
            }
        }
    }
}
