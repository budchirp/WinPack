namespace WinPack.Core.Models;

public sealed record ApplicationManifest
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required string Version { get; init; }

    public string? Description { get; init; }

    public string? Publisher { get; init; }

    public required string Architecture { get; init; }

    public required string DownloadUrl { get; init; }

    public string? Checksum { get; init; }

    public required string Executable { get; init; }

    public string? DataDirectory { get; init; }

    public required InstallationConfiguration InstallationConfiguration { get; init; }
}
