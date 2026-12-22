using SmartLab.BLL.DTOs.IssueReports;
using SmartLab.DAL.Entities;

namespace SmartLab.BLL.Mappings.IssueReports;

public static class IssueReportMappings
{
    public static IssueReportListItemResponse ToListItemResponse(IssueReport report)
    {
        ComponentItem? item = report.ComponentItem;
        Component? component = item?.Component;
        StorageCabinet? cabinet = item?.Cabinet;
        LabRoom? room = cabinet?.Room;
        BorrowRequest? borrowRequest = report.BorrowItem?.BorrowRequest;

        return new IssueReportListItemResponse
        {
            IssueReportId = report.IssueReportId,
            IssueType = report.IssueType,
            Description = report.Description,
            ImageUrl = report.ImageUrl,
            Status = report.Status,
            CreatedAt = report.CreatedAt,
            ResolvedAt = report.ResolvedAt,
            ComponentItemId = report.ComponentItemId,
            ItemCode = item?.ItemCode,
            ItemStatus = item?.Status,
            ComponentId = item?.ComponentId,
            ComponentCode = component?.ShortCode ?? component?.ComponentCode,
            ComponentName = component?.ComponentName,
            RoomId = room?.RoomId,
            RoomCode = room?.RoomCode,
            BorrowRequestId = borrowRequest?.BorrowRequestId,
            BorrowRequestCode = borrowRequest?.RequestCode,
            RequesterFullName = borrowRequest?.Requester?.FullName,
            RequesterStudentCode = borrowRequest?.Requester?.StudentProfile?.StudentCode,
            ReportedById = report.ReportedBy,
            ReportedBy = ToActorResponse(report.ReportedByNavigation),
        };
    }

    public static IssueReportDetailResponse ToDetailResponse(IssueReport report)
    {
        IssueReportListItemResponse listItem = ToListItemResponse(report);

        return new IssueReportDetailResponse
        {
            IssueReportId = listItem.IssueReportId,
            IssueType = listItem.IssueType,
            Description = listItem.Description,
            ImageUrl = listItem.ImageUrl,
            Status = listItem.Status,
            CreatedAt = listItem.CreatedAt,
            ResolvedAt = listItem.ResolvedAt,
            ComponentItemId = listItem.ComponentItemId,
            ItemCode = listItem.ItemCode,
            ItemStatus = listItem.ItemStatus,
            ComponentId = listItem.ComponentId,
            ComponentCode = listItem.ComponentCode,
            ComponentName = listItem.ComponentName,
            RoomId = listItem.RoomId,
            RoomCode = listItem.RoomCode,
            BorrowRequestId = listItem.BorrowRequestId,
            BorrowRequestCode = listItem.BorrowRequestCode,
            RequesterFullName = listItem.RequesterFullName,
            RequesterStudentCode = listItem.RequesterStudentCode,
            ReportedById = listItem.ReportedById,
            ReportedBy = listItem.ReportedBy,
            BorrowItemId = report.BorrowItemId,
            ResolvedById = report.ResolvedBy,
            ResolvedBy = ToActorResponse(report.ResolvedByNavigation),
            Item = ToItemResponse(report.ComponentItem),
            BorrowContext = ToBorrowContextResponse(report.BorrowItem),
        };
    }

    public static IssueReportActorResponse? ToActorResponse(User? user)
        => user is null
            ? null
            : new IssueReportActorResponse
            {
                UserId = user.UserId,
                FullName = user.FullName,
            };

    public static IssueReportItemResponse? ToItemResponse(ComponentItem? item)
    {
        if (item is null)
            return null;

        Component? component = item.Component;
        StorageCabinet? cabinet = item.Cabinet;
        LabRoom? room = cabinet?.Room;

        return new IssueReportItemResponse
        {
            ComponentItemId = item.ItemId,
            ItemCode = item.ItemCode,
            SerialNumber = item.SerialNumber,
            Status = item.Status,
            Condition = item.Condition,
            ComponentId = item.ComponentId,
            ComponentCode = component?.ShortCode ?? component?.ComponentCode,
            ComponentName = component?.ComponentName,
            CabinetId = item.CabinetId,
            CabinetCode = cabinet?.CabinetCode,
            CabinetName = cabinet?.CabinetName,
            CabinetLocation = cabinet?.Location,
            RoomId = room?.RoomId,
            RoomCode = room?.RoomCode,
            RoomName = room?.RoomName,
            EstimatedValue = item.PurchasePrice is > 0
                ? item.PurchasePrice
                : (item.ReceiptItem?.UnitPrice is > 0 ? item.ReceiptItem.UnitPrice : null),
        };
    }

    public static IssueReportBorrowContextResponse? ToBorrowContextResponse(BorrowItem? borrowItem)
    {
        if (borrowItem is null)
            return null;

        BorrowRequest? request = borrowItem.BorrowRequest;
        User? requester = request?.Requester;
        Class? @class = request?.Class;

        return new IssueReportBorrowContextResponse
        {
            BorrowItemId = borrowItem.BorrowItemId,
            BorrowItemStatus = borrowItem.Status,
            IssuedAt = borrowItem.IssuedAt,
            ReturnedAt = borrowItem.ReturnedAt,
            BorrowRequestId = borrowItem.BorrowRequestId,
            BorrowRequestCode = request?.RequestCode,
            RequesterId = request?.RequesterId,
            RequesterFullName = requester?.FullName,
            RequesterStudentCode = requester?.StudentProfile?.StudentCode,
            ClassId = request?.ClassId,
            ClassCode = @class?.ClassCode,
            InstructorName = @class?.Instructor?.User?.FullName,
            RoomId = request?.RoomId,
            RoomCode = request?.Room?.RoomCode,
        };
    }
}