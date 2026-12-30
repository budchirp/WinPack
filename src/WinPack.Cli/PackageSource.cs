using System.Text.Json;
using WinPack.Core.Exceptions;
using WinPack.Core.Models;
using WinPack.Core.Packages;
using WinPack.Core.Validation;

namespace WinPack.Cli;

internal sealed record PackagePayloadFile(string RelativePath, string FullPath, long Length);

internal sealed record PackageSource(PackageManifest Manifest, IReadOnlyList<PackagePayloadFile> Files)
{
    public static PackageSource Load(string sourceDirectory)
    {
        if (!Directory.Exists(sourceDirectory))
        {
            throw new InvalidPackageException($"The package source directory '{sourceDirectory}' does not exist.");
        }

        var manifestPath = Path.Combine(sourceDirectory, PackageFormat.ManifestEntryName);
        if (!File.Exists(manifestPath))
        {
            throw new InvalidPackageException(
                $"The package source does not contain a {PackageFormat.ManifestEntryName} manifest at '{manifestPath}'.");
        }

        var manifestFile = new FileInfo(manifestPath);
        if (manifestFile.Length > PackageFormat.MaxManifestBytes)
        {
            throw new InvalidPackageException(
                $"The package manifest is larger than {PackageFormat.MaxManifestBytes / 1024} KB.");
        }

        var manifestJson = File.ReadAllText(manifestPath);
        if (string.IsNullOrWhiteSpace(manifestJson))
        {
            throw new InvalidPackageException("The package manifest is empty.");
        }

        PackageManifest? manifest;
        try
        {
            manifest = PackageManifestJson.Deserialize(manifestJson);
        }
        catch (JsonException exception)
        {
            throw new InvalidPackageException($"The package manifest is not valid JSON. {exception.Message}", exception);
        }

        if (manifest is null)
        {
            throw new InvalidPackageException("The package manifest is empty.");
        }

        PackageManifestValidator.EnsureValid(manifest);

        var payloadDirectory = Path.Combine(sourceDirectory, PackageFormat.PayloadDirectoryName);
        if (!Directory.Exists(payloadDirectory))
        {
            throw new InvalidPackageException(
                $"The package source does not contain a {PackageFormat.PayloadDirectoryName} directory at '{payloadDirectory}'.");
        }

        if ((File.GetAttributes(payloadDirectory) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidPackageException("The package payload directory cannot be a symbolic link or junction.");
        }

        var files = new List<PackagePayloadFile>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalBytes = 0;
        CollectFiles(payloadDirectory, payloadDirectory, files, seenPaths, ref totalBytes);
        files.Sort(static (left, right) => StringComparer.OrdinalIgnoreCase.Compare(left.RelativePath, right.RelativePath));

        var executable = NormalizeRelativePath(manifest.Executable);
        if (!seenPaths.Contains(executable))
        {
            throw new InvalidPackageException($"The package payload does not contain the executable '{manifest.Executable}'.");
        }

        foreach (var command in manifest.Commands)
        {
            var target = NormalizeRelativePath(command.Target);
            if (!seenPaths.Contains(target))
            {
                throw new InvalidPackageException(
                    $"The package payload does not contain the target '{command.Target}' for command '{command.Name}'.");
            }
        }

        return new PackageSource(manifest, files);
    }

    private static void CollectFiles(
        string payloadDirectory,
        string currentDirectory,
        List<PackagePayloadFile> files,
        HashSet<string> seenPaths,
        ref long totalBytes)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(currentDirectory))
        {
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidPackageException("The package payload cannot contain symbolic links or junctions.");
            }

            if ((attributes & FileAttributes.Directory) != 0)
            {
                CollectFiles(payloadDirectory, entry, files, seenPaths, ref totalBytes);
                continue;
            }

            var relativePath = NormalizeRelativePath(Path.GetRelativePath(payloadDirectory, entry));
            if (!WindowsPathRules.IsValidRelativePath(relativePath))
            {
                throw new InvalidPackageException($"The payload file '{relativePath}' has an invalid path.");
            }

            if (!seenPaths.Add(relativePath))
            {
                throw new InvalidPackageException($"The payload contains the file '{relativePath}' more than once.");
            }

            if (files.Count >= PackageFormat.MaxPayloadEntries)
            {
                throw new InvalidPackageException($"The package payload contains more than {PackageFormat.MaxPayloadEntries} files.");
            }

            var length = new FileInfo(entry).Length;
            totalBytes += length;
            if (totalBytes > PackageFormat.MaxPayloadBytes)
            {
                throw new InvalidPackageException(
                    $"The package payload is larger than the supported maximum of {PackageFormat.MaxPayloadBytes / (1024 * 1024 * 1024)} GB.");
            }

            files.Add(new PackagePayloadFile(relativePath, entry, length));
        }
    }

    private static string NormalizeRelativePath(string path) => path.Replace('\\', '/');
}
