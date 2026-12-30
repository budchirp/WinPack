using System.IO.Compression;
using WinPack.Core.Enums;
using WinPack.Core.Exceptions;
using WinPack.Core.Models;
using WinPack.Core.Packages;
using WinPack.Infrastructure.FileSystem;

namespace WinPack.Infrastructure.Installation;

internal static class PackageExtractor
{
    private const int CopyBufferSize = 81920;

    public static void Extract(
        string packagePath,
        PackageLayout layout,
        string stagingDirectory,
        IProgress<PackageInstallationProgress>? progress,
        CancellationToken cancellationToken)
    {
        var stagingRoot = Path.GetFullPath(stagingDirectory);
        Directory.CreateDirectory(stagingRoot);

        var entriesByName = layout.Files.ToDictionary(file => file.EntryName, StringComparer.Ordinal);
        var total = layout.Files.Count;
        var reportStep = Math.Max(1, total / 100);
        var completed = 0;
        long totalBytes = 0;

        using var archive = ZipFile.OpenRead(packagePath);
        var buffer = new byte[CopyBufferSize];

        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!entriesByName.TryGetValue(entry.FullName, out var payloadEntry))
            {
                continue;
            }

            var destination = ResolvePayloadPath(stagingRoot, payloadEntry.RelativePath, entry.FullName);
            var parentDirectory = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(parentDirectory))
            {
                Directory.CreateDirectory(parentDirectory);
            }

            using (var source = entry.Open())
            using (var target = new FileStream(
                destination,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                CopyBufferSize,
                FileOptions.SequentialScan))
            {
                int read;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    totalBytes += read;
                    if (totalBytes > PackageFormat.MaxPayloadBytes)
                    {
                        throw new InvalidPackageException(
                            $"The package payload is larger than the supported maximum of {PackageFormat.MaxPayloadBytes / (1024 * 1024 * 1024)} GB.");
                    }

                    target.Write(buffer, 0, read);
                }
            }

            completed++;
            if (completed == total || completed % reportStep == 0)
            {
                progress?.Report(new PackageInstallationProgress(PackageInstallationStage.Extracting, completed, total));
            }
        }

        if (completed != total)
        {
            throw new InvalidPackageException("The package contents changed while it was being installed. Try again with a fresh copy of the package.");
        }

        var executablePath = ResolvePayloadPath(stagingRoot, layout.Manifest.Executable, layout.Manifest.Executable);
        if (!File.Exists(executablePath))
        {
            throw new InvalidPackageException($"The package does not contain the executable '{layout.Manifest.Executable}'.");
        }
    }

    private static string ResolvePayloadPath(string stagingRoot, string relativePath, string entryName)
    {
        try
        {
            return ManagedPaths.ResolveWithin(stagingRoot, relativePath);
        }
        catch (WinPackPathException exception)
        {
            throw new InvalidPackageException($"The package entry '{entryName}' resolves outside the extraction directory.", exception);
        }
    }
}
