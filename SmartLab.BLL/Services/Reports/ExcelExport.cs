using ClosedXML.Excel;
using SmartLab.BLL.DTOs.Common;
using SmartLab.BLL.DTOs.Inventory;
using SmartLab.BLL.DTOs.Reports;

namespace SmartLab.BLL.Services.Reports;

internal static class ExcelExport
{
    private const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public static ExportFileResponse BuildStockSummary(IReadOnlyList<StockSummaryResponse> rows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("TonKho");

        var headers = new[]
        {
            "Mã linh kiện", "Tên linh kiện", "Danh mục", "Loại quản lý", "Đơn vị",
            "Sẵn sàng", "Đang mượn", "Mất/Thanh lý", "Tổng tồn hệ thống", "Tồn tối thiểu", "Cảnh báo thiếu"
        };
        WriteHeader(sheet, headers);

        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var row = i + 2;
            sheet.Cell(row, 1).Value = r.ComponentCode;
            sheet.Cell(row, 2).Value = r.ComponentName;
            sheet.Cell(row, 3).Value = r.CategoryName;
            sheet.Cell(row, 4).Value = TrackingTypeVi(r.TrackingType);
            sheet.Cell(row, 5).Value = r.Unit;
            sheet.Cell(row, 6).Value = r.Available;
            sheet.Cell(row, 7).Value = r.Borrowed;
            sheet.Cell(row, 8).Value = r.LostOrRetired;
            sheet.Cell(row, 9).Value = r.SystemQuantity;
            sheet.Cell(row, 10).Value = r.MinStock.HasValue ? r.MinStock.Value : "";
            sheet.Cell(row, 11).Value = r.IsLowStock ? "Thiếu hàng" : "Bình thường";
        }

