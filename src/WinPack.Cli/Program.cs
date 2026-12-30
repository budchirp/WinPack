using System.Text.Json;
using WinPack.Core.Exceptions;
using WinPack.Core.Packages;

namespace WinPack.Cli;

internal static class Program
{
    public static async Task<int> Main(string[] arguments)
    {
        try
        {
            if (arguments.Length == 0)
            {
                PrintUsage();
                return 1;
            }

            var command = arguments[0];
            if (command is "help" or "--help" or "-h")
            {
                PrintUsage();
                return 0;
            }

            if (string.Equals(command, "pack", StringComparison.OrdinalIgnoreCase))
            {
                return Pack(arguments);
            }

            if (string.Equals(command, "launch", StringComparison.OrdinalIgnoreCase))
            {
                return await LaunchAsync(arguments).ConfigureAwait(false);
            }

            Console.Error.WriteLine($"Unknown command '{command}'.");
            PrintUsage();
            return 1;
        }
        catch (ManifestValidationException exception)
        {
            Console.Error.WriteLine("The package manifest is invalid:");
            foreach (var error in exception.Errors)
            {
                Console.Error.WriteLine($"  {error.Field}: {error.Message}");
            }

            return 1;
        }
        catch (Exception exception) when (exception is WinPackException or IOException or UnauthorizedAccessException or JsonException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static int Pack(string[] arguments)
    {
        if (arguments.Length is < 2 or > 3)
        {
            PrintUsage();
            return 1;
        }

        var sourceDirectory = Path.GetFullPath(arguments[1]);
        var packageSource = PackageSource.Load(sourceDirectory);
        var outputPath = arguments.Length == 3
            ? arguments[2]
            : $"{packageSource.Manifest.Id}-{packageSource.Manifest.Version}{PackageFormat.FileExtension}";
        outputPath = NormalizeOutputPath(outputPath);

        var writeResult = PackageWriter.Write(packageSource, outputPath);
        Console.WriteLine($"Created {writeResult.OutputPath}");
        Console.WriteLine(
            $"Application: {packageSource.Manifest.Name} {packageSource.Manifest.Version} ({packageSource.Manifest.Kind})");
        Console.WriteLine($"Payload files: {packageSource.Files.Count}");
        Console.WriteLine($"Package size: {writeResult.ArchiveBytes} bytes");
        return 0;
    }

    private static async Task<int> LaunchAsync(string[] arguments)
    {
        if (arguments.Length != 2)
        {
            PrintUsage();
            return 1;
        }

        await ApplicationLauncher.LaunchAsync(arguments[1], CancellationToken.None).ConfigureAwait(false);
        Console.WriteLine($"Launched {arguments[1]}");
        return 0;
    }

    private static string NormalizeOutputPath(string outputPath)
    {
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            throw new InvalidPackageException("The output package path must not be empty.");
        }

        var fullPath = Path.GetFullPath(outputPath);
        if (Directory.Exists(fullPath))
        {
            throw new InvalidPackageException(
                $"The output path '{fullPath}' is a directory. Specify a file name ending in {PackageFormat.FileExtension}.");
        }

        return fullPath.EndsWith(PackageFormat.FileExtension, StringComparison.OrdinalIgnoreCase)
            ? fullPath
            : $"{fullPath}{PackageFormat.FileExtension}";
    }

    private static void PrintUsage()
    {
        Console.WriteLine("WinPack CLI");
        Console.WriteLine();
        Console.WriteLine("Usage:");
        Console.WriteLine("  winpack pack <source-directory> [output.winpack]");
        Console.WriteLine("  winpack launch <application-id>");
        Console.WriteLine("  winpack help");
        Console.WriteLine();
        Console.WriteLine("Pack options:");
        Console.WriteLine("  The source directory must contain:");
        Console.WriteLine($"    {PackageFormat.ManifestEntryName}");
        Console.WriteLine($"    {PackageFormat.PayloadDirectoryName}/");
        Console.WriteLine("  When the output path is omitted, <id>-<version>.winpack is written to the current directory.");
        Console.WriteLine();
        Console.WriteLine("Launch options:");
        Console.WriteLine("  Launches an installed application with its WinPack sandbox environment.");
    }
}
