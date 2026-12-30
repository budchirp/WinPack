using System.IO.Compression;
using System.Text;
using System.Text.Json;
using WinPack.Core.Exceptions;
using WinPack.Core.Models;
using WinPack.Core.Packages;
using WinPack.Core.Validation;

namespace WinPack.Infrastructure.Installation;

internal static class PackageInspector
{
    public static PackageLayout Inspect(string packagePath, CancellationToken cancellationToken)
    {
        using var archive = ZipFile.OpenRead(packagePath);

        var payloadPrefix = $"{PackageFormat.PayloadDirectoryName}/";
        var files = new List<PackagePayloadEntry>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ZipArchiveEntry? manifestEntry = null;
        long totalBytes = 0;

        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var normalizedName = entry.FullName.Replace('\\', '/');
            if (normalizedName.Length == 0)
            {
                throw new InvalidPackageException("The package contains an entry without a name.");
            }

            if (normalizedName[0] == '/' || normalizedName.Contains(':', StringComparison.Ordinal))
            {
                throw new InvalidPackageException($"The package entry '{entry.FullName}' has an invalid path.");
            }

            if (normalizedName.EndsWith('/'))
            {
                var directoryName = normalizedName[..^1];
                var isPayloadDirectory =
                    string.Equals(directoryName, PackageFormat.PayloadDirectoryName, StringComparison.OrdinalIgnoreCase) ||
                    (directoryName.StartsWith(payloadPrefix, StringComparison.OrdinalIgnoreCase) &&
                     WindowsPathRules.IsValidRelativePath(directoryName));

                if (!isPayloadDirectory)
                {
                    throw new InvalidPackageException($"The package contains an unexpected directory entry '{entry.FullName}'.");
                }

                continue;
            }

            if (string.Equals(normalizedName, PackageFormat.ManifestEntryName, StringComparison.OrdinalIgnoreCase))
            {
                if (manifestEntry is not null)
                {
                    throw new InvalidPackageException("The package contains more than one manifest entry.");
                }

                manifestEntry = entry;
                continue;
            }

            if (!normalizedName.StartsWith(payloadPrefix, StringComparison.OrdinalIgnoreCase) ||
                normalizedName.Length == payloadPrefix.Length)
            {
                throw new InvalidPackageException($"The package contains an unexpected entry '{entry.FullName}'.");
            }

            if (!WindowsPathRules.IsValidRelativePath(normalizedName))
            {
                throw new InvalidPackageException($"The package entry '{entry.FullName}' has an invalid path.");
            }

            var relativePath = normalizedName[payloadPrefix.Length..];
            if (!seenPaths.Add(relativePath))
            {
                throw new InvalidPackageException($"The package contains the entry '{entry.FullName}' more than once.");
            }

            if (files.Count >= PackageFormat.MaxPayloadEntries)
            {
                throw new InvalidPackageException($"The package contains more than {PackageFormat.MaxPayloadEntries} files.");
            }

            if (entry.Length < 0)
            {
                throw new InvalidPackageException($"The package entry '{entry.FullName}' has an invalid size.");
            }

            totalBytes += entry.Length;
            if (totalBytes > PackageFormat.MaxPayloadBytes)
            {
                throw new InvalidPackageException(
                    $"The package payload is larger than the supported maximum of {PackageFormat.MaxPayloadBytes / (1024 * 1024 * 1024)} GB.");
            }

            files.Add(new PackagePayloadEntry(entry.FullName, relativePath));
        }

        if (manifestEntry is null)
        {
            throw new InvalidPackageException($"The package does not contain a {PackageFormat.ManifestEntryName} manifest.");
        }

        var manifest = ReadManifest(manifestEntry);
        PackageManifestValidator.EnsureValid(manifest);

        var executable = manifest.Executable.Replace('\\', '/');
        if (!files.Any(file => string.Equals(file.RelativePath, executable, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidPackageException($"The package does not contain the executable '{manifest.Executable}'.");
        }

        foreach (var command in manifest.Commands)
        {
            var target = command.Target.Replace('\\', '/');
            if (!files.Any(file => string.Equals(file.RelativePath, target, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidPackageException(
                    $"The package does not contain the target '{command.Target}' for command '{command.Name}'.");
            }
        }

        return new PackageLayout(manifest, files);
    }

    private static PackageManifest ReadManifest(ZipArchiveEntry entry)
    {
        if (entry.Length > PackageFormat.MaxManifestBytes)
        {
            throw new InvalidPackageException($"The package manifest is larger than {PackageFormat.MaxManifestBytes / 1024} KB.");
        }

        string json;
        using (var stream = entry.Open())
        using (var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
        {
            var buffer = new char[PackageFormat.MaxManifestBytes + 1];
            var total = 0;
            while (total < buffer.Length)
            {
                var read = reader.Read(buffer, total, buffer.Length - total);
                if (read == 0)
                {
                    break;
                }

                total += read;
            }

            if (total > PackageFormat.MaxManifestBytes)
            {
                throw new InvalidPackageException($"The package manifest is larger than {PackageFormat.MaxManifestBytes / 1024} KB.");
            }

            json = new string(buffer, 0, total);
        }

        if (string.IsNullOrWhiteSpace(json))
        {
            throw new InvalidPackageException("The package manifest is empty.");
        }

        PackageManifest? manifest;
        try
        {
            manifest = PackageManifestJson.Deserialize(json);
        }
        catch (JsonException exception)
        {
            throw new InvalidPackageException($"The package manifest is not valid JSON. {exception.Message}", exception);
        }

        if (manifest is null)
        {
            throw new InvalidPackageException("The package manifest is empty.");
        }

        return manifest;
    }
}
