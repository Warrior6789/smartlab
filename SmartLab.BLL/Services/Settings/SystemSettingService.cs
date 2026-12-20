using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartLab.BLL.Common.Exceptions;
using SmartLab.BLL.Constants;
using SmartLab.BLL.DTOs.Settings;
using SmartLab.BLL.Interfaces.AuditLogs;
using SmartLab.BLL.Interfaces.Settings;
using SmartLab.BLL.Services.Academic;
using SmartLab.DAL.Entities;
using SmartLab.DAL.UnitOfWork;

namespace SmartLab.BLL.Services.Settings;

public class SystemSettingService : ISystemSettingService
{
    private const int MaxDaysOrTimes = 365;
    private const int MaxSupplementaryTimes = 50;
    private const int DefaultDaysBeforeEnd = 7;
    private const int DefaultCutoffDaysBeforeDue = 3;

    /// <summary>Keys Admin can change, in display order, with the description saved on a new row.</summary>
    private static readonly Dictionary<string, string> EditableKeys = new()
    {
        [SystemSettingKeys.BorrowDaysBeforeSemesterEnd] = "Hạn trả linh kiện sớm hơn ngày kết thúc học kỳ bao nhiêu ngày",
        [SystemSettingKeys.BorrowCutoffDaysBeforeDue] = "Ngừng nhận đơn mượn mới và mượn thêm trước hạn trả bao nhiêu ngày",
        [SystemSettingKeys.SupplementaryBorrowMaxTimes] = "Số lần gửi đơn mượn thêm tối đa cho mỗi đề tài (0 = không cho mượn thêm)",
        [SystemSettingKeys.BorrowReminderHour] = "Giờ (0-23, giờ Việt Nam) gửi email nhắc hạn trả mỗi ngày",
        [SystemSettingKeys.BorrowOverdueStaffAlertDays] = "Sau bao nhiêu ngày quá hạn thì cảnh báo nhân viên lab liên hệ sinh viên",
        [SystemSettingKeys.BorrowOverdueLecturerAlertDays] = "Sau bao nhiêu ngày quá hạn thì báo giảng viên phụ trách lớp",
        [SystemSettingKeys.ClassMaxStudentsLimit] = "Sĩ số tối đa được phép đặt cho một lớp",
        [SystemSettingKeys.ClassDefaultMaxStudents] = "Sĩ số mặc định khi tạo lớp mà không nhập sĩ số",
        [SystemSettingKeys.LostDisposalWaitDays] = "Số ngày chờ tìm kiếm trước khi được lập phiếu xuất hủy đối với linh kiện thất lạc (0 = cho hủy ngay)",
        [SystemSettingKeys.AuditTargetAccuracyPct] = "Ngưỡng độ chính xác tồn kho tối thiểu khi kiểm kê năm (%, mặc định 95%)",
        [SystemSettingKeys.AuditMaxDiscrepancyValuePct] = "Ngưỡng tỷ lệ giá trị lệch kiểm kê tối đa cho phép (%, mặc định 2%)",
        [SystemSettingKeys.AuditMaxLossRatePct] = "Ngưỡng tỷ lệ mất tài sản tối đa trong năm (%, mặc định 1%)",
        [SystemSettingKeys.AuditPlannedPerYear] = "Số đợt kiểm kê dự kiến mỗi năm để đánh giá đúng kế hoạch (mặc định 4)",
    };

    private readonly IUnitOfWork _uow;
    private readonly IAuditLogger _auditLogger;

    public SystemSettingService(IUnitOfWork uow, IAuditLogger auditLogger)
    {
        _uow = uow;
        _auditLogger = auditLogger;
    }

    public async Task<IReadOnlyList<SystemSettingResponse>> GetSettingsAsync(CancellationToken ct = default)
    {
        var keys = EditableKeys.Keys.ToList();
        var rows = await _uow.Repository<SystemSetting>().QueryNoTracking()
            .Where(s => keys.Contains(s.SettingKey))
            .ToDictionaryAsync(s => s.SettingKey, ct);

        var settings = new List<SystemSettingResponse>();
        foreach (var key in keys)
        {
            rows.TryGetValue(key, out var row);
            settings.Add(ToResponse(key, row));
        }

        return settings;
    }

