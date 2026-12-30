using WinPack.Core.Enums;
using WinPack.Core.Models;

namespace WinPack.App.ViewModels;

public sealed record ApplicationListItem
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required string Publisher { get; init; }

    public required string Description { get; init; }

    public bool HasDescription => Description.Length > 0;

    public string CommandsDisplay { get; init; } = string.Empty;

    public bool HasCommands => CommandsDisplay.Length > 0;

    public IReadOnlyList<ApplicationVersionItem> Versions { get; init; } = [];

    public bool HasVersions => Versions.Count > 1;

    public required string Version { get; init; }

    public required string Initials { get; init; }

    public required string SizeDisplay { get; init; }

    public required string InstalledDisplay { get; init; }

    public required string UpdatedDisplay { get; init; }

    public long SizeBytes { get; init; }

    public DateTimeOffset InstalledAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public ApplicationStatus Status { get; init; }

    public static ApplicationListItem Create(
        Application application,
        long sizeBytes,
        IReadOnlyList<ApplicationVersionItem>? versions = null,
        PackageManifest? manifest = null) => new()
    {
        Id = application.Id,
        Name = application.Name,
        Publisher = string.IsNullOrWhiteSpace(application.Publisher) ? "Unknown publisher" : application.Publisher,
        Description = application.Description ?? string.Empty,
        CommandsDisplay = manifest is null || manifest.Commands.Count == 0
            ? string.Empty
            : string.Join(", ", manifest.Commands.Select(command => command.Name)),
        Version = application.CurrentVersion,
        Versions = versions ?? [],
        Initials = DisplayFormat.GetInitials(application.Name),
        SizeDisplay = DisplayFormat.FormatBytes(sizeBytes),
        InstalledDisplay = DisplayFormat.FormatDate(application.InstalledAt),
        UpdatedDisplay = DisplayFormat.FormatDate(application.UpdatedAt),
        SizeBytes = sizeBytes,
        InstalledAt = application.InstalledAt,
        UpdatedAt = application.UpdatedAt,
        Status = application.Status,
    };
}
