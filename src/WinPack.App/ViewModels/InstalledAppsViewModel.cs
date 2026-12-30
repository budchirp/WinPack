using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WinPack.Core.Enums;
using WinPack.Core.Exceptions;
using WinPack.Core.Interfaces;
using WinPack.Core.Models;
using WinPack.Infrastructure.Installation;

namespace WinPack.App.ViewModels;

public sealed partial class InstalledAppsViewModel : ObservableObject
{
    private readonly IApplicationRepository _applicationRepository;
    private readonly IApplicationVersionRepository _versionRepository;
    private readonly IStorageUsageService _storageUsageService;
    private readonly IPackageInstallationService _packageInstallationService;
    private readonly IApplicationLifecycleService _lifecycleService;
    private readonly InstalledManifestStore _manifestStore;
    private readonly ILogger<InstalledAppsViewModel> _logger;

    private List<ApplicationListItem> _allApplications = [];

    public InstalledAppsViewModel(
        IApplicationRepository applicationRepository,
        IApplicationVersionRepository versionRepository,
        IStorageUsageService storageUsageService,
        IPackageInstallationService packageInstallationService,
        IApplicationLifecycleService lifecycleService,
        InstalledManifestStore manifestStore,
        ILogger<InstalledAppsViewModel> logger)
    {
        _applicationRepository = applicationRepository;
        _versionRepository = versionRepository;
        _storageUsageService = storageUsageService;
        _packageInstallationService = packageInstallationService;
        _lifecycleService = lifecycleService;
        _manifestStore = manifestStore;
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

    public ObservableCollection<ApplicationListItem> Items { get; } = [];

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
            var storedApplications = await _applicationRepository.GetAllAsync(cancellationToken);
            var storageReport = await _storageUsageService.GetStorageReportAsync(cancellationToken);
            var sizeById = storageReport.Applications.ToDictionary(
                item => item.ApplicationId,
                item => item.TotalBytes,
                StringComparer.OrdinalIgnoreCase);

            var items = new List<ApplicationListItem>(storedApplications.Count);
            foreach (var application in storedApplications)
            {
                var versions = await _versionRepository.GetByApplicationIdAsync(application.Id, cancellationToken);
                var versionItems = versions
                    .OrderByDescending(version => version.IsActive)
                    .ThenByDescending(version => version.InstalledAt)
                    .Select(version => new ApplicationVersionItem(version.Version, version.IsActive))
                    .ToList();

                var manifest = await TryReadManifestAsync(application, cancellationToken);
                items.Add(ApplicationListItem.Create(application, sizeById.GetValueOrDefault(application.Id), versionItems, manifest));
            }

            _allApplications = items;
            ApplyFilter();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Loading the installed applications failed");
            HasError = true;
            ErrorMessage = $"WinPack could not load the installed applications. {ex.Message}";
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
            var progress = new Progress<PackageInstallationProgress>(OnInstallProgress);
            var result = await _packageInstallationService.InstallAsync(packagePath, progress);

            StatusMessage = BuildInstallStatus(result);
            HasStatus = true;
            await ReloadAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            HandleOperationError(ex, "WinPack could not install the package.");
        }
        finally
        {
            EndOperation();
        }
    }

    public async Task LaunchAsync(ApplicationListItem item)
    {
        if (IsBusy)
        {
            return;
        }

        ClearMessages();
        try
        {
            await _lifecycleService.LaunchAsync(item.Id);
        }
        catch (Exception ex)
        {
            HandleOperationError(ex, "WinPack could not start the application.");
        }
    }

    public async Task UninstallAsync(ApplicationListItem item, bool deleteUserData)
    {
        if (IsBusy)
        {
            return;
        }

        BeginOperation($"Uninstalling {item.Name}…");
        try
        {
            await _lifecycleService.UninstallAsync(item.Id, deleteUserData);
            StatusMessage = deleteUserData
                ? $"Uninstalled {item.Name} and deleted its data."
                : $"Uninstalled {item.Name}. Data kept.";
            HasStatus = true;
            await ReloadAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            HandleOperationError(ex, "WinPack could not uninstall the application.");
        }
        finally
        {
            EndOperation();
        }
    }

    public async Task ActivateVersionAsync(ApplicationListItem item, string version)
    {
        if (IsBusy)
        {
            return;
        }

        BeginOperation($"Switching {item.Name} to version {version}…");
        try
        {
            await _lifecycleService.ActivateVersionAsync(item.Id, version);
            StatusMessage = $"Activated {item.Name} version {version}.";
            HasStatus = true;
            await ReloadAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            HandleOperationError(ex, "WinPack could not switch versions.");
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

    private async Task<PackageManifest?> TryReadManifestAsync(Application application, CancellationToken cancellationToken)
    {
        try
        {
            return await _manifestStore.ReadAsync(application.Id, application.CurrentVersion, cancellationToken);
        }
        catch (WinPackException ex)
        {
            _logger.LogWarning(ex, "Could not read metadata for application {ApplicationId}", application.Id);
            return null;
        }
    }

    private void OnInstallProgress(PackageInstallationProgress progress)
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

    private static string BuildInstallStatus(PackageInstallationResult result)
    {
        var action = result.IsUpdate
            ? $"Updated {result.Manifest.Name} to version {result.Manifest.Version}."
            : $"Installed {result.Manifest.Name} version {result.Manifest.Version}.";

        if (result.Manifest.Commands.Count == 0)
        {
            return action;
        }

        var commands = string.Join(", ", result.Manifest.Commands.Select(command => command.Name));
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

    private void HandleOperationError(Exception ex, string fallbackMessage)
    {
        if (ex is WinPackException)
        {
            _logger.LogWarning(ex, "Application operation failed: {Operation}", fallbackMessage);
            ErrorMessage = ex.Message;
        }
        else
        {
            _logger.LogError(ex, "Application operation failed: {Operation}", fallbackMessage);
            ErrorMessage = $"{fallbackMessage} {ex.Message}";
        }

        HasError = true;
    }

    private void ApplyFilter()
    {
        var query = SearchText.Trim();
        var matches = query.Length == 0
            ? _allApplications
            : _allApplications
                .Where(item =>
                    item.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                    item.Publisher.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                    item.Id.Contains(query, StringComparison.OrdinalIgnoreCase))
                .ToList();

        Items.Clear();
        foreach (var item in matches)
        {
            Items.Add(item);
        }

        UpdateViewState();
    }

    private void UpdateViewState()
    {
        var hasLibrary = _allApplications.Count > 0;
        var ready = !IsLoading;

        ShowEmptyLibrary = ready && !HasError && !hasLibrary;
        ShowNoMatches = ready && !HasError && hasLibrary && Items.Count == 0;
        ShowList = ready && Items.Count > 0;
        CountDisplay = _allApplications.Count switch
        {
            0 => string.Empty,
            1 => "1 application",
            var count => $"{count} applications",
        };
    }
}
