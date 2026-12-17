using System;
using System.Collections.Generic;

namespace SmartLab.DAL.Entities;

public partial class Component
{
    public Guid ComponentId { get; set; }

    public Guid CategoryId { get; set; }

    public string ComponentCode { get; set; } = null!;

    public string ComponentName { get; set; } = null!;

    public string? Manufacturer { get; set; }

    public string? Description { get; set; }

    public string? DatasheetUrl { get; set; }

    public bool IsActive { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public string TrackingType { get; set; } = null!;

    public string? DatasheetStorageKey { get; set; }

    public int? MinStock { get; set; }

    public string Unit { get; set; } = null!;

    /// <summary>
    /// Short search code made from the name, like drug abbreviations (e.g. CBNDDA-DHT22); generated when the component is created, editable
    /// </summary>
    public string? ShortCode { get; set; }

    public virtual ICollection<BorrowItem> BorrowItems { get; set; } = new List<BorrowItem>();

    public virtual ComponentCategory Category { get; set; } = null!;

    public virtual ICollection<ComponentImage> ComponentImages { get; set; } = new List<ComponentImage>();

    public virtual ICollection<ComponentItem> ComponentItems { get; set; } = new List<ComponentItem>();

    public virtual ICollection<ComponentSpec> ComponentSpecs { get; set; } = new List<ComponentSpec>();

    public virtual ICollection<ComponentTutorial> ComponentTutorials { get; set; } = new List<ComponentTutorial>();

    public virtual ICollection<ConsumableStock> ConsumableStocks { get; set; } = new List<ConsumableStock>();

    public virtual ICollection<InventoryAuditCount> InventoryAuditCounts { get; set; } = new List<InventoryAuditCount>();

    public virtual ICollection<InventoryAuditExtra> InventoryAuditExtras { get; set; } = new List<InventoryAuditExtra>();

    public virtual ICollection<InventoryTransaction> InventoryTransactions { get; set; } = new List<InventoryTransaction>();

    public virtual ICollection<LabRoomComponent> LabRoomComponents { get; set; } = new List<LabRoomComponent>();

    public virtual ICollection<ProjectComponent> ProjectComponents { get; set; } = new List<ProjectComponent>();

    public virtual ICollection<StockDisposalItem> StockDisposalItems { get; set; } = new List<StockDisposalItem>();

    public virtual ICollection<StockReceiptItem> StockReceiptItems { get; set; } = new List<StockReceiptItem>();
}
