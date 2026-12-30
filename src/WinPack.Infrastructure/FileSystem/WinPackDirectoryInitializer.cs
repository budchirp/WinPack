using Microsoft.Extensions.Logging;
using WinPack.Core.Abstractions;
using WinPack.Core.Exceptions;

namespace WinPack.Infrastructure.FileSystem;

public sealed class WinPackDirectoryInitializer
{
    private readonly IWinPackStoragePaths _storagePaths;
    private readonly ILogger<WinPackDirectoryInitializer> _logger;

    public WinPackDirectoryInitializer(IWinPackStoragePaths storagePaths, ILogger<WinPackDirectoryInitializer> logger)
    {
        _storagePaths = storagePaths;
        _logger = logger;
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string[] directories =
        [
            _storagePaths.RootDirectory,
            _storagePaths.ApplicationsDirectory,
            _storagePaths.DataDirectory,
            _storagePaths.CacheDirectory,
            _storagePaths.MetadataDirectory,
            _storagePaths.StagingDirectory,
            _storagePaths.CommandShimDirectory,
            _storagePaths.LogsDirectory,
            _storagePaths.DatabaseDirectory,
        ];

        var createdCount = 0;

        foreach (var directory in directories)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (Directory.Exists(directory))
            {
                continue;
            }

            try
            {
                Directory.CreateDirectory(directory);
                createdCount++;
                _logger.LogInformation("Created WinPack directory {Directory}", directory);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                throw new WinPackInitializationException($"The WinPack directory '{directory}' could not be created.", exception);
            }
        }

        _logger.LogInformation(
            "WinPack directory structure is ready at {RootDirectory} ({CreatedCount} directories created)",
            _storagePaths.RootDirectory,
            createdCount);

        return Task.CompletedTask;
    }
}
