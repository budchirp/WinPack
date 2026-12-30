namespace WinPack.Core.Abstractions;

public interface IWinPackStoragePaths
{
    string RootDirectory { get; }

    string ApplicationsDirectory { get; }

    string DataDirectory { get; }

    string CacheDirectory { get; }

    string MetadataDirectory { get; }

    string StagingDirectory { get; }

    string CommandShimDirectory { get; }

    string LogsDirectory { get; }

    string DatabaseDirectory { get; }

    string DatabasePath { get; }

    string GetApplicationDirectory(string applicationId);

    string GetApplicationVersionsDirectory(string applicationId);

    string GetApplicationCurrentDirectory(string applicationId);

    string GetVersionDirectory(string applicationId, string version);

    string GetApplicationDataDirectory(string applicationId);

    string GetApplicationCacheDirectory(string applicationId);

    string GetApplicationTemporaryDirectory(string applicationId);

    string GetCommandShimPath(string commandName);

    string GetApplicationLauncherShimPath(string applicationId);

    string GetApplicationMetadataDirectory(string applicationId);

    string GetApplicationMetadataFilePath(string applicationId, string version);
}
