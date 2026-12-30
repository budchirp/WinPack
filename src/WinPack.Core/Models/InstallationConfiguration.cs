using WinPack.Core.Enums;

namespace WinPack.Core.Models;

public sealed record InstallationConfiguration
{
    public InstallationType Type { get; init; } = InstallationType.Archive;

    public string? LaunchArguments { get; init; }

    public string? ShortcutName { get; init; }
}
