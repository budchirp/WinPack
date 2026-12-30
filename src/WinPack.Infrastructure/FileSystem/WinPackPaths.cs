using System.Text.RegularExpressions;
using WinPack.Core.Abstractions;
using WinPack.Core.Exceptions;
using WinPack.Core.Validation;

namespace WinPack.Infrastructure.FileSystem;

public sealed partial class WinPackPaths : IWinPackPaths
{
    public const string DefaultRootName = "WinPack";

    private readonly string _rootWithSeparator;

    public WinPackPaths(string rootDirectory)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory))
        {
            throw new WinPackPathException("The WinPack storage root must not be empty.");
        }

        if (!Path.IsPathFullyQualified(rootDirectory))
        {
            throw new WinPackPathException($"The WinPack storage root '{rootDirectory}' must be an absolute path.");
        }

        RootDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootDirectory));
        _rootWithSeparator = RootDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? RootDirectory
            : RootDirectory + Path.DirectorySeparatorChar;

        AppsDirectory = Path.Combine(RootDirectory, "apps");
        DataDirectory = Path.Combine(RootDirectory, "data");
        CacheDirectory = Path.Combine(RootDirectory, "cache");
        MetadataDirectory = Path.Combine(RootDirectory, "metadata");
        StagingDirectory = Path.Combine(RootDirectory, "staging");
        BinDirectory = Path.Combine(RootDirectory, "bin");
        LogsDirectory = Path.Combine(RootDirectory, "logs");
        DatabaseDirectory = Path.Combine(RootDirectory, "database");
        DatabasePath = Path.Combine(DatabaseDirectory, "winpack.db");
    }

    public string RootDirectory { get; }

    public string AppsDirectory { get; }

    public string DataDirectory { get; }

    public string CacheDirectory { get; }

    public string MetadataDirectory { get; }

    public string StagingDirectory { get; }

    public string BinDirectory { get; }

    public string LogsDirectory { get; }

    public string DatabaseDirectory { get; }

    public string DatabasePath { get; }

    public static string GetDefaultRootDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        }

        if (string.IsNullOrWhiteSpace(localAppData) || !Path.IsPathFullyQualified(localAppData))
        {
            throw new WinPackPathException("The local application data directory could not be determined.");
        }

        return Path.Combine(localAppData, DefaultRootName);
    }

    public string GetApplicationDirectory(string applicationId)
    {
        EnsureValidApplicationId(applicationId);
        return EnsureInsideRoot(Path.Combine(AppsDirectory, applicationId));
    }

    public string GetApplicationVersionsDirectory(string applicationId)
    {
        return Path.Combine(GetApplicationDirectory(applicationId), "versions");
    }

    public string GetVersionDirectory(string applicationId, string version)
    {
        EnsureValidVersion(version);
        return EnsureInsideRoot(Path.Combine(GetApplicationVersionsDirectory(applicationId), version));
    }

    public string GetApplicationDataDirectory(string applicationId)
    {
        EnsureValidApplicationId(applicationId);
        return EnsureInsideRoot(Path.Combine(DataDirectory, applicationId));
    }

    public string GetApplicationCacheDirectory(string applicationId)
    {
        EnsureValidApplicationId(applicationId);
        return EnsureInsideRoot(Path.Combine(CacheDirectory, applicationId));
    }

    public string GetApplicationTempDirectory(string applicationId) =>
        Path.Combine(GetApplicationCacheDirectory(applicationId), "temp");

    public string GetCommandShimPath(string commandName)
    {
        if (!CommandNameValidator.IsValid(commandName))
        {
            throw new WinPackPathException($"'{commandName}' is not a valid command name.");
        }

        return EnsureInsideRoot(Path.Combine(BinDirectory, $"{commandName}.cmd"));
    }

    public string GetApplicationMetadataDirectory(string applicationId)
    {
        EnsureValidApplicationId(applicationId);
        return EnsureInsideRoot(Path.Combine(MetadataDirectory, applicationId));
    }

    public string GetApplicationMetadataFilePath(string applicationId, string version)
    {
        EnsureValidVersion(version);
        return Path.Combine(GetApplicationMetadataDirectory(applicationId), $"{version}.json");
    }

    private static void EnsureValidApplicationId(string applicationId)
    {
        if (!ApplicationIdValidator.IsValid(applicationId))
        {
            throw new WinPackPathException($"'{applicationId}' is not a valid application identifier.");
        }
    }

    private static void EnsureValidVersion(string version)
    {
        if (string.IsNullOrEmpty(version) || version.Length > 64 || !VersionPattern().IsMatch(version) || version.Contains("..", StringComparison.Ordinal))
        {
            throw new WinPackPathException($"'{version}' is not a valid version directory name.");
        }
    }

    private string EnsureInsideRoot(string candidate)
    {
        var fullPath = Path.GetFullPath(candidate);

        if (!fullPath.StartsWith(_rootWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new WinPackPathException($"The path '{candidate}' resolves outside the WinPack storage root.");
        }

        return fullPath;
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._+-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();
}
