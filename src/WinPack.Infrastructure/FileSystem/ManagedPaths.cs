namespace WinPack.Infrastructure.FileSystem;

internal static class ManagedPaths
{
    public static string Resolve(string directory, string relativePath) =>
        Path.GetFullPath(Path.Combine(
            directory,
            relativePath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar)));
}