    public async Task<SystemSettingResponse> UpdateSettingAsync(
        string key, UpdateSystemSettingRequest request, CancellationToken ct = default)
    {
        var normalizedKey = key.Trim().ToUpperInvariant();
        if (!EditableKeys.ContainsKey(normalizedKey))
            throw new NotFoundException($"Không có cài đặt '{key}' hoặc cài đặt này không được sửa");

        var value = await CheckValueAsync(normalizedKey, request.Value.Trim(), ct);

        var settings = _uow.Repository<SystemSetting>();
        var row = await settings.Query().FirstOrDefaultAsync(s => s.SettingKey == normalizedKey, ct);
        var now = DateTime.UtcNow;
        string? oldValue = null;
        if (row == null)
        {
            row = new SystemSetting
            {
                SettingKey = normalizedKey,
                SettingValue = value,
                Description = EditableKeys[normalizedKey],
                UpdatedAt = now,
            };
            await settings.AddAsync(row, ct);
        }
        else
        {
            oldValue = row.SettingValue;
            row.SettingValue = value;
            row.UpdatedAt = now;
        }

        await _auditLogger.AddAsync(AuditActions.UpdateSetting, nameof(SystemSetting), normalizedKey,
            new { Value = oldValue }, new { Value = value }, ct: ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ConflictException("Cài đặt vừa được thay đổi bởi người khác, vui lòng tải lại và thử lại");
        }

        return ToResponse(normalizedKey, row);
    }

    /// <summary>The value to save for <paramref name="key"/>; 400 when it does not fit the key.</summary>
    private async Task<string> CheckValueAsync(string key, string value, CancellationToken ct)
    {
        if (!int.TryParse(value, out var number))
            throw new BadRequestException("Giá trị phải là số nguyên");

        if (key == SystemSettingKeys.BorrowReminderHour)
        {
            if (number < 0 || number > 23)
                throw new BadRequestException("Giờ gửi nhắc phải từ 0 đến 23");
        }
        else if (key == SystemSettingKeys.BorrowDaysBeforeSemesterEnd || key == SystemSettingKeys.BorrowCutoffDaysBeforeDue)
        {
            if (number < 0 || number > MaxDaysOrTimes)
                throw new BadRequestException($"Giá trị phải từ 0 đến {MaxDaysOrTimes}");

            await EnsureBorrowWindowAsync(key, number, ct);
        }
        else if (key == SystemSettingKeys.SupplementaryBorrowMaxTimes)
        {
            if (number < 0 || number > MaxSupplementaryTimes)
                throw new BadRequestException($"Số lần mượn thêm tối đa phải từ 0 đến {MaxSupplementaryTimes}");
        }
        else if (key == SystemSettingKeys.ClassMaxStudentsLimit)
        {
            if (number < ClassRules.MinStudents || number > ClassRules.AbsoluteMaxStudents)
                throw new BadRequestException($"Sĩ số tối đa phải từ {ClassRules.MinStudents} đến {ClassRules.AbsoluteMaxStudents}");

            var defaultSize = await ClassSizeRules.GetDefaultMaxStudentsAsync(_uow, ct);
            if (number < defaultSize)
                throw new BadRequestException($"Sĩ số tối đa không được nhỏ hơn sĩ số mặc định ({defaultSize}). Hãy giảm sĩ số mặc định trước");
        }
        else if (key == SystemSettingKeys.ClassDefaultMaxStudents)
        {
            var limit = await ClassSizeRules.GetMaxStudentsLimitAsync(_uow, ct);
            if (number < ClassRules.MinStudents || number > limit)
                throw new BadRequestException($"Sĩ số mặc định phải từ {ClassRules.MinStudents} đến {limit} (sĩ số tối đa hiện tại)");
        }
        else if (key == SystemSettingKeys.LostDisposalWaitDays)
        {
            if (number < 0 || number > MaxDaysOrTimes)
                throw new BadRequestException($"Thời gian chờ xuất hủy phải từ 0 đến {MaxDaysOrTimes} ngày");
        }
        else if (key == SystemSettingKeys.AuditTargetAccuracyPct)
        {
            if (number < 1 || number > 100)
                throw new BadRequestException("Ngưỡng độ chính xác tồn kho phải từ 1 đến 100%");
        }
        else if (key == SystemSettingKeys.AuditMaxDiscrepancyValuePct || key == SystemSettingKeys.AuditMaxLossRatePct)
        {
            if (number < 0 || number > 100)
                throw new BadRequestException("Ngưỡng tỷ lệ phải từ 0 đến 100%");
        }
        else if (key == SystemSettingKeys.AuditPlannedPerYear)
        {
            if (number < 1 || number > MaxSupplementaryTimes)
                throw new BadRequestException($"Số đợt kiểm kê dự kiến mỗi năm phải từ 1 đến {MaxSupplementaryTimes}");
        }
        else if (number < 1 || number > MaxDaysOrTimes)
        {
            throw new BadRequestException($"Giá trị phải từ 1 đến {MaxDaysOrTimes}");
        }

        return number.ToString();
    }

