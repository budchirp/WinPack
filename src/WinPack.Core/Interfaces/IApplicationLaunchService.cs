namespace WinPack.Core.Interfaces;

public interface IApplicationLaunchService
{
    Task LaunchAsync(string applicationId, CancellationToken cancellationToken = default);
}
