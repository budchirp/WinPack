using Microsoft.Extensions.Logging;
using WinPack.Core.Abstractions;
using WinPack.Core.Exceptions;

namespace WinPack.Infrastructure.FileSystem;

public sealed class WinPackDirectoryInitializer
{
    private readonly IWinPackPaths _paths;
    private readonly ILogger<WinPackDirectoryInitializer> _logger;

    public WinPackDirectoryInitializer(IWinPackPaths paths, ILogger<WinPackDirectoryInitializer> logger)
    {
        _paths = paths;
        _logger = logger;
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string[] directories =
        [
            _paths.RootDirectory,
            _paths.AppsDirectory,
            _paths.DataDirectory,
            _paths.CacheDirectory,
            _paths.MetadataDirectory,
            _paths.StagingDirectory,
            _paths.BinDirectory,
            _paths.LogsDirectory,
            _paths.DatabaseDirectory,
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
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                throw new WinPackInitializationException($"The WinPack directory '{directory}' could not be created.", ex);
            }
        }

        _logger.LogInformation(
            "WinPack directory structure is ready at {RootDirectory} ({CreatedCount} directories created)",
            _paths.RootDirectory,
            createdCount);

        return Task.CompletedTask;
    }
}
