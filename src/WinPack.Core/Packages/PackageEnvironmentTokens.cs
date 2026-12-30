namespace WinPack.Core.Packages;

public static class PackageEnvironmentTokens
{
    public const string AppDirectory = "${APP_DIR}";

    public const string AppData = "${APP_DATA}";

    public const string AppCache = "${APP_CACHE}";

    public static IReadOnlyList<string> All { get; } = [AppDirectory, AppData, AppCache];
}
