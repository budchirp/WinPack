namespace WinPack.Core.Models;

public sealed record CreatedShortcut(string Name, string Path, string TargetPath);

public sealed record TrackedRegistryChange(string Hive, string KeyPath, string? ValueName, string? PreviousValue);

public sealed record InstallationRecord
{
    public required string ApplicationId { get; init; }

    public IReadOnlyList<string> InstalledFiles { get; init; } = [];

    public IReadOnlyList<string> CreatedDirectories { get; init; } = [];

    public IReadOnlyList<CreatedShortcut> CreatedShortcuts { get; init; } = [];

    public IReadOnlyList<TrackedRegistryChange> TrackedRegistryChanges { get; init; } = [];
}
