using System.Text;
using System.Text.Json;
using WinPack.Core.Abstractions;
using WinPack.Core.Exceptions;
using WinPack.Core.Models;
using WinPack.Core.Packages;
using WinPack.Core.Validation;

namespace WinPack.Infrastructure.Installation;

public sealed class InstalledManifestStore : IPackageManifestStore
{
    private static readonly UTF8Encoding Utf8WithoutBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IWinPackStoragePaths _storagePaths;

    public InstalledManifestStore(IWinPackStoragePaths storagePaths)
    {
        _storagePaths = storagePaths;
    }

    public async Task SaveAsync(PackageManifest manifest, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        var directory = _storagePaths.GetApplicationMetadataDirectory(manifest.Id);
        var path = _storagePaths.GetApplicationMetadataFilePath(manifest.Id, manifest.Version);
        var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";

        Directory.CreateDirectory(directory);

        try
        {
            await File.WriteAllTextAsync(temporaryPath, PackageManifestJson.Serialize(manifest), Utf8WithoutBom, cancellationToken).ConfigureAwait(false);
            File.Move(temporaryPath, path, overwrite: true);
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

    public async Task<PackageManifest?> ReadAsync(
        string applicationId,
        string version,
        CancellationToken cancellationToken = default)
    {
        var path = _storagePaths.GetApplicationMetadataFilePath(applicationId, version);
        if (!File.Exists(path))
        {
            return null;
        }

        string json;
        try
        {
            json = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new WinPackException($"The package metadata for '{applicationId}' version '{version}' could not be read.", exception);
        }

        try
        {
            var manifest = PackageManifestJson.Deserialize(json);
            if (manifest is null)
            {
                throw new WinPackException($"The package metadata for '{applicationId}' version '{version}' is damaged.");
            }

            PackageManifestValidator.EnsureValid(manifest);
            return manifest;
        }
        catch (Exception exception) when (exception is JsonException or ManifestValidationException)
        {
            throw new WinPackException($"The package metadata for '{applicationId}' version '{version}' is damaged.", exception);
        }
    }

    public void Delete(string applicationId, string version)
    {
        var path = _storagePaths.GetApplicationMetadataFilePath(applicationId, version);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
