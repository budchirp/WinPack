using System.Globalization;

namespace WinPack.App.ViewModels;

public sealed record StorageApplicationItem
{
    public required string ApplicationId { get; init; }

    public required string Name { get; init; }

    public required string Initials { get; init; }

    public required string TotalDisplay { get; init; }

    public required string BreakdownDisplay { get; init; }

    public required string ShareDisplay { get; init; }

    public double SharePercent { get; init; }

    public static StorageApplicationItem Create(
        Core.Models.ApplicationStorageUsage storageUsage,
        string applicationName,
        long totalManagedBytes)
    {
        var sharePercent = totalManagedBytes > 0
            ? Math.Round(storageUsage.TotalBytes * 100d / totalManagedBytes, 1)
            : 0d;

        return new StorageApplicationItem
        {
            ApplicationId = storageUsage.ApplicationId,
            Name = applicationName,
            Initials = DisplayFormat.GetInitials(applicationName),
            TotalDisplay = DisplayFormat.FormatBytes(storageUsage.TotalBytes),
            BreakdownDisplay = $"Binaries {DisplayFormat.FormatBytes(storageUsage.ApplicationsBytes)}  ·  Data {DisplayFormat.FormatBytes(storageUsage.UserDataBytes)}  ·  Cache {DisplayFormat.FormatBytes(storageUsage.CacheBytes)}",
            ShareDisplay = string.Create(CultureInfo.CurrentCulture, $"{sharePercent:0.#}%"),
            SharePercent = sharePercent,
        };
    }
}
