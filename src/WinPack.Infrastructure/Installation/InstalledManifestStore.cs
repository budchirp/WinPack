using System.Text;
using System.Text.Json;
using WinPack.Core.Abstractions;
using WinPack.Core.Exceptions;
using WinPack.Core.Models;
using WinPack.Core.Packages;

namespace WinPack.Infrastructure.Installation;

public sealed class InstalledManifestStore
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IWinPackPaths _paths;

    public InstalledManifestStore(IWinPackPaths paths)
    {
        _paths = paths;
    }

    public async Task SaveAsync(PackageManifest manifest, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        var directory = _paths.GetApplicationMetadataDirectory(manifest.Id);
        var path = _paths.GetApplicationMetadataFilePath(manifest.Id, manifest.Version);
        var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";

        Directory.CreateDirectory(directory);

        try
        {
            await File.WriteAllTextAsync(tempPath, PackageManifestJson.Serialize(manifest), Utf8NoBom, cancellationToken).ConfigureAwait(false);
            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }

    public async Task<PackageManifest?> ReadAsync(
        string applicationId,
        string version,
        CancellationToken cancellationToken = default)
    {
        var path = _paths.GetApplicationMetadataFilePath(applicationId, version);
        if (!File.Exists(path))
        {
            return null;
        }

        string json;
        try
        {
            json = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new WinPackException($"The package metadata for '{applicationId}' version '{version}' could not be read.", ex);
        }

        try
        {
            return PackageManifestJson.Deserialize(json);
        }
        catch (JsonException ex)
        {
            throw new WinPackException($"The package metadata for '{applicationId}' version '{version}' is damaged.", ex);
        }
    }

    public void Delete(string applicationId, string version)
    {
        var path = _paths.GetApplicationMetadataFilePath(applicationId, version);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    public void DeleteAll(string applicationId)
    {
        var directory = _paths.GetApplicationMetadataDirectory(applicationId);
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
