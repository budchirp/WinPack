using WinPack.Core.Exceptions;

namespace WinPack.Infrastructure.FileSystem;

internal static class ManagedPaths
{
    public static string ResolveWithin(string directory, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
        {
            throw new WinPackPathException($"The path '{relativePath}' must be relative to '{directory}'.");
        }

        var normalizedPath = relativePath
            .Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar);
        var combinedPath = Path.Combine(Path.GetFullPath(directory), normalizedPath);
        return EnsureWithin(directory, combinedPath);
    }

    public static string EnsureWithin(string directory, string path)
    {
        var directoryPrefix = GetDirectoryPrefix(directory);
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new WinPackPathException($"The path '{path}' is not valid.", exception);
        }

        if (!fullPath.StartsWith(directoryPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new WinPackPathException($"The path '{path}' resolves outside '{directory}'.");
        }

        return fullPath;
    }

    private static string GetDirectoryPrefix(string directory)
    {
        var fullDirectory = Path.GetFullPath(directory);
        return Path.EndsInDirectorySeparator(fullDirectory)
            ? fullDirectory
            : fullDirectory + Path.DirectorySeparatorChar;
    }
}
