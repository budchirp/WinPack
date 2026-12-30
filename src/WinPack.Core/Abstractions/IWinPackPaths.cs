namespace WinPack.Core.Abstractions;

public interface IWinPackPaths
{
    string RootDirectory { get; }

    string AppsDirectory { get; }

    string DataDirectory { get; }

    string CacheDirectory { get; }

    string MetadataDirectory { get; }

    string StagingDirectory { get; }

    string BinDirectory { get; }

    string LogsDirectory { get; }

    string DatabaseDirectory { get; }

    string DatabasePath { get; }

    string GetApplicationDirectory(string applicationId);

    string GetApplicationVersionsDirectory(string applicationId);

    string GetVersionDirectory(string applicationId, string version);

    string GetApplicationDataDirectory(string applicationId);

    string GetApplicationCacheDirectory(string applicationId);

    string GetApplicationTempDirectory(string applicationId);

    string GetCommandShimPath(string commandName);

    string GetApplicationMetadataDirectory(string applicationId);

    string GetApplicationMetadataFilePath(string applicationId, string version);
}
