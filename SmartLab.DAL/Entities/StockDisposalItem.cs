using System;
using System.Collections.Generic;

namespace SmartLab.DAL.Entities;

public partial class StockDisposalItem
{
    public Guid DisposalItemId { get; set; }

    public Guid DisposalId { get; set; }

    public Guid ComponentId { get; set; }

    public Guid CabinetId { get; set; }

    public Guid? ItemId { get; set; }

    public int Quantity { get; set; }

    public string? Note { get; set; }

    public virtual StorageCabinet Cabinet { get; set; } = null!;

    public virtual Component Component { get; set; } = null!;

    public virtual StockDisposal Disposal { get; set; } = null!;

    public virtual ComponentItem? Item { get; set; }
}
