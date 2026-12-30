using Microsoft.Extensions.Logging;
using WinPack.Core.Abstractions;
using WinPack.Core.Interfaces;
using WinPack.Core.Models;

namespace WinPack.Infrastructure.Services;

public sealed class StorageUsageService : IStorageUsageService
{
    private static readonly EnumerationOptions RecursiveFileEnumeration = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        ReturnSpecialDirectories = false,
    };

    private readonly IWinPackStoragePaths _storagePaths;
    private readonly ILogger<StorageUsageService> _logger;

    public StorageUsageService(IWinPackStoragePaths storagePaths, ILogger<StorageUsageService> logger)
    {
        _storagePaths = storagePaths;
        _logger = logger;
    }

    public Task<StorageReport> GetStorageReportAsync(CancellationToken cancellationToken = default)
    {
        var applicationsDirectory = _storagePaths.ApplicationsDirectory;
        var dataDirectory = _storagePaths.DataDirectory;
        var cacheDirectory = _storagePaths.CacheDirectory;

        return Task.Run(() => Scan(applicationsDirectory, dataDirectory, cacheDirectory, cancellationToken), cancellationToken);
    }

    private StorageReport Scan(
        string applicationsDirectory,
        string dataDirectory,
        string cacheDirectory,
        CancellationToken cancellationToken)
    {
        var applicationIds = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        CollectChildDirectoryNames(applicationsDirectory, applicationIds);
        CollectChildDirectoryNames(dataDirectory, applicationIds);
        CollectChildDirectoryNames(cacheDirectory, applicationIds);

        var perApplication = new List<ApplicationStorageUsage>(applicationIds.Count);
        foreach (var applicationId in applicationIds)
        {
            cancellationToken.ThrowIfCancellationRequested();

            perApplication.Add(new ApplicationStorageUsage(
                applicationId,
                MeasureDirectory(Path.Combine(applicationsDirectory, applicationId), cancellationToken),
                MeasureDirectory(Path.Combine(dataDirectory, applicationId), cancellationToken),
                MeasureDirectory(Path.Combine(cacheDirectory, applicationId), cancellationToken)));
        }

        perApplication.Sort(static (left, right) =>
        {
            var bySize = right.TotalBytes.CompareTo(left.TotalBytes);
            return bySize != 0 ? bySize : StringComparer.OrdinalIgnoreCase.Compare(left.ApplicationId, right.ApplicationId);
        });

        var report = new StorageReport(
            MeasureDirectory(applicationsDirectory, cancellationToken),
            MeasureDirectory(dataDirectory, cancellationToken),
            MeasureDirectory(cacheDirectory, cancellationToken),
            perApplication);

        _logger.LogDebug(
            "Measured WinPack storage: {TotalBytes} bytes total ({ApplicationsBytes} applications, {UserDataBytes} user data, {CacheBytes} cache)",
            report.TotalBytes,
            report.ApplicationsBytes,
            report.UserDataBytes,
            report.CacheBytes);

        return report;
    }

    private void CollectChildDirectoryNames(string directory, ISet<string> names)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        try
        {
            foreach (var child in Directory.EnumerateDirectories(directory))
            {
                names.Add(Path.GetFileName(child));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "Could not enumerate subdirectories of {Directory}", directory);
        }
    }

    private long MeasureDirectory(string directory, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(directory))
        {
            return 0;
        }

        try
        {
            if (new DirectoryInfo(directory).Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return 0;
            }

            long totalBytes = 0;
            foreach (var filePath in Directory.EnumerateFiles(directory, "*", RecursiveFileEnumeration))
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    totalBytes += new FileInfo(filePath).Length;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    _logger.LogDebug(exception, "Skipped file {FilePath} while measuring storage", filePath);
                }
            }

            return totalBytes;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "Could not measure directory {Directory}", directory);
            return 0;
        }
    }
}
