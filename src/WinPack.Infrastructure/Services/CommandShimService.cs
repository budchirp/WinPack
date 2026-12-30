using System.Runtime.Versioning;
using System.Text;
using Microsoft.Extensions.Logging;
using WinPack.Core.Abstractions;
using WinPack.Core.Exceptions;
using WinPack.Core.Interfaces;
using WinPack.Core.Models;
using WinPack.Core.Packages;
using WinPack.Infrastructure.FileSystem;
using WinPack.Infrastructure.Installation;

namespace WinPack.Infrastructure.Services;

[SupportedOSPlatform("windows")]
public sealed class CommandShimService : ICommandShimService
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IWinPackPaths _paths;
    private readonly IApplicationRepository _applicationRepository;
    private readonly IApplicationVersionRepository _versionRepository;
    private readonly InstalledManifestStore _manifestStore;
    private readonly SandboxEnvironmentService _sandboxEnvironment;
    private readonly UserPathManager _userPathManager;
    private readonly ILogger<CommandShimService> _logger;

    public CommandShimService(
        IWinPackPaths paths,
        IApplicationRepository applicationRepository,
        IApplicationVersionRepository versionRepository,
        InstalledManifestStore manifestStore,
        SandboxEnvironmentService sandboxEnvironment,
        UserPathManager userPathManager,
        ILogger<CommandShimService> logger)
    {
        _paths = paths;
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

    public async Task SyncAsync(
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

        var backups = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in affectedNames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = _paths.GetCommandShimPath(name);
            backups[name] = File.Exists(path)
                ? await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false)
                : null;
        }

        try
        {
            foreach (var command in previousCommands)
            {
                if (!nextNames.Contains(command.Name))
                {
                    DeleteShim(_paths.GetCommandShimPath(command.Name));
                }
            }

            foreach (var command in nextCommands)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var content = BuildShim(applicationId, installDirectory, manifest, command);
                WriteShim(_paths.GetCommandShimPath(command.Name), content);
            }

            if (nextCommands.Count > 0)
            {
                if (_userPathManager.EnsureDirectory(_paths.BinDirectory))
                {
                    _logger.LogInformation("Added {BinDirectory} to the user PATH", _paths.BinDirectory);
                }
            }
            else if (previousCommands.Count > 0)
            {
                RemoveBinFromPathIfUnused();
            }
        }
        catch (Exception ex)
        {
            RestoreShims(backups);
            if (ex is WinPackException or OperationCanceledException)
            {
                throw;
            }

            _logger.LogError(ex, "Could not update command shims for application {ApplicationId}", applicationId);
            throw new WinPackException($"WinPack could not update the commands for {manifest.Name}. {ex.Message}", ex);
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

        try
        {
            foreach (var name in names)
            {
                cancellationToken.ThrowIfCancellationRequested();
                DeleteShim(_paths.GetCommandShimPath(name));
            }

            if (names.Count > 0)
            {
                RemoveBinFromPathIfUnused();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WinPackException)
        {
            _logger.LogWarning(ex, "Could not remove command shims for application {ApplicationId}", applicationId);
            throw new WinPackException($"WinPack could not remove the commands for '{applicationId}'. {ex.Message}", ex);
        }
    }

    private async Task<HashSet<string>> FindOwnedShimNamesAsync(string applicationId, CancellationToken cancellationToken)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(_paths.BinDirectory))
        {
            return names;
        }

        var marker = $"set \"WINPACK_APP_ID={applicationId}\"";
        foreach (var path in Directory.EnumerateFiles(_paths.BinDirectory, $"*{PackageFormat.CommandShimExtension}"))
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

        foreach (var pair in _sandboxEnvironment.Build(applicationId, installDirectory, manifest))
        {
            if (string.Equals(pair.Key, "PATH", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            builder
                .Append("set \"")
                .Append(pair.Key)
                .Append('=')
                .Append(EscapeBatchSetValue(pair.Value))
                .AppendLine("\"");
        }

        var targetPath = ManagedPaths.Resolve(installDirectory, command.Target);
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

        var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, content, Utf8NoBom);
            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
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
        if (!Directory.Exists(_paths.BinDirectory))
        {
            return;
        }

        if (Directory.EnumerateFiles(_paths.BinDirectory, $"*{PackageFormat.CommandShimExtension}").Any())
        {
            return;
        }

        if (_userPathManager.RemoveDirectory(_paths.BinDirectory))
        {
            _logger.LogInformation("Removed {BinDirectory} from the user PATH", _paths.BinDirectory);
        }

        try
        {
            if (!Directory.EnumerateFileSystemEntries(_paths.BinDirectory).Any())
            {
                Directory.Delete(_paths.BinDirectory);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void RestoreShims(IReadOnlyDictionary<string, byte[]?> backups)
    {
        foreach (var (name, content) in backups)
        {
            try
            {
                var path = _paths.GetCommandShimPath(name);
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
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WinPackPathException)
            {
                _logger.LogWarning(ex, "Could not restore command shim {CommandName}", name);
            }
        }
    }
}
