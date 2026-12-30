using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WinPack.App.Navigation;
using WinPack.App.Services;
using WinPack.App.ViewModels;
using WinPack.App.Views;
using WinPack.Core.Abstractions;
using WinPack.Core.Interfaces;
using WinPack.Infrastructure.FileSystem;
using WinPack.Infrastructure.Installation;
using WinPack.Infrastructure.Logging;
using WinPack.Infrastructure.Persistence;
using WinPack.Infrastructure.Repositories;
using WinPack.Infrastructure.Services;

namespace WinPack.App.Services;

public static class AppHost
{
    public const string LogFileName = "winpack.log";

    public static IHost Create()
    {
        var paths = new WinPackPaths(WinPackPaths.GetDefaultRootDirectory());
        var logFilePath = Path.Combine(paths.LogsDirectory, LogFileName);

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ContentRootPath = AppContext.BaseDirectory,
            DisableDefaults = true,
        });

        ConfigureLogging(builder.Logging, logFilePath);
        ConfigureServices(builder.Services, paths);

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

    private static void ConfigureServices(IServiceCollection services, WinPackPaths paths)
    {
        services.AddSingleton<IWinPackPaths>(paths);
        services.AddSingleton<WinPackDirectoryInitializer>();
        services.AddSingleton<ISqliteConnectionFactory, SqliteConnectionFactory>();
        services.AddSingleton<IDatabaseInitializer, DatabaseInitializer>();
        services.AddSingleton<IWinPackInitializer, WinPackInitializer>();
        services.AddSingleton<IApplicationRepository, SqliteApplicationRepository>();
        services.AddSingleton<IApplicationVersionRepository, SqliteApplicationVersionRepository>();
        services.AddSingleton<IInstallationRepository, SqliteInstallationRepository>();
        services.AddSingleton<IStorageUsageService, StorageUsageService>();
        services.AddSingleton<InstalledManifestStore>();
        services.AddSingleton<SandboxEnvironmentService>();
        services.AddSingleton<UserPathManager>();
        services.AddSingleton<ICommandShimService, CommandShimService>();
        services.AddSingleton<IPackageInstallationService, WinPackPackageInstaller>();
        services.AddSingleton<IApplicationLifecycleService, ApplicationLifecycleService>();

        services.AddSingleton<WindowContext>();
        services.AddSingleton<IWindowContext>(provider => provider.GetRequiredService<WindowContext>());
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<MainWindow>();

        services.AddTransient<HomeViewModel>();
        services.AddTransient<InstalledAppsViewModel>();
        services.AddTransient<StorageViewModel>();
        services.AddTransient<SettingsViewModel>();

        services.AddTransient<HomePage>();
        services.AddTransient<InstalledAppsPage>();
        services.AddTransient<StoragePage>();
        services.AddTransient<SettingsPage>();
    }
}
