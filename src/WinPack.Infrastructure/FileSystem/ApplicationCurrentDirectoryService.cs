using Microsoft.Extensions.Logging;
using WinPack.Core.Abstractions;
using WinPack.Core.Exceptions;

namespace WinPack.Infrastructure.FileSystem;

public sealed class ApplicationCurrentDirectoryService
{
    private readonly IWinPackStoragePaths _storagePaths;
    private readonly ILogger<ApplicationCurrentDirectoryService> _logger;

    public ApplicationCurrentDirectoryService(
        IWinPackStoragePaths storagePaths,
        ILogger<ApplicationCurrentDirectoryService> logger)
    {
        _storagePaths = storagePaths;
        _logger = logger;
    }

    public async Task SynchronizeAsync(string applicationId, string versionDirectory, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(versionDirectory);
        cancellationToken.ThrowIfCancellationRequested();

        var currentDirectory = _storagePaths.GetApplicationCurrentDirectory(applicationId);
        var targetDirectory = Path.GetFullPath(versionDirectory);
        if (!Directory.Exists(targetDirectory))
        {
            throw new WinPackException($"The version directory '{targetDirectory}' for application '{applicationId}' does not exist.");
        }

        await DirectoryLink.SynchronizeAsync(
            currentDirectory,
            targetDirectory,
            $"The current folder link for application '{applicationId}'",
            cancellationToken).ConfigureAwait(false);

        _logger.LogInformation(
            "Linked current folder of application {ApplicationId} to version directory {VersionDirectory}",
            applicationId,
            targetDirectory);
    }

    public void Remove(string applicationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);
        DirectoryLink.Remove(_storagePaths.GetApplicationCurrentDirectory(applicationId));
    }
}
