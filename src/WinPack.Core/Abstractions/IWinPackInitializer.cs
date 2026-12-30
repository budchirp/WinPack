namespace WinPack.Core.Abstractions;

public interface IWinPackInitializer
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
}
