using WinPack.Core.Models;

namespace WinPack.Infrastructure.Installation;

internal sealed record PackagePayloadEntry(string EntryName, string RelativePath);

internal sealed record PackageLayout(PackageManifest Manifest, IReadOnlyList<PackagePayloadEntry> Files);
