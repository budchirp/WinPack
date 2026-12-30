using System.Globalization;

namespace WinPack.App.ViewModels;

internal static class DisplayFormat
{
    private static readonly string[] SizeUnits = ["B", "KB", "MB", "GB", "TB"];

    public static string FormatBytes(long bytes)
    {
        var value = (double)Math.Max(bytes, 0);
        var unitIndex = 0;

        while (value >= 1024d && unitIndex < SizeUnits.Length - 1)
        {
            value /= 1024d;
            unitIndex++;
        }

        return unitIndex == 0
            ? string.Create(CultureInfo.CurrentCulture, $"{value:0} {SizeUnits[unitIndex]}")
            : string.Create(CultureInfo.CurrentCulture, $"{value:0.##} {SizeUnits[unitIndex]}");
    }

    public static string FormatDate(DateTimeOffset value) =>
        value.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture);

    public static string GetInitials(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
        {
            return "?";
        }

        if (words.Length == 1)
        {
            return char.ToUpperInvariant(words[0][0]).ToString();
        }

        return string.Concat(char.ToUpperInvariant(words[0][0]), char.ToUpperInvariant(words[1][0]));
    }
}
