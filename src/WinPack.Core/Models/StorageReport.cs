namespace WinPack.Core.Models;

public sealed record ApplicationStorageUsage(string ApplicationId, long ApplicationsBytes, long UserDataBytes, long CacheBytes)
{
    public long TotalBytes => ApplicationsBytes + UserDataBytes + CacheBytes;
}

public sealed record StorageReport(
    long ApplicationsBytes,
    long UserDataBytes,
    long CacheBytes,
    IReadOnlyList<ApplicationStorageUsage> Applications)
{
    public long TotalBytes => ApplicationsBytes + UserDataBytes + CacheBytes;
}
