using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WinPack.Core.Interfaces;

namespace WinPack.App.ViewModels;

public sealed partial class StorageViewModel : ObservableObject
{
    private readonly IStorageUsageService _storageUsageService;
    private readonly IApplicationRepository _applicationRepository;
    private readonly ILogger<StorageViewModel> _logger;

    public StorageViewModel(
        IStorageUsageService storageUsageService,
        IApplicationRepository applicationRepository,
        ILogger<StorageViewModel> logger)
    {
        _storageUsageService = storageUsageService;
        _applicationRepository = applicationRepository;
        _logger = logger;
    }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TotalDisplay { get; set; } = "0 B";

    [ObservableProperty]
    public partial string ApplicationsDisplay { get; set; } = "0 B";

    [ObservableProperty]
    public partial string DataDisplay { get; set; } = "0 B";

    [ObservableProperty]
    public partial string CacheDisplay { get; set; } = "0 B";

    [ObservableProperty]
    public partial bool ShowContent { get; set; }

    [ObservableProperty]
    public partial bool HasApplications { get; set; }

    [ObservableProperty]
    public partial bool ShowEmptyState { get; set; }

    public ObservableCollection<StorageApplicationItem> Applications { get; } = [];

    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        IsLoading = true;
        HasError = false;
        ShowContent = false;
        ShowEmptyState = false;
        ErrorMessage = string.Empty;

        try
        {
            var report = await _storageUsageService.GetStorageReportAsync(cancellationToken);
            var storedApplications = await _applicationRepository.GetAllAsync(cancellationToken);
            var nameByApplicationId = storedApplications.ToDictionary(
                application => application.Id,
                application => application.Name,
                StringComparer.OrdinalIgnoreCase);

            Applications.Clear();
            foreach (var usage in report.Applications)
            {
                var name = nameByApplicationId.GetValueOrDefault(usage.ApplicationId) ?? usage.ApplicationId;
                Applications.Add(StorageApplicationItem.Create(usage, name, report.TotalBytes));
            }

            TotalDisplay = DisplayFormat.FormatBytes(report.TotalBytes);
            ApplicationsDisplay = DisplayFormat.FormatBytes(report.ApplicationsBytes);
            DataDisplay = DisplayFormat.FormatBytes(report.UserDataBytes);
            CacheDisplay = DisplayFormat.FormatBytes(report.CacheBytes);
            HasApplications = Applications.Count > 0;
            ShowEmptyState = !HasApplications;
            ShowContent = true;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Loading storage usage failed");
            Applications.Clear();
            HasError = true;
            ErrorMessage = $"WinPack could not measure storage usage. {exception.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }
}
