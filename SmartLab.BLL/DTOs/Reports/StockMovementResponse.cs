namespace SmartLab.BLL.DTOs.Reports;

public class StockMovementResponse
{
    public Guid ComponentId { get; set; }
    public string ComponentCode { get; set; } = null!;
    public string ComponentName { get; set; } = null!;
    public string Unit { get; set; } = null!;
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }

    /// <summary>Sum of all ledger changes before FromDate (only correct from when the ledger started).</summary>
    public int OpeningBalance { get; set; }

    public int TotalIn { get; set; }
    public int TotalOut { get; set; }

    /// <summary>OpeningBalance + TotalIn - TotalOut.</summary>
    public int ClosingBalance { get; set; }

    public List<StockMovementTypeResponse> Types { get; set; } = new();

    /// <summary>Từng dòng biến động theo thời gian kèm tồn lũy kế sau giao dịch (mới nhất trước).</summary>
    public List<StockMovementEntryResponse> Entries { get; set; } = new();
}

public class StockMovementEntryResponse
{
    public Guid TransactionId { get; set; }
    public DateTime CreatedAt { get; set; }
    public string Type { get; set; } = null!;
    public int QuantityChange { get; set; }
    public int BalanceAfter { get; set; }
    public string? CabinetCode { get; set; }
    public string? RoomName { get; set; }
    public Guid? ReceiptId { get; set; }
    public string? ReceiptCode { get; set; }
    public string? ItemCode { get; set; }
    public string? PerformedByName { get; set; }
    public string? Reason { get; set; }
}
