using System;
using System.Collections.Generic;

namespace SmartLab.DAL.Entities;

public partial class StockDisposal
{
    public Guid DisposalId { get; set; }

    public string DisposalCode { get; set; } = null!;

    public Guid RoomId { get; set; }

    public string Reason { get; set; } = null!;

    public string? Note { get; set; }

    public string Status { get; set; } = null!;

    public Guid CreatedBy { get; set; }

    public DateTime CreatedAt { get; set; }

    public Guid? ReviewedBy { get; set; }

    public DateTime? ReviewedAt { get; set; }

    public string? ReviewNote { get; set; }

    public DateTime? UpdatedAt { get; set; }

    public virtual User CreatedByNavigation { get; set; } = null!;

    public virtual User? ReviewedByNavigation { get; set; }

    public virtual LabRoom Room { get; set; } = null!;

    public virtual ICollection<StockDisposalItem> StockDisposalItems { get; set; } = new List<StockDisposalItem>();
}
