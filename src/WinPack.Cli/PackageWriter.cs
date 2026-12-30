using System.IO.Compression;
using System.Text;
using WinPack.Core.Packages;

namespace WinPack.Cli;

internal sealed record PackageWriteResult(string OutputPath, long ArchiveBytes);

internal static class PackageWriter
{
    private const int CopyBufferSize = 81920;

    private static readonly UTF8Encoding Utf8WithoutBom = new(encoderShouldEmitUTF8Identifier: false);

    public static PackageWriteResult Write(PackageSource source, string outputPath)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        var outputDirectory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(outputDirectory))
        {
            Directory.CreateDirectory(outputDirectory);
        }

        var temporaryPath = $"{outputPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                var manifestEntry = archive.CreateEntry(PackageFormat.ManifestEntryName, CompressionLevel.Optimal);
                using (var manifestStream = manifestEntry.Open())
                using (var writer = new StreamWriter(manifestStream, Utf8WithoutBom))
                {
                    writer.Write(PackageManifestJson.Serialize(source.Manifest));
                }

                var buffer = new byte[CopyBufferSize];
                foreach (var file in source.Files)
                {
                    var entryName = $"{PackageFormat.PayloadDirectoryName}/{file.RelativePath}";
                    var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
                    using var sourceStream = new FileStream(file.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    using var entryStream = entry.Open();
                    int read;
                    while ((read = sourceStream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        entryStream.Write(buffer, 0, read);
                    }
                }
            }

            File.Move(temporaryPath, outputPath, overwrite: true);
            return new PackageWriteResult(outputPath, new FileInfo(outputPath).Length);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                try
                {
                    File.Delete(temporaryPath);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }
}
