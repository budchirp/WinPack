namespace WinPack.Core.Validation;

public static class WindowsPathRules
{
    private const string InvalidFileNameCharacters = "<>:\"/\\|?*";

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static bool IsValidSegment(string? name)
    {
        if (string.IsNullOrEmpty(name) || name is "." or "..")
        {
            return false;
        }

        if (name.Length > 255 || name.EndsWith('.') || name.EndsWith(' '))
        {
            return false;
        }

        foreach (var character in name)
        {
            if (character <= '\u001F' || InvalidFileNameCharacters.Contains(character))
            {
                return false;
            }
        }

        return !IsReservedDeviceName(name);
    }

    public static bool IsValidRelativePath(string? path)
    {
        if (string.IsNullOrEmpty(path) || path[0] is '/' or '\\' || path[^1] is '/' or '\\')
        {
            return false;
        }

        return path.Split('/', '\\').All(IsValidSegment);
    }

    private static bool IsReservedDeviceName(string name)
    {
        var dotIndex = name.IndexOf('.');
        var baseName = dotIndex >= 0 ? name[..dotIndex] : name;
        return ReservedDeviceNames.Contains(baseName);
    }
}
