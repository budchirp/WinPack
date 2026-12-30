using System.Text.Json.Serialization;
using WinPack.Core.Enums;

namespace WinPack.Core.Models;

public sealed record PackageManifest
{
    public int FormatVersion { get; init; } = Packages.PackageFormat.Version;

    public required string Id { get; init; }

    public required string Name { get; init; }

    public required string Version { get; init; }

    public string? Description { get; init; }

    public string? Publisher { get; init; }

    public required string Architecture { get; init; }

    public PackageKind Kind { get; init; } = PackageKind.Gui;

    public required string Executable { get; init; }

    public string? LaunchArguments { get; init; }

    public IReadOnlyList<PackageCommand> Commands { get; init; } = [];

    [JsonPropertyName("environment")]
    public IReadOnlyDictionary<string, string> EnvironmentVariables { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}
