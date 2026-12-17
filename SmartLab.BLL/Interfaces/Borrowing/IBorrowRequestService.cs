using SmartLab.BLL.Common;
using SmartLab.BLL.DTOs.Borrowing;

namespace SmartLab.BLL.Interfaces.Borrowing;

public interface IBorrowRequestService
{
    Task<PagedResult<BorrowRequestResponse>> GetMyRequestsAsync(
        BorrowRequestQueryParams query, PageParams paging, CancellationToken ct = default);

    /// <summary>Requests of the classes the lecturer teaches (Admin: all), to follow how their students borrow.</summary>
    Task<PagedResult<BorrowRequestResponse>> GetTeachingRequestsAsync(
        BorrowRequestQueryParams query, PageParams paging, CancellationToken ct = default);

    Task<PagedResult<BorrowRequestResponse>> GetRequestsAsync(
        BorrowRequestQueryParams query, PageParams paging, CancellationToken ct = default);

    /// <summary>
    /// Open requests (approved to on loan) matching the search that belong to labs the caller does not staff, so a student
    /// who came to the wrong lab is sent to the right one. Empty for Admin, who already sees every lab.
    /// </summary>
    Task<List<OtherLabRequestResponse>> FindInOtherLabsAsync(string? search, CancellationToken ct = default);

    Task<BorrowRequestDetailResponse> GetRequestByIdAsync(Guid borrowRequestId, CancellationToken ct = default);

    Task<StudentCardReadResponse> ReadStudentCardAsync(ReadStudentCardRequest request, CancellationToken ct = default);

    /// <summary>
    /// Removes a handover photo that was not used: an issue photo while the request is still Ready, a return photo no
    /// returned line or damage report points to. Its stored file is deleted too.
    /// </summary>
    Task DeletePhotoAsync(Guid borrowRequestId, Guid photoId, CancellationToken ct = default);

    Task<HandoverPhotoResponse> UploadPhotoAsync(
        Guid borrowRequestId, UploadHandoverPhotoRequest request, CancellationToken ct = default);

    Task<BorrowRequestDetailResponse> IssueAsync(
        Guid borrowRequestId, IssueBorrowRequest request, CancellationToken ct = default);

    Task<BorrowRequestDetailResponse> ReturnAsync(
        Guid borrowRequestId, ReturnBorrowRequest request, CancellationToken ct = default);

    /// <summary>
    /// Closes all remaining issued items on an active/overdue request as Lost when the borrower reports them lost
    /// or cannot be contacted. Does not require a handover photo.
    /// </summary>
    Task<BorrowRequestDetailResponse> CloseAsLostAsync(
        Guid borrowRequestId, CloseBorrowLostRequest request, CancellationToken ct = default);

    /// <summary>
    /// Closes the line of a lent unit that lab staff found broken, burnt or lost, with a Confirmed issue report, and adds
    /// a replacement line when asked for and the lab has a free unit.
    /// </summary>
    Task<RecordLoanIssueResult> RecordLoanIssueAsync(RecordLoanIssueCommand command, CancellationToken ct = default);

    Task<BorrowRequestDetailResponse> IssueReplacementAsync(
        Guid borrowRequestId, IssueReplacementRequest request, CancellationToken ct = default);

    Task<BorrowRequestDetailResponse> CancelReplacementAsync(
        Guid borrowRequestId, CancelReplacementRequest request, CancellationToken ct = default);

    /// <summary>
    /// The pickup lab checked the goods and picks the day to come, from today to the due date (today when none is sent):
    /// Approved becomes Ready and the student is told.
    /// </summary>
    Task<BorrowRequestDetailResponse> LabAcceptAsync(
        Guid borrowRequestId, LabAcceptRequest request, CancellationToken ct = default);

    /// <summary>The lab moves the pickup day of a Ready request; the student is told.</summary>
    Task<BorrowRequestDetailResponse> ChangePickupDateAsync(
        Guid borrowRequestId, ChangePickupDateRequest request, CancellationToken ct = default);

    Task<BorrowRequestDetailResponse> CancelAsync(
        Guid borrowRequestId, CancelBorrowRequest request, CancellationToken ct = default);
}
