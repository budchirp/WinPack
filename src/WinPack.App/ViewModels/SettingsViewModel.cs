namespace WinPack.App.ViewModels;

public sealed class SettingsViewModel
{
    public SettingsViewModel()
    {
        var version = typeof(SettingsViewModel).Assembly.GetName().Version;
        VersionDisplay = version is null
            ? "0.1.0"
            : $"{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}";
    }

    public string VersionDisplay { get; }
}
