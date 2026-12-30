using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WinPack.Core.Enums;
using WinPack.Core.Exceptions;
using WinPack.Core.Interfaces;
using WinPack.Core.Models;

namespace WinPack.App.ViewModels;

public sealed partial class InstalledApplicationsViewModel : ObservableObject
{
    private readonly IInstalledApplicationQueryService _installedApplicationQueryService;
    private readonly IPackageInstallationService _packageInstallationService;
    private readonly IApplicationLifecycleService _lifecycleService;
    private readonly ILogger<InstalledApplicationsViewModel> _logger;

    private List<ApplicationListItem> _allApplications = [];

    public InstalledApplicationsViewModel(
        IInstalledApplicationQueryService installedApplicationQueryService,
        IPackageInstallationService packageInstallationService,
        IApplicationLifecycleService lifecycleService,
        ILogger<InstalledApplicationsViewModel> logger)
    {
        _installedApplicationQueryService = installedApplicationQueryService;
        _packageInstallationService = packageInstallationService;
        _lifecycleService = lifecycleService;
        _logger = logger;
    }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string BusyMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasStatus { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ShowEmptyLibrary { get; set; }

    [ObservableProperty]
    public partial bool ShowNoMatches { get; set; }

    [ObservableProperty]
    public partial bool ShowList { get; set; }

    [ObservableProperty]
    public partial string CountDisplay { get; set; } = string.Empty;

    public bool CanInteract => !IsBusy;

    public ObservableCollection<ApplicationListItem> Applications { get; } = [];

    partial void OnIsLoadingChanged(bool value) => UpdateViewState();

    partial void OnHasErrorChanged(bool value) => UpdateViewState();

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanInteract));

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        IsLoading = true;
        HasError = false;
        ErrorMessage = string.Empty;

        try
        {
            var snapshots = await _installedApplicationQueryService.GetInstalledApplicationsAsync(cancellationToken);
            var applicationItems = new List<ApplicationListItem>(snapshots.Count);
            foreach (var snapshot in snapshots)
            {
                if (snapshot.ManifestReadError is not null)
                {
                    _logger.LogWarning(
                        snapshot.ManifestReadError,
                        "Could not read metadata for application {ApplicationId}",
                        snapshot.Application.Id);
                }

                var versionItems = snapshot.Versions
                    .OrderByDescending(version => version.IsActive)
                    .ThenByDescending(version => version.InstalledAt)
                    .Select(version => new ApplicationVersionItem(version.Version, version.IsActive))
                    .ToList();

                applicationItems.Add(ApplicationListItem.Create(
                    snapshot.Application,
                    snapshot.TotalBytes,
                    versionItems,
                    snapshot.Manifest));
            }

            _allApplications = applicationItems;
            ApplyFilter();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Loading the installed applications failed");
            HasError = true;
            ErrorMessage = $"WinPack could not load the installed applications. {exception.Message}";
        }
        finally
        {
            IsLoading = false;
            UpdateViewState();
        }
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    public async Task InstallPackageAsync(string packagePath)
    {
        if (IsBusy)
        {
            return;
        }

        BeginOperation("Validating package…");
        try
        {
            var progress = new Progress<PackageInstallationProgress>(ReportInstallProgress);
            var installationResult = await _packageInstallationService.InstallAsync(packagePath, progress);

            StatusMessage = BuildInstallStatus(installationResult);
            HasStatus = true;
            await ReloadAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            HandleOperationError(exception, "WinPack could not install the package.");
        }
        finally
        {
            EndOperation();
        }
    }

    public async Task LaunchAsync(ApplicationListItem applicationItem)
    {
        if (IsBusy)
        {
            return;
        }

        ClearMessages();
        try
        {
            await _lifecycleService.LaunchAsync(applicationItem.Id);
        }
        catch (Exception exception)
        {
            HandleOperationError(exception, "WinPack could not start the application.");
        }
    }

    public async Task UninstallAsync(ApplicationListItem applicationItem, bool deleteUserData)
    {
        if (IsBusy)
        {
            return;
        }

        BeginOperation($"Uninstalling {applicationItem.Name}…");
        try
        {
            await _lifecycleService.UninstallAsync(applicationItem.Id, deleteUserData);
            StatusMessage = deleteUserData
                ? $"Uninstalled {applicationItem.Name} and deleted its data."
                : $"Uninstalled {applicationItem.Name}. Data kept.";
            HasStatus = true;
            await ReloadAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            HandleOperationError(exception, "WinPack could not uninstall the application.");
        }
        finally
        {
            EndOperation();
        }
    }

    public async Task ActivateVersionAsync(ApplicationListItem applicationItem, string version)
    {
        if (IsBusy)
        {
            return;
        }

        BeginOperation($"Switching {applicationItem.Name} to version {version}…");
        try
        {
            await _lifecycleService.ActivateVersionAsync(applicationItem.Id, version);
            StatusMessage = $"Activated {applicationItem.Name} version {version}.";
            HasStatus = true;
            await ReloadAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            HandleOperationError(exception, "WinPack could not switch versions.");
        }
        finally
        {
            EndOperation();
        }
    }

    public void ShowError(string message)
    {
        HasStatus = false;
        StatusMessage = string.Empty;
        HasError = true;
        ErrorMessage = message;
    }

    private Task ReloadAsync() => LoadAsync(CancellationToken.None);

    private void ReportInstallProgress(PackageInstallationProgress progress)
    {
        BusyMessage = progress.Stage switch
        {
            PackageInstallationStage.Validating => "Validating package…",
            PackageInstallationStage.Extracting when progress.TotalEntries > 0 =>
                $"Extracting files ({progress.CompletedEntries} of {progress.TotalEntries})…",
            PackageInstallationStage.Extracting => "Extracting files…",
            PackageInstallationStage.RunningSetup => "Running setup…",
            PackageInstallationStage.Registering => "Registering application…",
            _ => BusyMessage,
        };
    }

    private static string BuildInstallStatus(PackageInstallationResult installationResult)
    {
        var action = installationResult.IsUpdate
            ? $"Updated {installationResult.Manifest.Name} to version {installationResult.Manifest.Version}."
            : $"Installed {installationResult.Manifest.Name} version {installationResult.Manifest.Version}.";

        if (installationResult.Manifest.Commands.Count == 0)
        {
            return action;
        }

        var commands = string.Join(", ", installationResult.Manifest.Commands.Select(command => command.Name));
        return $"{action} Run {commands} in a new terminal.";
    }

    private void BeginOperation(string message)
    {
        ClearMessages();
        IsBusy = true;
        BusyMessage = message;
    }

    private void EndOperation()
    {
        IsBusy = false;
        BusyMessage = string.Empty;
    }

    private void ClearMessages()
    {
        HasError = false;
        ErrorMessage = string.Empty;
        HasStatus = false;
        StatusMessage = string.Empty;
    }

    private void HandleOperationError(Exception exception, string fallbackMessage)
    {
        if (exception is WinPackException)
        {
            _logger.LogWarning(exception, "Application operation failed: {Operation}", fallbackMessage);
            ErrorMessage = exception.Message;
        }
        else
        {
            _logger.LogError(exception, "Application operation failed: {Operation}", fallbackMessage);
            ErrorMessage = $"{fallbackMessage} {exception.Message}";
        }

        HasError = true;
    }

    private void ApplyFilter()
    {
        var query = SearchText.Trim();
        var matches = query.Length == 0
            ? _allApplications
            : _allApplications
                .Where(applicationItem =>
                    applicationItem.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                    applicationItem.Publisher.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                    applicationItem.Id.Contains(query, StringComparison.OrdinalIgnoreCase))
                .ToList();

        Applications.Clear();
        foreach (var applicationItem in matches)
        {
            Applications.Add(applicationItem);
        }

        UpdateViewState();
    }

    private void UpdateViewState()
    {
        var hasLibrary = _allApplications.Count > 0;
        var ready = !IsLoading;

        ShowEmptyLibrary = ready && !HasError && !hasLibrary;
        ShowNoMatches = ready && !HasError && hasLibrary && Applications.Count == 0;
        ShowList = ready && Applications.Count > 0;
        CountDisplay = _allApplications.Count switch
        {
            0 => string.Empty,
            1 => "1 application",
            var count => $"{count} applications",
        };
    }
}
