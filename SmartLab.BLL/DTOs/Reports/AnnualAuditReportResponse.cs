namespace SmartLab.BLL.DTOs.Reports;

public class AnnualAuditReportResponse
{
    public int Year { get; set; }

    public Guid? RoomId { get; set; }

    public string Conclusion { get; set; } = "Failed";

    public int FailedCount { get; set; }

    public AnnualAuditThresholdsResponse Thresholds { get; set; } = new();

    public decimal AccuracyPct { get; set; }

    public int MatchedLines { get; set; }

    public int TotalCheckedLines { get; set; }

    public bool AccuracyPassed { get; set; }

    public decimal DiscrepancyValue { get; set; }

    public decimal TotalAuditedValue { get; set; }

    public decimal DiscrepancyValuePct { get; set; }

    public bool DiscrepancyPassed { get; set; }

    public decimal LostValue { get; set; }

    public decimal StockValueBaseline { get; set; }

    public decimal LossRatePct { get; set; }

    public bool LossRatePassed { get; set; }

    public int CompletedAudits { get; set; }

    public int PlannedAudits { get; set; }

    public decimal ScheduleCompliancePct { get; set; }

    public bool SchedulePassed { get; set; }

    public List<AnnualAuditRoundResponse> Rounds { get; set; } = new();

    public List<AnnualAuditDiscrepancyComponentResponse> TopDiscrepancies { get; set; } = new();
}

public class AnnualAuditThresholdsResponse
{
    public int TargetAccuracyPct { get; set; } = 95;

    public int MaxDiscrepancyValuePct { get; set; } = 2;

    public int MaxLossRatePct { get; set; } = 1;

    public int PlannedAuditsPerYear { get; set; } = 4;
}

public class AnnualAuditRoundResponse
{
    public Guid AuditId { get; set; }

    public DateTime AuditDate { get; set; }

    public string RoomCode { get; set; } = "";

    public string RoomName { get; set; } = "";

    public string Label { get; set; } = "";

    public int TotalChecked { get; set; }

    public int MatchedCount { get; set; }

    public decimal AccuracyPct { get; set; }

    public decimal DiscrepancyValue { get; set; }
}

public class AnnualAuditDiscrepancyComponentResponse
{
    public Guid ComponentId { get; set; }

    public string ComponentCode { get; set; } = "";

    public string ComponentName { get; set; } = "";

    public string TrackingType { get; set; } = "";

    public int MismatchCount { get; set; }

    public int TotalShortageQty { get; set; }

    public int TotalSurplusQty { get; set; }

    public decimal TotalDiscrepancyValue { get; set; }
}
