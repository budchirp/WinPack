namespace WinPack.Core.Models;

public sealed record PackageCommand
{
    public required string Name { get; init; }

    public required string Target { get; init; }
}
