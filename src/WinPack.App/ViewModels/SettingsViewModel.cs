namespace WinPack.App.ViewModels;

public sealed class SettingsViewModel
{
    public SettingsViewModel()
    {
        var assemblyVersion = typeof(SettingsViewModel).Assembly.GetName().Version;
        VersionDisplay = assemblyVersion is null
            ? "0.1.0"
            : $"{assemblyVersion.Major}.{assemblyVersion.Minor}.{Math.Max(assemblyVersion.Build, 0)}";
    }

    public string VersionDisplay { get; }
}
