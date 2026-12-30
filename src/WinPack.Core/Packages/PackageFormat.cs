namespace WinPack.Core.Packages;

public static class PackageFormat
{
    public const int Version = 1;

    public const string FileExtension = ".winpack";

    public const string ManifestEntryName = "winpack.json";

    public const string PayloadDirectoryName = "payload";

    public const string SetupExecutableName = "setup.exe";

    public const string CommandShimExtension = ".cmd";

    public const int MaxManifestBytes = 256 * 1024;

    public const int MaxPayloadEntries = 100_000;

    public const long MaxPayloadBytes = 8L * 1024 * 1024 * 1024;
}
