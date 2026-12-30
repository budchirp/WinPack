using WinPack.Core.Enums;

namespace WinPack.Core.Models;

public sealed record Application
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public string? Description { get; init; }

    public string? Publisher { get; init; }

    public required string CurrentVersion { get; init; }

    public required string InstallDirectory { get; init; }

    public required string ExecutablePath { get; init; }

    public DateTimeOffset InstalledAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public InstallationType InstallationType { get; init; }

    public ApplicationStatus Status { get; init; }
}
