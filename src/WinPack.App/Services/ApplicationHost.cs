using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WinPack.App.Navigation;
using WinPack.App.ViewModels;
using WinPack.App.Views;
using WinPack.Core.Abstractions;
using WinPack.Core.Interfaces;
using WinPack.Core.Services;
using WinPack.Infrastructure.FileSystem;
using WinPack.Infrastructure.Installation;
using WinPack.Infrastructure.Logging;
using WinPack.Infrastructure.Persistence;
using WinPack.Infrastructure.Repositories;
using WinPack.Infrastructure.Services;

namespace WinPack.App.Services;

public static class ApplicationHost
{
    public const string LogFileName = "winpack.log";

    public static IHost Create()
    {
        var storagePaths = new WinPackStoragePaths(WinPackStoragePaths.GetDefaultRootDirectory());
        var logFilePath = Path.Combine(storagePaths.LogsDirectory, LogFileName);

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ContentRootPath = AppContext.BaseDirectory,
            DisableDefaults = true,
        });

        ConfigureLogging(builder.Logging, logFilePath);
        ConfigureServices(builder.Services, storagePaths);

        return builder.Build();
    }

    private static void ConfigureLogging(ILoggingBuilder logging, string logFilePath)
    {
        logging.ClearProviders();
        logging.SetMinimumLevel(LogLevel.Information);
        logging.AddProvider(new FileLoggerProvider(logFilePath, LogLevel.Information));
#if DEBUG
        logging.AddDebug();
        logging.AddFilter("WinPack", LogLevel.Debug);
#endif
    }

    private static void ConfigureServices(IServiceCollection services, WinPackStoragePaths storagePaths)
    {
        services.AddSingleton<IWinPackStoragePaths>(storagePaths);
        services.AddSingleton<WinPackDirectoryInitializer>();
        services.AddSingleton<ISqliteConnectionFactory, SqliteConnectionFactory>();
        services.AddSingleton<IDatabaseInitializer, DatabaseInitializer>();
        services.AddSingleton<IWinPackInitializer, WinPackInitializer>();
        services.AddSingleton<IApplicationRepository, SqliteApplicationRepository>();
        services.AddSingleton<IApplicationVersionRepository, SqliteApplicationVersionRepository>();
        services.AddSingleton<IApplicationRegistrationRepository, SqliteApplicationRegistrationRepository>();
        services.AddSingleton<IPackageManifestStore, InstalledManifestStore>();
        services.AddSingleton<IInstalledApplicationQueryService, InstalledApplicationQueryService>();
        services.AddSingleton<IStorageUsageService, StorageUsageService>();
        services.AddSingleton<SandboxEnvironmentService>();
        services.AddSingleton<ApplicationCurrentDirectoryService>();
        services.AddSingleton<StartMenuShortcutService>();
        services.AddSingleton<UserPathManager>();
        services.AddSingleton<ICommandShimService, CommandShimService>();
        services.AddSingleton<IPackageInstallationService, WinPackPackageInstaller>();
        services.AddSingleton<IApplicationLaunchService, ApplicationLaunchService>();
        services.AddSingleton<IApplicationLifecycleService, ApplicationLifecycleService>();

        services.AddSingleton<CommandLineToolInstaller>();
        services.AddSingleton<IWindowContext, WindowContext>();
        services.AddSingleton<IToastNotificationService, ToastNotificationService>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<MainWindow>();

        services.AddTransient<HomeViewModel>();
        services.AddTransient<InstalledApplicationsViewModel>();
        services.AddTransient<StorageViewModel>();
        services.AddTransient<SettingsViewModel>();

        services.AddTransient<HomePage>();
        services.AddTransient<InstalledApplicationsPage>();
        services.AddTransient<StoragePage>();
        services.AddTransient<SettingsPage>();
    }
}
