using WinPack.Core.Enums;

namespace WinPack.Core.Models;

public sealed record PackageInstallationProgress(
    PackageInstallationStage Stage,
    int CompletedEntries = 0,
    int TotalEntries = 0);
