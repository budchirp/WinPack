using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.Logging;
using WinPack.Core.Abstractions;
using WinPack.Core.Enums;
using WinPack.Core.Exceptions;
using WinPack.Core.Models;
using WinPack.Core.Validation;
using WinPack.Infrastructure.FileSystem;

namespace WinPack.Infrastructure.Services;

public sealed class StartMenuShortcutService
{
    private const string ShortcutFolderName = "WinPack";
    private const string ShortcutExtension = ".lnk";
    private const int MaximumShortcutNameLength = 100;

    private static readonly Guid ShellLinkClassIdentifier = new("00021401-0000-0000-C000-000000000046");

    private readonly IWinPackStoragePaths _storagePaths;
    private readonly SandboxEnvironmentService _sandboxEnvironment;
    private readonly ILogger<StartMenuShortcutService> _logger;

    public StartMenuShortcutService(
        IWinPackStoragePaths storagePaths,
        SandboxEnvironmentService sandboxEnvironment,
        ILogger<StartMenuShortcutService> logger)
    {
        _storagePaths = storagePaths;
        _sandboxEnvironment = sandboxEnvironment;
        _logger = logger;
    }

    public Task SynchronizeAsync(
        Application application,
        PackageManifest manifest,
        string? previousApplicationName = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(application);
        ArgumentNullException.ThrowIfNull(manifest);
        cancellationToken.ThrowIfCancellationRequested();

        if (manifest.Kind != PackageKind.Gui)
        {
            Remove(application.Id, application.Name);
            if (!string.IsNullOrWhiteSpace(previousApplicationName))
            {
                Remove(application.Id, previousApplicationName);
            }

            return Task.CompletedTask;
        }

        var currentDirectory = _storagePaths.GetApplicationCurrentDirectory(application.Id);
        var executablePath = ManagedPaths.ResolveWithin(currentDirectory, manifest.Executable);
        if (!File.Exists(executablePath))
        {
            throw new WinPackException(
                $"The executable for {application.Name} was not found at '{executablePath}'. Reinstall the application to repair it.");
        }

        if (!string.IsNullOrWhiteSpace(previousApplicationName) &&
            !string.Equals(previousApplicationName, application.Name, StringComparison.Ordinal))
        {
            DeleteShortcut(GetShortcutPath(application.Id, previousApplicationName));
        }

        var shortcutPath = GetShortcutPath(application.Id, application.Name);
        var shortcutDirectory = Path.GetDirectoryName(shortcutPath)!;
        Directory.CreateDirectory(shortcutDirectory);

        var arguments = string.IsNullOrWhiteSpace(manifest.LaunchArguments)
            ? string.Empty
            : _sandboxEnvironment.ExpandVariables(application.Id, currentDirectory, manifest.LaunchArguments);
        var description = string.IsNullOrWhiteSpace(manifest.Description) ? manifest.Name : manifest.Description;

        try
        {
            CreateShortcut(shortcutPath, executablePath, currentDirectory, arguments, description);
        }
        catch (Exception exception) when (exception is COMException or InvalidCastException or IOException or UnauthorizedAccessException)
        {
            _logger.LogError(exception, "Could not create the Start Menu shortcut for application {ApplicationId}", application.Id);
            throw new WinPackException(
                $"WinPack could not create the Start Menu shortcut for {application.Name}. {exception.Message}",
                exception);
        }

        _logger.LogInformation(
            "Created Start Menu shortcut for application {ApplicationId} at {ShortcutPath}",
            application.Id,
            shortcutPath);

        return Task.CompletedTask;
    }

    public Task RemoveAsync(
        string applicationId,
        string applicationName,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationName);
        cancellationToken.ThrowIfCancellationRequested();

        var shortcutPath = GetShortcutPath(applicationId, applicationName);
        try
        {
            DeleteShortcut(shortcutPath);
            var shortcutDirectory = Path.GetDirectoryName(shortcutPath);
            if (!string.IsNullOrEmpty(shortcutDirectory) && Directory.Exists(shortcutDirectory) &&
                !Directory.EnumerateFileSystemEntries(shortcutDirectory).Any())
            {
                Directory.Delete(shortcutDirectory, recursive: false);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "Could not remove the Start Menu shortcut for application {ApplicationId}", applicationId);
            throw new WinPackException(
                $"WinPack could not remove the Start Menu shortcut for {applicationName}. {exception.Message}",
                exception);
        }

