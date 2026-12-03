using Microsoft.AspNetCore.Http;
using SmartLab.BLL.Constants;

namespace SmartLab.BLL.DTOs.Borrowing;

/// <summary>multipart/form-data: file + photoType (Issue or Return). The photo shows the components and the student card.</summary>
public class UploadHandoverPhotoRequest
{
    public IFormFile File { get; set; } = null!;

    public string PhotoType { get; set; } = HandoverPhotoTypes.Issue;

    /// <summary>Return photos only: the approved return slip being received, so the AI checks only its lines.</summary>
    public Guid? ReturnSlipId { get; set; }

    /// <summary>Return photos only: true for the photo of a damaged unit, which the AI does not read.</summary>
    public bool SkipAi { get; set; }
}
