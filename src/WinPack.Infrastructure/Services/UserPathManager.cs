using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using WinPack.Core.Exceptions;

namespace WinPack.Infrastructure.Services;

[SupportedOSPlatform("windows")]
public sealed class UserPathManager
{
    private const string EnvironmentKeyName = "Environment";
    private const string PathValueName = "Path";
    private const int HwndBroadcast = 0xffff;
    private const uint WmSettingChange = 0x001A;
    private const uint SmtoAbortIfHung = 0x0002;

    public bool EnsureDirectory(string directory)
    {
        using var key = OpenEnvironmentKey();
        var current = ReadPath(key, out var valueKind);
        var entries = current.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (entries.Any(entry => PathEquals(entry, directory)))
        {
            return false;
        }

        var updated = string.IsNullOrWhiteSpace(current)
            ? directory
            : $"{current.TrimEnd(';')};{directory}";
        key.SetValue(PathValueName, updated, valueKind);
        key.Flush();
        NotifyEnvironmentChanged();
        return true;
    }

    public bool RemoveDirectory(string directory)
    {
        using var key = OpenEnvironmentKey();
        var current = ReadPath(key, out var valueKind);
        if (string.IsNullOrEmpty(current))
        {
            return false;
        }

        var entries = current.Split(';');
        var remaining = entries.Where(entry => !PathEquals(entry, directory)).ToArray();
        if (remaining.Length == entries.Length)
        {
            return false;
        }

        var updated = string.Join(';', remaining).Trim(';');
        key.SetValue(PathValueName, updated, valueKind);
        key.Flush();
        NotifyEnvironmentChanged();
        return true;
    }

    private static RegistryKey OpenEnvironmentKey() =>
        Registry.CurrentUser.OpenSubKey(EnvironmentKeyName, writable: true)
        ?? throw new WinPackException("WinPack could not open the user environment registry key.");

    private static string ReadPath(RegistryKey key, out RegistryValueKind valueKind)
    {
        var value = key.GetValue(PathValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (value is not string text)
        {
            valueKind = RegistryValueKind.ExpandString;
            return string.Empty;
        }

        valueKind = key.GetValueKind(PathValueName);
        return text;
    }

    private static bool PathEquals(string entry, string directory)
    {
        var trimmed = entry.Trim().Trim('"');
        var target = directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(
                trimmed.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                target,
                StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var expanded = Environment.ExpandEnvironmentVariables(trimmed)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(expanded, target, StringComparison.OrdinalIgnoreCase);
    }

    private static void NotifyEnvironmentChanged()
    {
        SendMessageTimeout(
            new IntPtr(HwndBroadcast),
            WmSettingChange,
            IntPtr.Zero,
            "Environment",
            SmtoAbortIfHung,
            5000,
            out _);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr windowHandle,
        uint message,
        IntPtr wParam,
        string? lParam,
        uint flags,
        uint timeout,
        out IntPtr resultPointer);
}