        return Task.CompletedTask;
    }

    private void Remove(string applicationId, string applicationName)
    {
        var shortcutPath = GetShortcutPath(applicationId, applicationName);
        try
        {
            DeleteShortcut(shortcutPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(
                exception,
                "Could not remove the Start Menu shortcut for application {ApplicationId}",
                applicationId);
        }
    }

    private static void DeleteShortcut(string shortcutPath)
    {
        if (File.Exists(shortcutPath))
        {
            File.Delete(shortcutPath);
        }
    }

    private static string GetShortcutPath(string applicationId, string applicationName)
    {
        var programsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        if (string.IsNullOrWhiteSpace(programsDirectory) || !Path.IsPathFullyQualified(programsDirectory))
        {
            throw new WinPackException("The per-user Start Menu Programs folder could not be determined.");
        }

        return Path.Combine(
            programsDirectory,
            ShortcutFolderName,
            $"{BuildShortcutName(applicationId, applicationName)}{ShortcutExtension}");
    }

    private static string BuildShortcutName(string applicationId, string applicationName)
    {
        const string invalidCharacters = "<>:\"/\\|?*";

        var builder = new StringBuilder(applicationName.Length);
        foreach (var character in applicationName)
        {
            if (char.IsControl(character) || invalidCharacters.Contains(character))
            {
                builder.Append('_');
            }
            else
            {
                builder.Append(character);
            }
        }

        var name = builder.ToString().Trim().TrimEnd('.');
        if (name.Length > MaximumShortcutNameLength)
        {
            name = name[..MaximumShortcutNameLength].TrimEnd('.', ' ');
        }

        return name.Length == 0 || !WindowsPathRules.IsValidSegment(name) ? applicationId : name;
    }

    private static void CreateShortcut(
        string shortcutPath,
        string executablePath,
        string workingDirectory,
        string arguments,
        string description)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Start Menu shortcuts are only supported on Windows.");
        }

        var shellLinkType = Type.GetTypeFromCLSID(ShellLinkClassIdentifier)
            ?? throw new COMException("The Windows Shell Link component is not available.");
        var shellLinkInstance = Activator.CreateInstance(shellLinkType)
            ?? throw new COMException("The Windows Shell Link component could not be created.");
        var shellLink = (IShellLinkW)shellLinkInstance;

        try
        {
            shellLink.SetPath(executablePath);
            shellLink.SetWorkingDirectory(workingDirectory);
            if (!string.IsNullOrEmpty(arguments))
            {
                shellLink.SetArguments(arguments);
            }

            if (!string.IsNullOrEmpty(description))
            {
                shellLink.SetDescription(description);
            }

            shellLink.SetIconLocation(executablePath, 0);
            var persistFile = (IPersistFile)shellLink;
            persistFile.Save(shortcutPath, true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(shellLinkInstance);
        }
    }

    [ComImport]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath(
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder filePath,
            int maximumPathLength,
            IntPtr findData,
            int flags);

        void GetIDList(out IntPtr itemIdentifierList);

        void SetIDList(IntPtr itemIdentifierList);

        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder description, int maximumDescriptionLength);

        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string description);

        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder workingDirectory, int maximumPathLength);

        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string workingDirectory);

        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int maximumPathLength);

        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);

        void GetHotkey(out short hotkey);

        void SetHotkey(short hotkey);

        void GetShowCommand(out int showCommand);

        void SetShowCommand(int showCommand);

        void GetIconLocation(
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder iconPath,
            int maximumPathLength,
            out int iconIndex);

        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string iconPath, int iconIndex);

        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string relativePath, int reserved);

        void Resolve(IntPtr windowHandle, int flags);

        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string filePath);
    }

    [ComImport]
    [Guid("0000010B-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid classIdentifier);

        [PreserveSig]
        int IsDirty();

        void Load([MarshalAs(UnmanagedType.LPWStr)] string fileName, uint mode);

        void Save([MarshalAs(UnmanagedType.LPWStr)] string fileName, [MarshalAs(UnmanagedType.Bool)] bool remember);

        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string fileName);

        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string currentFile);
    }
}
