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
        Core.Models.ApplicationStorageUsage usage,
        string name,
        long totalManagedBytes)
    {
        var sharePercent = totalManagedBytes > 0
            ? Math.Round(usage.TotalBytes * 100d / totalManagedBytes, 1)
            : 0d;

        return new StorageApplicationItem
        {
            ApplicationId = usage.ApplicationId,
            Name = name,
            Initials = DisplayFormat.GetInitials(name),
            TotalDisplay = DisplayFormat.FormatBytes(usage.TotalBytes),
            BreakdownDisplay = $"Binaries {DisplayFormat.FormatBytes(usage.ApplicationsBytes)}  ·  Data {DisplayFormat.FormatBytes(usage.UserDataBytes)}  ·  Cache {DisplayFormat.FormatBytes(usage.CacheBytes)}",
            ShareDisplay = string.Create(System.Globalization.CultureInfo.CurrentCulture, $"{sharePercent:0.#}%"),
            SharePercent = sharePercent,
        };
    }
}
