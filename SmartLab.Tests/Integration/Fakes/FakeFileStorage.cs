using SmartLab.BLL.External.Storage;

namespace SmartLab.Tests.Integration.Fakes;

/// <summary>Keeps nothing: every upload gets a made-up key and URL.</summary>
public class FakeFileStorage : IFileStorage
{
    public Task<StoredFile> UploadImageAsync(Stream content, string fileName, string folder, CancellationToken ct = default)
        => Task.FromResult(Stored(folder, fileName));

    public Task<StoredFile> UploadImageOverwriteAsync(
        Stream content, string fileName, string folder, string publicId, CancellationToken ct = default)
        => Task.FromResult(Stored(folder, publicId));

    public Task<StoredFile> UploadPdfAsync(Stream content, string fileName, string folder, CancellationToken ct = default)
        => Task.FromResult(Stored(folder, fileName));

    public string GetPdfPreviewUrl(string key) => $"https://files.test/{key}.png";

    public Task DeleteAsync(string key, CancellationToken ct = default) => Task.CompletedTask;

    public Task<StoredFile> UploadZipAsync(Stream content, string fileName, string folder, CancellationToken ct = default)
        => Task.FromResult(Stored(folder, fileName));

    public Task DeleteZipAsync(string key, CancellationToken ct = default) => Task.CompletedTask;

    private static StoredFile Stored(string folder, string fileName)
    {
        var key = $"{folder}/{Guid.NewGuid():N}-{fileName}";
        return new StoredFile { Key = key, Url = $"https://files.test/{key}" };
    }
}
