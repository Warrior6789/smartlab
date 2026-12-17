using Microsoft.AspNetCore.Http;

namespace SmartLab.Tests.Support;

/// <summary>Uploaded files for validator tests: real header bytes, optional fake length.</summary>
public static class TestFiles
{
    public static IFormFile Create(string fileName, string contentType, byte[] content, long? length = null)
    {
        var stream = new MemoryStream(content);
        var size = length ?? content.Length;
        return new FormFile(stream, 0, size, "file", fileName)
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType,
        };
    }

    public static byte[] Pdf() => Pad("%PDF-1.7\n"u8.ToArray());

    public static byte[] Jpeg() => Pad(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 });

    public static byte[] Png() => Pad(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });

    public static byte[] Webp() => Pad("RIFF\0\0\0\0WEBPVP8 "u8.ToArray());

    public static byte[] Heic() => Pad(new byte[] { 0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'h', (byte)'e', (byte)'i', (byte)'c' });

    public static byte[] Docx() => Pad("PK\u0003\u0004"u8.ToArray());

    private static byte[] Pad(byte[] header)
    {
        var bytes = new byte[64];
        header.CopyTo(bytes, 0);
        return bytes;
    }
}
