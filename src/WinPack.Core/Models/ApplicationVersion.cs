namespace WinPack.Core.Models;

public sealed record ApplicationVersion
{
    public required string ApplicationId { get; init; }

    public required string Version { get; init; }

    public required string Directory { get; init; }

    public DateTimeOffset InstalledAt { get; init; }

    public bool IsActive { get; init; }
}