        ApplyTableBorders(sheet, 1, rows.Count + 1, headers.Length);
        FinalizeSheet(sheet, headers.Length);
        return ToResponse(workbook, $"BaoCao_TonKho_{DateTime.UtcNow:yyyyMMdd_HHmm}.xlsx");
    }

    public static ExportFileResponse BuildInOutBalance(InOutBalanceReportResponse report, bool includeMoney)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("XuatNhapTon");

        sheet.Cell(1, 1).Value = "BÁO CÁO XUẤT - NHẬP - TỒN KHO";
        sheet.Cell(1, 1).Style.Font.Bold = true;
        sheet.Cell(2, 1).Value = $"Từ ngày: {report.FromDate:yyyy-MM-dd}  Đến ngày: {report.ToDate:yyyy-MM-dd}";
        sheet.Cell(3, 1).Value =
            $"Tồn đầu kỳ: {report.TotalOpeningQty} | Nhập trong kỳ: {report.TotalInQty} | Xuất trong kỳ: {report.TotalOutQty} | Tồn cuối kỳ: {report.TotalClosingQty}"
            + (includeMoney && report.TotalClosingValue.HasValue ? $" | Giá trị cuối kỳ: {report.TotalClosingValue.Value:N0} đ" : "");

        var headers = includeMoney
            ? new[] { "Mã linh kiện", "Tên linh kiện", "Danh mục", "Đơn vị", "Tồn đầu kỳ", "Nhập trong kỳ", "Xuất trong kỳ", "Tồn cuối kỳ", "Đơn giá", "Giá trị cuối kỳ" }
            : new[] { "Mã linh kiện", "Tên linh kiện", "Danh mục", "Đơn vị", "Tồn đầu kỳ", "Nhập trong kỳ", "Xuất trong kỳ", "Tồn cuối kỳ" };
        WriteHeader(sheet, headers, 5);

        var rows = report.Items.Items;
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var row = i + 6;
            sheet.Cell(row, 1).Value = r.ComponentCode;
            sheet.Cell(row, 2).Value = r.ComponentName;
            sheet.Cell(row, 3).Value = r.CategoryName ?? "";
            sheet.Cell(row, 4).Value = r.Unit;
            sheet.Cell(row, 5).Value = r.OpeningQty;
            sheet.Cell(row, 6).Value = r.InQty;
            sheet.Cell(row, 7).Value = r.OutQty;
            sheet.Cell(row, 8).Value = r.ClosingQty;
            if (includeMoney)
            {
                sheet.Cell(row, 9).Value = r.UnitPrice.HasValue ? (double)r.UnitPrice.Value : 0;
                sheet.Cell(row, 9).Style.NumberFormat.Format = "#,##0";
                sheet.Cell(row, 10).Value = r.ClosingValue.HasValue ? (double)r.ClosingValue.Value : 0;
                sheet.Cell(row, 10).Style.NumberFormat.Format = "#,##0";
            }
        }

        var lastRow = rows.Count + 5;
        if (rows.Count > 0)
        {
            var totalRow = lastRow + 1;
            sheet.Cell(totalRow, 2).Value = "TỔNG CỘNG";
            sheet.Cell(totalRow, 5).FormulaA1 = $"SUM(E6:E{lastRow})";
            sheet.Cell(totalRow, 6).FormulaA1 = $"SUM(F6:F{lastRow})";
            sheet.Cell(totalRow, 7).FormulaA1 = $"SUM(G6:G{lastRow})";
            sheet.Cell(totalRow, 8).FormulaA1 = $"SUM(H6:H{lastRow})";
            for (var c = 5; c <= 8; c++)
                sheet.Cell(totalRow, c).Style.NumberFormat.Format = "#,##0";
            if (includeMoney)
            {
                sheet.Cell(totalRow, 10).FormulaA1 = $"SUM(J6:J{lastRow})";
                sheet.Cell(totalRow, 10).Style.NumberFormat.Format = "#,##0";
            }
            var totalRange = sheet.Range(totalRow, 1, totalRow, headers.Length);
            totalRange.Style.Font.Bold = true;
            totalRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#E2E8F0");
            lastRow = totalRow;
        }

        ApplyTableBorders(sheet, 5, lastRow, headers.Length);
        FinalizeSheet(sheet, headers.Length);
        return ToResponse(workbook, $"BaoCao_XuatNhapTon_{DateTime.UtcNow:yyyyMMdd_HHmm}.xlsx");
    }

    public static ExportFileResponse BuildLosses(LossReportResponse report)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("HaoHut");

        sheet.Cell(1, 1).Value = "BÁO CÁO HAO HỤT - MẤT - THANH LÝ";
        sheet.Cell(1, 1).Style.Font.Bold = true;
        sheet.Cell(2, 1).Value = $"Từ ngày: {report.FromDate:yyyy-MM-dd}  Đến ngày: {report.ToDate:yyyy-MM-dd}";
        sheet.Cell(3, 1).Value = $"Tổng mất (con): {report.LostUnits} | Tổng thanh lý (con): {report.RetiredUnits} | Điều chỉnh giảm (vật tư): {report.AdjustedOutQuantity} | Tổng giá trị: {report.TotalValue:N0}";

        var headers = new[]
        {
            "Mã linh kiện", "Tên linh kiện", "Loại quản lý",
            "Số lượng mất (con)", "Số lượng thanh lý (con)", "Điều chỉnh giảm (vật tư)", "Giá trị hao hụt"
        };
        WriteHeader(sheet, headers, 5);

        for (var i = 0; i < report.Items.Count; i++)
        {
            var item = report.Items[i];
            var row = i + 6;
            sheet.Cell(row, 1).Value = item.ComponentCode;
            sheet.Cell(row, 2).Value = item.ComponentName;
            sheet.Cell(row, 3).Value = TrackingTypeVi(item.TrackingType);
            sheet.Cell(row, 4).Value = item.LostUnits;
            sheet.Cell(row, 5).Value = item.RetiredUnits;
            sheet.Cell(row, 6).Value = item.AdjustedOutQuantity;
            sheet.Cell(row, 7).Value = item.Value;
        }

        ApplyTableBorders(sheet, 5, report.Items.Count + 5, headers.Length);
        FinalizeSheet(sheet, headers.Length);
        return ToResponse(workbook, $"BaoCao_HaoHut_{DateTime.UtcNow:yyyyMMdd_HHmm}.xlsx");
    }

    public static ExportFileResponse BuildOverdueBorrows(IReadOnlyList<OverdueBorrowResponse> rows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("QuaHan");

        var headers = new[]
        {
            "Mã đơn", "Người mượn", "MSSV / Username", "Lớp", "Đề tài",
            "Phòng lab", "Hạn trả", "Số ngày trễ", "Linh kiện chưa trả"
        };
        WriteHeader(sheet, headers);

        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var row = i + 2;
            var itemsText = string.Join("; ", r.OutstandingItems.Select(x =>
                x.ItemCode != null
                    ? $"{x.ComponentCode} ({x.ItemCode})"
                    : $"{x.ComponentCode} x{x.Quantity}"));

            sheet.Cell(row, 1).Value = r.RequestCode;
            sheet.Cell(row, 2).Value = r.RequesterName;
            sheet.Cell(row, 3).Value = r.RequesterUsername;
            sheet.Cell(row, 4).Value = r.ClassCode ?? "";
            sheet.Cell(row, 5).Value = r.ProjectTitle ?? "";
            sheet.Cell(row, 6).Value = r.RoomCode;
            sheet.Cell(row, 7).Value = r.DueDate.AddHours(7).ToString("dd/MM/yyyy");
            sheet.Cell(row, 8).Value = r.DaysOverdue;
            sheet.Cell(row, 9).Value = itemsText;
        }

        ApplyTableBorders(sheet, 1, rows.Count + 1, headers.Length);
        FinalizeSheet(sheet, headers.Length);
        return ToResponse(workbook, $"BaoCao_QuaHan_{DateTime.UtcNow:yyyyMMdd_HHmm}.xlsx");
    }

    public static ExportFileResponse BuildInventoryAudit(InventoryAuditDetailResponse audit)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("KiemKe");
        sheet.Style.Font.FontName = "Times New Roman";
        sheet.Style.Font.FontSize = 11;

        var vnTz = TimeZoneInfo.FindSystemTimeZoneById(
            OperatingSystem.IsWindows() ? "SE Asia Standard Time" : "Asia/Ho_Chi_Minh");
        var auditLocal = TimeZoneInfo.ConvertTimeFromUtc(
            DateTime.SpecifyKind(audit.AuditDate, DateTimeKind.Utc), vnTz);

        const int totalCols = 9;
        sheet.Range(1, 1, 1, totalCols).Merge().Value = "Đơn vị: SmartLabKit";
        sheet.Cell(1, 1).Style.Font.Bold = true;

        var titleRange = sheet.Range(3, 1, 3, totalCols).Merge();
        titleRange.Value = "BIÊN BẢN KIỂM KÊ KHO";
        titleRange.Style.Font.Bold = true;
        titleRange.Style.Font.FontSize = 15;
        titleRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        var dateLine = sheet.Range(4, 1, 4, totalCols).Merge();
        dateLine.Value = $"Ngày {auditLocal:dd} tháng {auditLocal:MM} năm {auditLocal:yyyy}";
        dateLine.Style.Font.Italic = true;
        dateLine.Style.Font.Bold = true;
        dateLine.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        var scopeLabel = !string.IsNullOrEmpty(audit.CabinetCode)
            ? $"Tủ {audit.CabinetCode} - {audit.CabinetName}"
            : $"Nhóm hàng: {(string.IsNullOrWhiteSpace(audit.TrackingType) ? "Tất cả" : TrackingTypeVi(audit.TrackingType))}";
        var statusLabel = audit.Status switch
        {
            "Completed" => "Đã duyệt hoàn tất",
            "Submitted" => "Chờ duyệt",
            _ => "Đang kiểm kê",
        };

        sheet.Range(6, 1, 6, 5).Merge().Value = $"- Phòng Lab: {audit.RoomCode} ({scopeLabel})";
        sheet.Range(6, 6, 6, totalCols).Merge().Value = $"Trạng thái: {statusLabel}";
        sheet.Range(7, 1, 7, 5).Merge().Value = $"- Người kiểm kê: {audit.AuditorName ?? "—"}";
        sheet.Range(7, 6, 7, totalCols).Merge().Value = $"Người duyệt: {audit.ReviewedByName ?? "—"}";
        sheet.Range(8, 1, 8, totalCols).Merge().Value = $"- Ghi chú: {(string.IsNullOrWhiteSpace(audit.Note) ? "—" : audit.Note)}";

        const int headerRow = 10;
        var headers = new[] { "STT", "Tên linh kiện", "Mã linh kiện", "Đơn vị", "Trong kho", "Thực tế", "Lệch", "Đơn giá", "Giá trị lệch" };
        for (var c = 1; c <= totalCols; c++)
            sheet.Cell(headerRow, c).Value = headers[c - 1];

        var headerRange = sheet.Range(headerRow, 1, headerRow, totalCols);
        headerRange.Style.Font.Bold = true;
        headerRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#F8FAFC");
        headerRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        headerRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        headerRange.Style.Alignment.WrapText = true;
        sheet.Row(headerRow).Height = 26;

        var currentRow = headerRow + 1;
        var stt = 1;
        var totalSys = 0;
        var totalCounted = 0;
        var totalDiff = 0;
        decimal totalDiffVal = 0;
        var hasAnyDiffVal = false;

        if (audit.SubmittedCounts.Count > 0)
        {
            foreach (var c in audit.SubmittedCounts)
            {
                sheet.Cell(currentRow, 1).Value = stt++;
                sheet.Cell(currentRow, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                sheet.Cell(currentRow, 2).Value = c.ComponentName;
                sheet.Cell(currentRow, 2).Style.Alignment.WrapText = true;
                sheet.Cell(currentRow, 3).Value = c.ComponentCode;
                sheet.Cell(currentRow, 3).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                sheet.Cell(currentRow, 4).Value = c.Unit;
                sheet.Cell(currentRow, 4).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                sheet.Cell(currentRow, 5).Value = c.SystemQuantity;
                sheet.Cell(currentRow, 5).Style.NumberFormat.Format = "#,##0";
                sheet.Cell(currentRow, 6).Value = c.CountedQuantity;
                sheet.Cell(currentRow, 6).Style.NumberFormat.Format = "#,##0";
                sheet.Cell(currentRow, 7).Value = c.Difference;
                sheet.Cell(currentRow, 7).Style.NumberFormat.Format = "+#,##0;-#,##0;0";
                if (c.UnitPrice.HasValue)
                {
                    sheet.Cell(currentRow, 8).Value = c.UnitPrice.Value;
                    sheet.Cell(currentRow, 8).Style.NumberFormat.Format = "#,##0";
                }
                else
                {
                    sheet.Cell(currentRow, 8).Value = "—";
                    sheet.Cell(currentRow, 8).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                }
                if (c.DifferenceValue.HasValue)
                {
                    sheet.Cell(currentRow, 9).Value = c.DifferenceValue.Value;
                    sheet.Cell(currentRow, 9).Style.NumberFormat.Format = "+#,##0;-#,##0;0";
                    totalDiffVal += c.DifferenceValue.Value;
                    hasAnyDiffVal = true;
                }
                else
                {
                    sheet.Cell(currentRow, 9).Value = "—";
                    sheet.Cell(currentRow, 9).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
                }
                totalSys += c.SystemQuantity;
                totalCounted += c.CountedQuantity;
                totalDiff += c.Difference;
                currentRow++;
            }
        }
        else if (audit.Differences.Count > 0)
        {
            foreach (var d in audit.Differences)
            {
                sheet.Cell(currentRow, 1).Value = stt++;
                sheet.Cell(currentRow, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                sheet.Cell(currentRow, 2).Value = d.ComponentName;
                sheet.Cell(currentRow, 2).Style.Alignment.WrapText = true;
                sheet.Cell(currentRow, 3).Value = d.ItemCode ?? d.ComponentCode;
                sheet.Cell(currentRow, 3).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                sheet.Cell(currentRow, 4).Value = "—";
                sheet.Cell(currentRow, 4).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                sheet.Cell(currentRow, 5).Value = "—";
                sheet.Cell(currentRow, 6).Value = "—";
                sheet.Cell(currentRow, 7).Value = d.QuantityChange;
                sheet.Cell(currentRow, 7).Style.NumberFormat.Format = "+#,##0;-#,##0;0";
                sheet.Cell(currentRow, 8).Value = "—";
                sheet.Cell(currentRow, 9).Value = "—";
                totalDiff += d.QuantityChange;
                currentRow++;
            }
        }

        sheet.Cell(currentRow, 2).Value = "Cộng";
        sheet.Cell(currentRow, 2).Style.Font.Bold = true;
        sheet.Cell(currentRow, 2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        sheet.Cell(currentRow, 5).Value = totalSys;
        sheet.Cell(currentRow, 5).Style.Font.Bold = true;
        sheet.Cell(currentRow, 5).Style.NumberFormat.Format = "#,##0";
        sheet.Cell(currentRow, 6).Value = totalCounted;
        sheet.Cell(currentRow, 6).Style.Font.Bold = true;
        sheet.Cell(currentRow, 6).Style.NumberFormat.Format = "#,##0";
        sheet.Cell(currentRow, 7).Value = totalDiff;
        sheet.Cell(currentRow, 7).Style.Font.Bold = true;
        sheet.Cell(currentRow, 7).Style.NumberFormat.Format = "+#,##0;-#,##0;0";
        if (hasAnyDiffVal)
        {
            sheet.Cell(currentRow, 9).Value = totalDiffVal;
            sheet.Cell(currentRow, 9).Style.Font.Bold = true;
            sheet.Cell(currentRow, 9).Style.NumberFormat.Format = "+#,##0;-#,##0;0";
        }

        var tableRange = sheet.Range(headerRow, 1, currentRow, totalCols);
        tableRange.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        tableRange.Style.Border.OutsideBorderColor = XLColor.Black;
        tableRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        tableRange.Style.Border.InsideBorderColor = XLColor.Black;

        currentRow += 2;
        sheet.Cell(currentRow, 2).Value = "Người kiểm kê";
        sheet.Cell(currentRow, 5).Value = "Đại diện phòng Lab";
        sheet.Cell(currentRow, 8).Value = "Quản lý kho duyệt";
        sheet.Range(currentRow, 1, currentRow, totalCols).Style.Font.Bold = true;
        sheet.Cell(currentRow + 1, 2).Value = "(Ký, ghi rõ họ tên)";
        sheet.Cell(currentRow + 1, 5).Value = "(Ký, ghi rõ họ tên)";
        sheet.Cell(currentRow + 1, 8).Value = "(Ký, ghi rõ họ tên)";
        sheet.Range(currentRow + 1, 1, currentRow + 1, totalCols).Style.Font.Italic = true;
        sheet.Cell(currentRow + 4, 2).Value = audit.AuditorName ?? "";
        sheet.Cell(currentRow + 4, 8).Value = audit.ReviewedByName ?? "";

        sheet.Column(1).Width = 6;
        sheet.Column(2).Width = 34;
        sheet.Column(3).Width = 15;
        sheet.Column(4).Width = 10;
        sheet.Column(5).Width = 12;
        sheet.Column(6).Width = 12;
        sheet.Column(7).Width = 10;
        sheet.Column(8).Width = 14;
        sheet.Column(9).Width = 15;

        if (audit.MissingItems.Count > 0)
        {
            var missingSheet = workbook.Worksheets.Add("ChiTietBaoThieu");
            missingSheet.Style.Font.FontName = "Times New Roman";
            missingSheet.Style.Font.FontSize = 11;
            var mHeaders = new[] { "STT", "Mã linh kiện", "Tên linh kiện", "Mã con", "Serial", "Đơn giá", "Trạng thái" };
            for (var c = 1; c <= mHeaders.Length; c++)
                missingSheet.Cell(1, c).Value = mHeaders[c - 1];
            var mhRange = missingSheet.Range(1, 1, 1, mHeaders.Length);
            mhRange.Style.Font.Bold = true;
            mhRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#F8FAFC");
            mhRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            for (var i = 0; i < audit.MissingItems.Count; i++)
            {
                var m = audit.MissingItems[i];
                var r = i + 2;
                missingSheet.Cell(r, 1).Value = i + 1;
                missingSheet.Cell(r, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                missingSheet.Cell(r, 2).Value = m.ComponentCode;
                missingSheet.Cell(r, 3).Value = m.ComponentName;
                missingSheet.Cell(r, 4).Value = m.ItemCode;
                missingSheet.Cell(r, 5).Value = m.SerialNumber ?? "—";
                if (m.UnitPrice.HasValue)
                {
                    missingSheet.Cell(r, 6).Value = m.UnitPrice.Value;
                    missingSheet.Cell(r, 6).Style.NumberFormat.Format = "#,##0";
                }
                else
                {
                    missingSheet.Cell(r, 6).Value = "—";
                }
                missingSheet.Cell(r, 7).Value = m.Status;
            }
            var mTable = missingSheet.Range(1, 1, audit.MissingItems.Count + 1, mHeaders.Length);
            mTable.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            mTable.Style.Border.OutsideBorderColor = XLColor.Black;
            mTable.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
            mTable.Style.Border.InsideBorderColor = XLColor.Black;
            missingSheet.Columns().AdjustToContents(10, 42);
        }

        return ToResponse(workbook, $"BienBan_KiemKe_{audit.CabinetCode ?? audit.RoomCode}_{audit.AuditDate:yyyyMMdd}.xlsx");
    }

    public static ExportFileResponse BuildStockDisposal(StockDisposalDetailResponse disposal)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("XuatHuy");
        sheet.Style.Font.FontName = "Times New Roman";
        sheet.Style.Font.FontSize = 11;

        var vnTz = TimeZoneInfo.FindSystemTimeZoneById(
            OperatingSystem.IsWindows() ? "SE Asia Standard Time" : "Asia/Ho_Chi_Minh");
        var createdLocal = TimeZoneInfo.ConvertTimeFromUtc(
            DateTime.SpecifyKind(disposal.CreatedAt, DateTimeKind.Utc), vnTz);

        const int totalCols = 9;
        sheet.Range(1, 1, 1, totalCols).Merge().Value = "Đơn vị: SmartLabKit";
        sheet.Cell(1, 1).Style.Font.Bold = true;

        var titleRange = sheet.Range(3, 1, 3, totalCols).Merge();
        titleRange.Value = "BIÊN BẢN XUẤT HỦY / THANH LÝ";
        titleRange.Style.Font.Bold = true;
        titleRange.Style.Font.FontSize = 15;
        titleRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        var dateLine = sheet.Range(4, 1, 4, totalCols).Merge();
        dateLine.Value = $"Ngày {createdLocal:dd} tháng {createdLocal:MM} năm {createdLocal:yyyy}";
        dateLine.Style.Font.Italic = true;
        dateLine.Style.Font.Bold = true;
        dateLine.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        var codeLine = sheet.Range(5, 1, 5, totalCols).Merge();
        codeLine.Value = $"Số: {disposal.DisposalCode}";
        codeLine.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        var statusLabel = disposal.Status == "Cancelled" ? "Đã hủy" : disposal.Status == "Completed" ? "Hoàn tất" : disposal.Status;
        sheet.Range(7, 1, 7, 5).Merge().Value = $"- Phòng Lab: {disposal.RoomCode} - {disposal.RoomName}";
        sheet.Range(7, 6, 7, totalCols).Merge().Value = $"Trạng thái: {statusLabel}";
        sheet.Range(8, 1, 8, 5).Merge().Value = $"- Người lập phiếu: {disposal.CreatedByName}";
        sheet.Range(8, 6, 8, totalCols).Merge().Value = $"Người duyệt: {disposal.ReviewedByName ?? "—"}";
        sheet.Range(9, 1, 9, totalCols).Merge().Value = $"- Lý do xuất hủy: {disposal.Reason}";

        const int headerRow = 11;
        var headers = new[] { "STT", "Tên linh kiện", "Mã linh kiện", "Loại", "Tủ", "Mã con / Serial", "SL", "Đơn giá", "Thành tiền" };
        for (var c = 1; c <= totalCols; c++)
            sheet.Cell(headerRow, c).Value = headers[c - 1];

        var headerRange = sheet.Range(headerRow, 1, headerRow, totalCols);
        headerRange.Style.Font.Bold = true;
        headerRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#F8FAFC");
        headerRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        headerRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        headerRange.Style.Alignment.WrapText = true;
        sheet.Row(headerRow).Height = 26;

        var currentRow = headerRow + 1;
        var totalQty = 0;
        decimal totalVal = 0;
        var hasAnyPrice = false;
        for (var i = 0; i < disposal.Items.Count; i++)
        {
            var item = disposal.Items[i];
            sheet.Cell(currentRow, 1).Value = i + 1;
            sheet.Cell(currentRow, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            sheet.Cell(currentRow, 2).Value = item.ComponentName;
            sheet.Cell(currentRow, 2).Style.Alignment.WrapText = true;
            sheet.Cell(currentRow, 3).Value = item.ComponentCode;
            sheet.Cell(currentRow, 3).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            sheet.Cell(currentRow, 4).Value = TrackingTypeVi(item.TrackingType);
            sheet.Cell(currentRow, 4).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            sheet.Cell(currentRow, 5).Value = item.CabinetCode;
            sheet.Cell(currentRow, 5).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            sheet.Cell(currentRow, 6).Value = !string.IsNullOrEmpty(item.ItemCode)
                ? (!string.IsNullOrEmpty(item.SerialNumber) ? $"{item.ItemCode} ({item.SerialNumber})" : item.ItemCode)
                : "—";
            sheet.Cell(currentRow, 7).Value = item.Quantity;
            sheet.Cell(currentRow, 7).Style.NumberFormat.Format = "#,##0";
            if (item.UnitPrice.HasValue)
            {
                var lineTotal = item.LineTotal ?? item.UnitPrice.Value * item.Quantity;
                sheet.Cell(currentRow, 8).Value = item.UnitPrice.Value;
                sheet.Cell(currentRow, 8).Style.NumberFormat.Format = "#,##0";
                sheet.Cell(currentRow, 9).Value = lineTotal;
                sheet.Cell(currentRow, 9).Style.NumberFormat.Format = "#,##0";
                totalVal += lineTotal;
                hasAnyPrice = true;
            }
            else
            {
                sheet.Cell(currentRow, 8).Value = "—";
                sheet.Cell(currentRow, 9).Value = "—";
            }
            totalQty += item.Quantity;
            currentRow++;
        }

        sheet.Cell(currentRow, 2).Value = "Cộng";
        sheet.Cell(currentRow, 2).Style.Font.Bold = true;
        sheet.Cell(currentRow, 2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        sheet.Cell(currentRow, 7).Value = totalQty;
        sheet.Cell(currentRow, 7).Style.Font.Bold = true;
        sheet.Cell(currentRow, 7).Style.NumberFormat.Format = "#,##0";
        if (hasAnyPrice)
        {
            sheet.Cell(currentRow, 9).Value = totalVal;
            sheet.Cell(currentRow, 9).Style.Font.Bold = true;
            sheet.Cell(currentRow, 9).Style.NumberFormat.Format = "#,##0";
        }

        var tableRange = sheet.Range(headerRow, 1, currentRow, totalCols);
        tableRange.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        tableRange.Style.Border.OutsideBorderColor = XLColor.Black;
        tableRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        tableRange.Style.Border.InsideBorderColor = XLColor.Black;

        currentRow += 2;
        sheet.Cell(currentRow, 2).Value = "Người lập phiếu";
        sheet.Cell(currentRow, 5).Value = "Đại diện phòng Lab";
        sheet.Cell(currentRow, 8).Value = "Thủ kho / Người duyệt";
        sheet.Range(currentRow, 1, currentRow, totalCols).Style.Font.Bold = true;
        sheet.Cell(currentRow + 1, 2).Value = "(Ký, ghi rõ họ tên)";
        sheet.Cell(currentRow + 1, 5).Value = "(Ký, ghi rõ họ tên)";
        sheet.Cell(currentRow + 1, 8).Value = "(Ký, ghi rõ họ tên)";
        sheet.Range(currentRow + 1, 1, currentRow + 1, totalCols).Style.Font.Italic = true;
        sheet.Cell(currentRow + 4, 2).Value = disposal.CreatedByName ?? "";
        sheet.Cell(currentRow + 4, 8).Value = disposal.ReviewedByName ?? "";

        sheet.Column(1).Width = 6;
        sheet.Column(2).Width = 34;
        sheet.Column(3).Width = 14;
        sheet.Column(4).Width = 13;
        sheet.Column(5).Width = 13;
        sheet.Column(6).Width = 22;
        sheet.Column(7).Width = 9;
        sheet.Column(8).Width = 14;
        sheet.Column(9).Width = 15;

        return ToResponse(workbook, $"BienBan_XuatHuy_{disposal.DisposalCode}.xlsx");
    }

    public static ExportFileResponse BuildStockReceipt(StockReceiptDetailResponse receipt)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("PhieuNhapKho");
        sheet.Style.Font.FontName = "Times New Roman";
        sheet.Style.Font.FontSize = 11;

        var vnTz = TimeZoneInfo.FindSystemTimeZoneById(
            OperatingSystem.IsWindows() ? "SE Asia Standard Time" : "Asia/Ho_Chi_Minh");
        var receivedLocal = TimeZoneInfo.ConvertTimeFromUtc(
            DateTime.SpecifyKind(receipt.ReceivedAt, DateTimeKind.Utc), vnTz);
        var invoiceLocal = receipt.InvoiceDate.HasValue
            ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(receipt.InvoiceDate.Value, DateTimeKind.Utc), vnTz)
            : (DateTime?)null;

        sheet.Range(1, 1, 1, 9).Merge().Value = "Đơn vị: SmartLabKit";
        sheet.Cell(1, 1).Style.Font.Bold = true;

        var titleRange = sheet.Range(3, 1, 3, 9).Merge();
        titleRange.Value = "PHIẾU NHẬP KHO";
        titleRange.Style.Font.Bold = true;
        titleRange.Style.Font.FontSize = 15;
        titleRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        var dateLine = sheet.Range(5, 1, 5, 9).Merge();
        dateLine.Value = $"Ngày {receivedLocal:dd} tháng {receivedLocal:MM} năm {receivedLocal:yyyy}";
        dateLine.Style.Font.Italic = true;
        dateLine.Style.Font.Bold = true;
        dateLine.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        var codeLine = sheet.Range(6, 1, 6, 9).Merge();
        codeLine.Value = $"Số: {receipt.ReceiptCode}";
        codeLine.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        var labsText = string.Join(", ", receipt.Items
            .Select(i => i.CabinetCode)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => System.Text.RegularExpressions.Regex.Replace(c, @"-T\d+$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            .Distinct());
        var statusText = receipt.Status == "Cancelled" ? "Đã hủy" : "Hoàn tất";
        var invoiceDateText = invoiceLocal.HasValue
            ? $"ngày {invoiceLocal.Value:dd} tháng {invoiceLocal.Value:MM} năm {invoiceLocal.Value:yyyy}"
            : "ngày ..... tháng ..... năm ........";

        sheet.Range(8, 1, 8, 9).Merge().Value = $"- Nhà cung cấp / Người giao: {receipt.SupplierName}";
        sheet.Range(9, 1, 9, 9).Merge().Value = $"- Theo hóa đơn số {(string.IsNullOrWhiteSpace(receipt.InvoiceNumber) ? "............." : receipt.InvoiceNumber)} {invoiceDateText}";
        sheet.Range(10, 1, 10, 5).Merge().Value = $"- Nhập tại lab: {(string.IsNullOrWhiteSpace(labsText) ? "—" : labsText)}";
        sheet.Range(10, 6, 10, 9).Merge().Value = $"Trạng thái: {statusText}";
        sheet.Range(11, 1, 11, 9).Merge().Value = $"- Ghi chú: {(string.IsNullOrWhiteSpace(receipt.Note) ? "—" : receipt.Note)}";

        const int h1 = 13;
        const int h2 = 14;
        const int h3 = 15;

        sheet.Range(h1, 1, h2, 1).Merge().Value = "STT";
        sheet.Range(h1, 2, h2, 2).Merge().Value = "Tên, nhãn hiệu, quy cách, phẩm chất linh kiện";
        sheet.Range(h1, 3, h2, 3).Merge().Value = "Mã số";
        sheet.Range(h1, 4, h2, 4).Merge().Value = "Đơn vị tính";
        sheet.Range(h1, 5, h2, 5).Merge().Value = "Tủ lưu trữ";
        sheet.Range(h1, 6, h1, 7).Merge().Value = "Số lượng";
        sheet.Cell(h2, 6).Value = "Theo chứng từ";
        sheet.Cell(h2, 7).Value = "Thực nhập";
        sheet.Range(h1, 8, h2, 8).Merge().Value = "Đơn giá";
        sheet.Range(h1, 9, h2, 9).Merge().Value = "Thành tiền";

        var colCodes = new[] { "A", "B", "C", "D", "E", "1", "2", "3", "4" };
        for (var c = 1; c <= 9; c++)
            sheet.Cell(h3, c).Value = colCodes[c - 1];

        var headerArea = sheet.Range(h1, 1, h3, 9);
        headerArea.Style.Font.Bold = true;
        headerArea.Style.Fill.BackgroundColor = XLColor.FromHtml("#F8FAFC");
        headerArea.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        headerArea.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        headerArea.Style.Alignment.WrapText = true;
        sheet.Row(h1).Height = 22;
        sheet.Row(h2).Height = 24;

        var currentRow = h3 + 1;
        var totalDocQty = 0;
        var totalQty = 0;
        foreach (var item in receipt.Items)
        {
            sheet.Cell(currentRow, 1).Value = item.LineNo;
            sheet.Cell(currentRow, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            sheet.Cell(currentRow, 2).Value = item.ComponentName;
            sheet.Cell(currentRow, 2).Style.Alignment.WrapText = true;
            sheet.Cell(currentRow, 3).Value = item.ComponentCode;
            sheet.Cell(currentRow, 3).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            sheet.Cell(currentRow, 4).Value = item.Unit;
            sheet.Cell(currentRow, 4).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            sheet.Cell(currentRow, 5).Value = item.CabinetCode;
            sheet.Cell(currentRow, 5).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            sheet.Cell(currentRow, 6).Value = item.DocumentQuantity;
            sheet.Cell(currentRow, 6).Style.NumberFormat.Format = "#,##0";
            sheet.Cell(currentRow, 7).Value = item.Quantity;
            sheet.Cell(currentRow, 7).Style.NumberFormat.Format = "#,##0";
            sheet.Cell(currentRow, 8).Value = item.UnitPrice;
            sheet.Cell(currentRow, 8).Style.NumberFormat.Format = "#,##0";
            sheet.Cell(currentRow, 9).Value = item.SubTotal;
            sheet.Cell(currentRow, 9).Style.NumberFormat.Format = "#,##0";
            totalDocQty += item.DocumentQuantity;
            totalQty += item.Quantity;
            currentRow++;
        }

        sheet.Cell(currentRow, 2).Value = "Cộng";
        sheet.Cell(currentRow, 2).Style.Font.Bold = true;
        sheet.Cell(currentRow, 2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        sheet.Cell(currentRow, 9).Value = receipt.TotalAmount;
        sheet.Cell(currentRow, 9).Style.Font.Bold = true;
        sheet.Cell(currentRow, 9).Style.NumberFormat.Format = "#,##0";

        var tableRange = sheet.Range(h1, 1, currentRow, 9);
        tableRange.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        tableRange.Style.Border.OutsideBorderColor = XLColor.Black;
        tableRange.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        tableRange.Style.Border.InsideBorderColor = XLColor.Black;

        currentRow += 2;
        sheet.Range(currentRow, 1, currentRow, 9).Merge().Value =
            $"- Tổng số tiền (Viết bằng chữ): {receipt.TotalAmountInWords}";

        sheet.Column(1).Width = 6;
        sheet.Column(2).Width = 34;
        sheet.Column(3).Width = 14;
        sheet.Column(4).Width = 11;
        sheet.Column(5).Width = 13;
        sheet.Column(6).Width = 13;
        sheet.Column(7).Width = 12;
        sheet.Column(8).Width = 14;
        sheet.Column(9).Width = 16;

        var allUnits = receipt.Items
            .SelectMany(l => l.Units.Select(u => new { l.ComponentCode, l.ComponentName, l.CabinetCode, u.ItemCode, u.SerialNumber, u.HardwareVersion, u.WarrantyExpiresAt }))
            .ToList();
        if (allUnits.Count > 0)
        {
            var unitSheet = workbook.Worksheets.Add("ChiTietMaThietBi");
            var unitHeaders = new[] { "Mã linh kiện", "Tên linh kiện", "Tủ", "Mã cá thể", "Serial", "Phiên bản", "Hạn bảo hành" };
            WriteHeader(unitSheet, unitHeaders);
            for (var i = 0; i < allUnits.Count; i++)
            {
                var u = allUnits[i];
                var r = i + 2;
                unitSheet.Cell(r, 1).Value = u.ComponentCode;
                unitSheet.Cell(r, 2).Value = u.ComponentName;
                unitSheet.Cell(r, 3).Value = u.CabinetCode;
                unitSheet.Cell(r, 4).Value = u.ItemCode;
                unitSheet.Cell(r, 5).Value = u.SerialNumber ?? "";
                unitSheet.Cell(r, 6).Value = u.HardwareVersion ?? "";
                unitSheet.Cell(r, 7).Value = u.WarrantyExpiresAt?.ToString("dd/MM/yyyy") ?? "";
            }
            ApplyTableBorders(unitSheet, 1, allUnits.Count + 1, unitHeaders.Length);
            FinalizeSheet(unitSheet, unitHeaders.Length);
        }

        return ToResponse(workbook, $"PhieuNhapKho_{receipt.ReceiptCode}.xlsx");
    }

    private static void WriteHeader(IXLWorksheet sheet, string[] headers, int headerRow = 1)
    {
        for (var i = 0; i < headers.Length; i++)
        {
            var cell = sheet.Cell(headerRow, i + 1);
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.White;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#1E3A8A");
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        }
        sheet.Row(headerRow).Height = 22;
    }

    private static void ApplyTableBorders(IXLWorksheet sheet, int startRow, int endRow, int colCount)
    {
        var range = sheet.Range(startRow, 1, Math.Max(startRow, endRow), colCount);
        range.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        range.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        range.Style.Border.OutsideBorderColor = XLColor.FromHtml("#CBD5E1");
        range.Style.Border.InsideBorderColor = XLColor.FromHtml("#CBD5E1");
    }

    private static void FinalizeSheet(IXLWorksheet sheet, int columnCount)
    {
        for (var col = 1; col <= columnCount; col++)
            sheet.Column(col).AdjustToContents();
    }

    private static string TrackingTypeVi(string? trackingType) => (trackingType?.Trim().ToUpperInvariant()) switch
    {
        "CONSUMABLE" => "Tiêu hao",
        "REUSABLE" => "Tái sử dụng",
        "HIGH_VALUE" => "Giá trị cao",
        _ => trackingType ?? "",
    };

    private static ExportFileResponse ToResponse(XLWorkbook workbook, string fileName)
    {
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return new ExportFileResponse
        {
            Content = stream.ToArray(),
            FileName = fileName,
            ContentType = ExcelContentType,
        };
    }
}
