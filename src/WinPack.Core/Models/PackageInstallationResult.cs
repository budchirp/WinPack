namespace WinPack.Core.Models;

public sealed record PackageInstallationResult
{
    public required PackageManifest Manifest { get; init; }

    public required Application Application { get; init; }

    public bool IsUpdate { get; init; }
}
