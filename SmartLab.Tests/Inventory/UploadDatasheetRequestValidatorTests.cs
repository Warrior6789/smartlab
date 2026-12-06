using SmartLab.BLL.DTOs.Inventory;
using SmartLab.BLL.Validators.Inventory;
using SmartLab.Tests.Support;

namespace SmartLab.Tests.Inventory;

public class UploadDatasheetRequestValidatorTests
{
    private static string? FirstError(UploadDatasheetRequest request)
        => new UploadDatasheetRequestValidator().Validate(request).Errors.FirstOrDefault()?.ErrorMessage;

    [Theory]
    [InlineData("datasheet.pdf")]
    [InlineData("DHT22.PDF")]
    public void Accepts_pdf(string fileName)
    {
        var request = new UploadDatasheetRequest { File = TestFiles.Create(fileName, "application/pdf", TestFiles.Pdf()) };

        Assert.Null(FirstError(request));
    }

    [Fact]
    public void Requires_a_file()
    {
        Assert.Equal("Chưa chọn file datasheet", FirstError(new UploadDatasheetRequest { File = null! }));
    }

    [Fact]
    public void Rejects_empty_file()
    {
        var request = new UploadDatasheetRequest { File = TestFiles.Create("a.pdf", "application/pdf", Array.Empty<byte>()) };

        Assert.Equal("File datasheet rỗng", FirstError(request));
    }

    [Fact]
    public void Rejects_file_over_10_mb()
    {
        var file = TestFiles.Create("a.pdf", "application/pdf", TestFiles.Pdf(), 10 * 1024 * 1024 + 1);

        Assert.Equal("Datasheet tối đa 10 MB", FirstError(new UploadDatasheetRequest { File = file }));
    }

    [Fact]
    public void Rejects_other_extensions()
    {
        var request = new UploadDatasheetRequest { File = TestFiles.Create("a.docx", "application/pdf", TestFiles.Docx()) };

        Assert.Equal("Datasheet phải là file PDF", FirstError(request));
    }

    [Fact]
    public void Rejects_renamed_file_by_its_bytes()
    {
        var request = new UploadDatasheetRequest { File = TestFiles.Create("bao-cao.pdf", "application/pdf", TestFiles.Docx()) };

        Assert.Equal("File không phải PDF hợp lệ", FirstError(request));
    }
}
