namespace WinPack.Core.Models;

public sealed record InstalledApplicationSnapshot(
    Application Application,
    IReadOnlyList<ApplicationVersion> Versions,
    PackageManifest? Manifest,
    long TotalBytes,
    Exception? ManifestReadError = null);