    /// <summary>
    /// The last day to send a borrow request is the semester end minus both day settings. For every open semester
    /// that day must still fall inside the semester, or students of that semester could never borrow.
    /// </summary>
    private async Task EnsureBorrowWindowAsync(string key, int number, CancellationToken ct)
    {
        int daysBeforeEnd;
        int cutoffDays;
        if (key == SystemSettingKeys.BorrowDaysBeforeSemesterEnd)
        {
            daysBeforeEnd = number;
            cutoffDays = await CurrentDaysAsync(SystemSettingKeys.BorrowCutoffDaysBeforeDue, DefaultCutoffDaysBeforeDue, ct);
        }
        else
        {
            daysBeforeEnd = await CurrentDaysAsync(SystemSettingKeys.BorrowDaysBeforeSemesterEnd, DefaultDaysBeforeEnd, ct);
            cutoffDays = number;
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        var semesters = await _uow.Repository<Semester>().QueryNoTracking()
            .Where(s => s.IsActive && s.EndDate >= today)
            .OrderBy(s => s.StartDate)
            .Select(s => new { s.SemesterCode, s.StartDate, s.EndDate })
            .ToListAsync(ct);

        foreach (var semester in semesters)
        {
            var lastBorrowDay = semester.EndDate.AddDays(-(daysBeforeEnd + cutoffDays));
            if (lastBorrowDay < semester.StartDate)
            {
                var length = semester.EndDate.DayNumber - semester.StartDate.DayNumber;
                throw new BadRequestException(
                    $"Với giá trị này, kỳ {semester.SemesterCode} ngừng nhận đơn mượn từ {lastBorrowDay:dd/MM/yyyy}, trước cả ngày bắt đầu kỳ ({semester.StartDate:dd/MM/yyyy}). " +
                    $"Tổng \"hạn trả trước hết kỳ\" và \"ngừng nhận đơn trước hạn trả\" không được vượt quá {length} ngày (độ dài kỳ này)");
            }
        }
    }

    private async Task<int> CurrentDaysAsync(string key, int fallback, CancellationToken ct)
    {
        var value = await SystemSettingValues.GetIntAsync(_uow, key, ct);
        if (value == null || value < 0)
            return fallback;

        return value.Value;
    }

    private static SystemSettingResponse ToResponse(string key, SystemSetting? row)
    {
        if (row == null)
        {
            return new SystemSettingResponse
            {
                Key = key,
                Description = EditableKeys[key],
            };
        }

        return new SystemSettingResponse
        {
            Key = key,
            Value = row.SettingValue,
            Description = row.Description ?? EditableKeys[key],
            UpdatedAt = row.UpdatedAt,
        };
    }
}
