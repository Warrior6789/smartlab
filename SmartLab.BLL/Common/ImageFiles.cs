using Microsoft.AspNetCore.Http;

namespace SmartLab.BLL.Common;

/// <summary>
/// Rules shared by every image upload: JPG, PNG, WEBP, and HEIC/HEIF from iPhone photo libraries.
/// HEIC photos are converted to JPG when stored, so every page can show them.
/// </summary>
public static class ImageFiles
{
    public const string AllowedLabel = "JPG, PNG, WEBP hoặc HEIC";

    private static readonly string[] Extensions = { ".jpg", ".jpeg", ".png", ".webp", ".heic", ".heif" };

    public static bool HasAllowedExtension(string fileName)
        => Extensions.Contains(Path.GetExtension(fileName).ToLowerInvariant());

    public static bool IsHeic(string fileName)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        return extension == ".heic" || extension == ".heif";
    }

    /// <summary>Browsers on Windows often send a HEIC file without a type or as application/octet-stream.</summary>
    public static bool HasAllowedContentType(IFormFile file)
    {
        if (file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            return true;

        if (IsHeic(file.FileName))
            return string.IsNullOrEmpty(file.ContentType)
                   || file.ContentType.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase);

        return false;
    }

    /// <summary>The first bytes must match the extension; catches renamed files before they reach the storage service.</summary>
    public static bool HasMatchingSignature(IFormFile file)
    {
        var header = new byte[12];
        using var stream = file.OpenReadStream();
        var read = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        var bytes = header.AsSpan(0, read);
        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();

        if (extension == ".png")
            return bytes.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });

        if (extension == ".webp")
            return read == header.Length && bytes.StartsWith("RIFF"u8) && bytes[8..].SequenceEqual("WEBP"u8);

        if (IsHeic(file.FileName))
            return read >= 8 && bytes[4..8].SequenceEqual("ftyp"u8);

        return bytes.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF });
    }

    /// <summary>The type to tell the AI, which needs image/heic even when the browser sent none.</summary>
    public static string MimeType(IFormFile file)
    {
        if (Path.GetExtension(file.FileName).ToLowerInvariant() == ".heif")
            return "image/heif";

        if (IsHeic(file.FileName))
            return "image/heic";

        return file.ContentType;
    }
}
