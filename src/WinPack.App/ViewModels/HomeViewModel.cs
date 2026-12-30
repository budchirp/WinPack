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
            var sizeById = storageReport.Applications.ToDictionary(
                item => item.ApplicationId,
                item => item.TotalBytes,
                StringComparer.OrdinalIgnoreCase);

            var applications = storedApplications
                .Select(application => ApplicationListItem.Create(application, sizeById.GetValueOrDefault(application.Id)))
                .ToList();

            ReplaceItems(
                RecentlyInstalled,
                applications
                    .OrderByDescending(item => item.InstalledAt)
                    .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Take(RecentItemCount));

            ReplaceItems(
                RecentlyUpdated,
                applications
                    .Where(item => item.UpdatedAt > item.InstalledAt)
                    .OrderByDescending(item => item.UpdatedAt)
                    .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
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
        catch (Exception ex)
        {
            _logger.LogError(ex, "Loading the home page failed");
            HasError = true;
            ErrorMessage = $"WinPack could not load the application library. {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private static void ReplaceItems(ObservableCollection<ApplicationListItem> target, IEnumerable<ApplicationListItem> source)
    {
        target.Clear();
        foreach (var item in source)
        {
            target.Add(item);
        }
    }
}
