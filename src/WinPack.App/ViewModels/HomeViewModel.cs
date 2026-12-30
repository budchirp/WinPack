using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WinPack.Core.Interfaces;

namespace WinPack.App.ViewModels;

public sealed partial class HomeViewModel : ObservableObject
{
    private const int RecentItemCount = 5;

    private readonly IApplicationRepository _applicationRepository;
    private readonly IStorageUsageService _storageUsageService;
    private readonly ILogger<HomeViewModel> _logger;

    public HomeViewModel(
        IApplicationRepository applicationRepository,
        IStorageUsageService storageUsageService,
        ILogger<HomeViewModel> logger)
    {
        _applicationRepository = applicationRepository;
        _storageUsageService = storageUsageService;
        _logger = logger;
    }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ShowContent { get; set; }

    [ObservableProperty]
    public partial string InstalledCountDisplay { get; set; } = "0";

    [ObservableProperty]
    public partial string TotalStorageDisplay { get; set; } = "0 B";

    [ObservableProperty]
    public partial bool HasRecentlyInstalled { get; set; }

    [ObservableProperty]
    public partial bool HasRecentlyUpdated { get; set; }

    public ObservableCollection<ApplicationListItem> RecentlyInstalled { get; } = [];

    public ObservableCollection<ApplicationListItem> RecentlyUpdated { get; } = [];

    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        IsLoading = true;
        HasError = false;
        ShowContent = false;
        ErrorMessage = string.Empty;

        try
        {
            var storedApplications = await _applicationRepository.GetAllAsync(cancellationToken);
            var storageReport = await _storageUsageService.GetStorageReportAsync(cancellationToken);
            var sizeByApplicationId = storageReport.Applications.ToDictionary(
                usage => usage.ApplicationId,
                usage => usage.TotalBytes,
                StringComparer.OrdinalIgnoreCase);

            var applications = storedApplications
                .Select(application => ApplicationListItem.Create(application, sizeByApplicationId.GetValueOrDefault(application.Id)))
                .ToList();

            ReplaceApplications(
                RecentlyInstalled,
                applications
                    .OrderByDescending(applicationItem => applicationItem.InstalledAt)
                    .ThenBy(applicationItem => applicationItem.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Take(RecentItemCount));

            ReplaceApplications(
                RecentlyUpdated,
                applications
                    .Where(applicationItem => applicationItem.UpdatedAt > applicationItem.InstalledAt)
                    .OrderByDescending(applicationItem => applicationItem.UpdatedAt)
                    .ThenBy(applicationItem => applicationItem.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Take(RecentItemCount));

            InstalledCountDisplay = applications.Count.ToString(CultureInfo.CurrentCulture);
            TotalStorageDisplay = DisplayFormat.FormatBytes(storageReport.TotalBytes);
            HasRecentlyInstalled = RecentlyInstalled.Count > 0;
            HasRecentlyUpdated = RecentlyUpdated.Count > 0;
            ShowContent = true;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Loading the home page failed");
            HasError = true;
            ErrorMessage = $"WinPack could not load the application library. {exception.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private static void ReplaceApplications(
        ObservableCollection<ApplicationListItem> target,
        IEnumerable<ApplicationListItem> applicationItems)
    {
        target.Clear();
        foreach (var applicationItem in applicationItems)
        {
            target.Add(applicationItem);
        }
    }
}
