namespace WinPack.Core.Models;

public sealed record InstallationRecord
{
    public required string ApplicationId { get; init; }

    public IReadOnlyList<string> InstalledFiles { get; init; } = [];
}
