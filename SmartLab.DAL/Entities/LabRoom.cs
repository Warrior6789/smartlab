using System;
using System.Collections.Generic;

namespace SmartLab.DAL.Entities;

public partial class LabRoom
{
    public Guid RoomId { get; set; }

    public string RoomCode { get; set; } = null!;

    public string RoomName { get; set; } = null!;

    public string Status { get; set; } = null!;

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public virtual ICollection<BorrowRequest> BorrowRequests { get; set; } = new List<BorrowRequest>();

    public virtual ICollection<Course> Courses { get; set; } = new List<Course>();

    public virtual ICollection<InventoryAudit> InventoryAudits { get; set; } = new List<InventoryAudit>();

    public virtual ICollection<LabRoomComponent> LabRoomComponents { get; set; } = new List<LabRoomComponent>();

    public virtual ICollection<LabRoomStaff> LabRoomStaffs { get; set; } = new List<LabRoomStaff>();

    public virtual ICollection<StockDisposal> StockDisposals { get; set; } = new List<StockDisposal>();

    public virtual ICollection<StorageCabinet> StorageCabinets { get; set; } = new List<StorageCabinet>();
}
