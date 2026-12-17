using SmartLab.BLL.Common.Exceptions;
using SmartLab.BLL.DTOs.Academic;
using SmartLab.BLL.DTOs.Borrowing;
using SmartLab.BLL.DTOs.ClassSetupDTO;
using SmartLab.BLL.DTOs.Inventory;
using SmartLab.BLL.DTOs.Teamwork;
using SmartLab.BLL.Services.Reports;
using SmartLab.BLL.Validators.Academic;
using SmartLab.BLL.Validators.Borrowing;
using SmartLab.BLL.Validators.ClassSetup;
using SmartLab.BLL.Validators.Inventory;
using SmartLab.BLL.Validators.Reports;
using SmartLab.BLL.Validators.Teamwork;
using SmartLab.BLL.DTOs.Reports;
using SmartLab.Tests.Support;

namespace SmartLab.Tests.Rules;

// Data and business rules of the mandatory features of the Review 2 Commitment (Report 5, unit level).
// Each class holds one rule with a normal, a boundary and an abnormal case.

/// <summary>F-13: a Cabinet needs a name of at most 100 characters, a lab and a known tracking type.</summary>
public class F13CabinetRuleTests
{
    private static CreateCabinetRequest Cabinet(string name, string? type = "CONSUMABLE")
        => new() { CabinetName = name, RoomId = Guid.NewGuid(), TrackingType = type };

    [Fact]
    public void Normal_named_cabinet_of_a_known_type_is_valid()
        => ValidationAssert.IsValid(new CreateCabinetRequestValidator().Validate(Cabinet("Tủ A1", "HIGH_VALUE")));

    [Fact]
    public void Boundary_name_of_100_characters_is_valid_101_is_not()
    {
        ValidationAssert.IsValid(new CreateCabinetRequestValidator().Validate(Cabinet(new string('T', 100))));
        ValidationAssert.HasMessage(new CreateCabinetRequestValidator().Validate(Cabinet(new string('T', 101))), "Tên tủ tối đa 100 ký tự");
    }

    [Fact]
    public void Abnormal_unknown_tracking_type_is_refused()
        => ValidationAssert.HasMessage(new CreateCabinetRequestValidator().Validate(Cabinet("Tủ A1", "ZONE")),
            "Loại tủ phải là Tiêu hao, Tái sử dụng hoặc Giá trị cao");
}

/// <summary>F-02: a component has a name of at most 150 characters and one of the three tracking types.</summary>
public class F02CatalogRuleTests
{
    private static CreateComponentRequest Component(string name, string type)
        => new() { CategoryId = Guid.NewGuid(), ComponentName = name, TrackingType = type, MinStock = 0 };

    [Fact]
    public void Normal_high_value_component_is_valid()
        => ValidationAssert.IsValid(new CreateComponentRequestValidator().Validate(Component("Raspberry Pi 5", "HIGH_VALUE")));

    [Fact]
    public void Boundary_name_of_150_characters_is_valid_151_is_not()
    {
        ValidationAssert.IsValid(new CreateComponentRequestValidator().Validate(Component(new string('A', 150), "CONSUMABLE")));
        ValidationAssert.HasMessage(new CreateComponentRequestValidator().Validate(Component(new string('A', 151), "CONSUMABLE")),
            "Tên linh kiện tối đa 150 ký tự");
    }

    [Fact]
    public void Abnormal_unknown_tracking_type_and_negative_minimum_are_refused()
    {
        var request = Component("Arduino Uno", "BIN");
        request.MinStock = -1;
        var result = new CreateComponentRequestValidator().Validate(request);
        ValidationAssert.HasMessage(result, "Loại linh kiện phải là Tiêu hao, Tái sử dụng hoặc Giá trị cao");
        ValidationAssert.HasMessage(result, "Tồn kho tối thiểu không được âm");
    }

    [Fact]
    public void Boundary_short_code_of_30_characters_is_valid_31_is_not()
    {
        var request = Component("ESP32 DevKit", "REUSABLE");
        request.ShortCode = new string('E', 30);
        ValidationAssert.IsValid(new CreateComponentRequestValidator().Validate(request));
        request.ShortCode = new string('E', 31);
        ValidationAssert.HasMessage(new CreateComponentRequestValidator().Validate(request), "Mã viết tắt tối đa 30 ký tự");
    }

    [Fact]
    public void Abnormal_missing_category_and_name_and_ftp_datasheet_are_refused()
    {
        var request = Component("", "CONSUMABLE");
        request.CategoryId = Guid.Empty;
        request.DatasheetUrl = "ftp://files.example.com/a.pdf";
        var result = new CreateComponentRequestValidator().Validate(request);
        ValidationAssert.HasMessage(result, "Danh mục là bắt buộc");
        ValidationAssert.HasMessage(result, "Tên linh kiện là bắt buộc");
        ValidationAssert.HasMessage(result, "Datasheet URL không hợp lệ");
    }
}

/// <summary>F-03: a receipt line has a quantity of 1 to 10,000; bought goods cost more than 0, gifts cost 0.</summary>
public class F03ReceiptLineRuleTests
{
    private static StockReceiptLineRequest Line(int quantity, decimal price, bool gift = false)
        => new() { ComponentId = Guid.NewGuid(), CabinetId = Guid.NewGuid(), Quantity = quantity, UnitPrice = price, IsGift = gift };

    [Fact]
    public void Normal_bought_line_is_valid()
        => ValidationAssert.IsValid(new StockReceiptLineRequestValidator().Validate(Line(100, 500m)));

    [Fact]
    public void Boundary_quantity_1_and_10000_are_valid_0_and_10001_are_not()
    {
        ValidationAssert.IsValid(new StockReceiptLineRequestValidator().Validate(Line(1, 500m)));
        ValidationAssert.IsValid(new StockReceiptLineRequestValidator().Validate(Line(10000, 500m)));
        ValidationAssert.HasMessage(new StockReceiptLineRequestValidator().Validate(Line(0, 500m)), "Số lượng phải từ 1 đến 10000");
        ValidationAssert.HasMessage(new StockReceiptLineRequestValidator().Validate(Line(10001, 500m)), "Số lượng phải từ 1 đến 10000");
    }

    [Fact]
    public void Abnormal_gift_with_a_price_and_bought_line_without_price_are_refused()
    {
        ValidationAssert.HasMessage(new StockReceiptLineRequestValidator().Validate(Line(5, 1000m, gift: true)), "Hàng cho tặng / tài trợ có đơn giá 0");
        Assert.False(new StockReceiptLineRequestValidator().Validate(Line(5, 0m)).IsValid);
    }
}

/// <summary>F-04: a move takes 1 or more units to a different Cabinet.</summary>
public class F04MoveRuleTests
{
    private static MoveConsumableStockRequest Move(int quantity, Guid from, Guid to)
        => new() { ComponentId = Guid.NewGuid(), FromCabinetId = from, ToCabinetId = to, Quantity = quantity };

    [Fact]
    public void Normal_move_of_10_to_another_cabinet_is_valid()
        => ValidationAssert.IsValid(new MoveConsumableStockRequestValidator().Validate(Move(10, Guid.NewGuid(), Guid.NewGuid())));

    [Fact]
    public void Boundary_quantity_1_is_valid_0_is_not()
    {
        ValidationAssert.IsValid(new MoveConsumableStockRequestValidator().Validate(Move(1, Guid.NewGuid(), Guid.NewGuid())));
        ValidationAssert.HasMessage(new MoveConsumableStockRequestValidator().Validate(Move(0, Guid.NewGuid(), Guid.NewGuid())),
            "Số lượng phải từ 1 đến 1000000");
    }

    [Fact]
    public void Abnormal_move_into_the_same_cabinet_is_refused()
    {
        var cabinet = Guid.NewGuid();
        ValidationAssert.HasMessage(new MoveConsumableStockRequestValidator().Validate(Move(10, cabinet, cabinet)), "Tủ đích phải khác tủ nguồn");
    }
}

/// <summary>F-14: a class has a size of 1 to 200 (default when empty).</summary>
public class F14ClassSizeRuleTests
{
    private static CreateClassRequest Class(int? size)
        => new() { ClassCode = "SE1801", CourseId = Guid.NewGuid(), SemesterId = Guid.NewGuid(), MaxStudents = size };

    [Fact]
    public void Normal_class_of_30_is_valid() => ValidationAssert.IsValid(new CreateClassRequestValidator().Validate(Class(30)));

    [Fact]
    public void Boundary_sizes_1_and_200_are_valid()
    {
        ValidationAssert.IsValid(new CreateClassRequestValidator().Validate(Class(1)));
        ValidationAssert.IsValid(new CreateClassRequestValidator().Validate(Class(200)));
    }

    [Fact]
    public void Abnormal_sizes_0_and_201_are_refused()
    {
        ValidationAssert.HasMessage(new CreateClassRequestValidator().Validate(Class(0)), "Sĩ số phải từ 1 đến 200.");
        ValidationAssert.HasMessage(new CreateClassRequestValidator().Validate(Class(201)), "Sĩ số phải từ 1 đến 200.");
    }
}

/// <summary>F-15: the lecturer to assign has a code of at most 20 characters, a name and a valid e-mail.</summary>
public class F15AssignLecturerRuleTests
{
    private static AssignInstructorRequest Assign(string code, string email)
        => new() { ClassId = Guid.NewGuid(), InstructorCode = code, FullName = "Giảng viên A", Email = email };

    [Fact]
    public void Normal_lecturer_is_valid()
        => ValidationAssert.IsValid(new AssignInstructorRequestValidator().Validate(Assign("GV0001", "gv0001@example.test")));

    [Fact]
    public void Boundary_code_of_20_characters_is_valid_21_is_not()
    {
        ValidationAssert.IsValid(new AssignInstructorRequestValidator().Validate(Assign(new string('G', 20), "gv@example.test")));
        ValidationAssert.HasMessage(new AssignInstructorRequestValidator().Validate(Assign(new string('G', 21), "gv@example.test")),
            "Mã giảng viên tối đa 20 ký tự");
    }

    [Fact]
    public void Abnormal_email_without_domain_is_refused()
        => ValidationAssert.HasMessage(new AssignInstructorRequestValidator().Validate(Assign("GV0001", "gv0001@example")), "Email không hợp lệ");
}

/// <summary>F-16: a roster file is a non-empty .xlsx or .csv of at most 5 MB.</summary>
public class F16RosterFileRuleTests
{
    private static ImportRosterRequest Roster(string name, long length)
        => new() { File = TestFiles.Create(name, "application/octet-stream", new byte[64], length) };

    [Fact]
    public void Normal_small_xlsx_is_valid()
        => ValidationAssert.IsValid(new ImportRosterRequestValidator().Validate(Roster("roster.xlsx", 2048)));

    [Fact]
    public void Boundary_5_mb_is_valid_one_byte_more_is_not()
    {
        ValidationAssert.IsValid(new ImportRosterRequestValidator().Validate(Roster("roster.csv", 5 * 1024 * 1024)));
        ValidationAssert.HasMessage(new ImportRosterRequestValidator().Validate(Roster("roster.csv", 5 * 1024 * 1024 + 1)), "File tối đa 5 MB");
    }

    [Fact]
    public void Abnormal_pdf_and_empty_file_are_refused()
    {
        ValidationAssert.HasMessage(new ImportRosterRequestValidator().Validate(Roster("roster.pdf", 2048)), "Chỉ nhận file .xlsx hoặc .csv");
        ValidationAssert.HasMessage(new ImportRosterRequestValidator().Validate(Roster("roster.xlsx", 0)), "File rỗng");
    }
}

/// <summary>F-05: a team name is required and has at most 100 characters.</summary>
public class F05TeamNameRuleTests
{
    [Fact]
    public void Normal_team_name_is_valid()
        => ValidationAssert.IsValid(new CreateTeamRequestValidator().Validate(new CreateTeamRequest { TeamName = "Nhóm IoT 1" }));

    [Fact]
    public void Boundary_name_of_100_characters_is_valid_101_is_not()
    {
        ValidationAssert.IsValid(new CreateTeamRequestValidator().Validate(new CreateTeamRequest { TeamName = new string('N', 100) }));
        ValidationAssert.HasMessage(new CreateTeamRequestValidator().Validate(new CreateTeamRequest { TeamName = new string('N', 101) }),
            "Tên nhóm không được vượt quá 100 ký tự");
    }

    [Fact]
    public void Abnormal_blank_name_is_refused()
        => ValidationAssert.HasMessage(new CreateTeamRequestValidator().Validate(new CreateTeamRequest { TeamName = "   " }),
            "Tên nhóm không được để trống");
}

/// <summary>F-06: each requested component has a quantity of 1 to 1,000.</summary>
public class F06RequestedQuantityRuleTests
{
    private static ProjectComponentRequest Line(int quantity) => new() { ComponentId = Guid.NewGuid(), Quantity = quantity };

    [Fact]
    public void Normal_quantity_of_10_is_valid() => ValidationAssert.IsValid(new ProjectComponentRequestValidator().Validate(Line(10)));

    [Fact]
    public void Boundary_1_and_1000_are_valid_1001_is_not()
    {
        ValidationAssert.IsValid(new ProjectComponentRequestValidator().Validate(Line(1)));
        ValidationAssert.IsValid(new ProjectComponentRequestValidator().Validate(Line(1000)));
        ValidationAssert.HasMessage(new ProjectComponentRequestValidator().Validate(Line(1001)), "Số lượng phải từ 1 đến 1000");
    }

    [Fact]
    public void Abnormal_same_component_twice_is_refused()
    {
        var id = Guid.NewGuid();
        var request = new CreateProjectRequest
        {
            Title = "Trạm thời tiết",
            Components = new() { new() { ComponentId = id, Quantity = 1 }, new() { ComponentId = id, Quantity = 2 } },
        };
        ValidationAssert.HasMessage(new CreateProjectRequestValidator().Validate(request), "Một linh kiện chỉ được xuất hiện 1 lần");
    }
}

/// <summary>F-07: the lecturer approves as requested, lowers with a comment, or drops a component with 0.</summary>
public class F07ApprovalRuleTests
{
    [Fact]
    public void Normal_approval_as_requested_needs_no_comment()
        => ValidationAssert.IsValid(new ApproveProjectRequestValidator().Validate(new ApproveProjectRequest()));

    [Fact]
    public void Boundary_quantity_0_drops_the_component()
    {
        var request = new ApproveProjectRequest
        {
            Comment = "Lab hết hàng",
            Adjustments = new() { new() { ComponentId = Guid.NewGuid(), Quantity = 0 } },
        };
        ValidationAssert.IsValid(new ApproveProjectRequestValidator().Validate(request));
    }

    [Fact]
    public void Abnormal_negative_quantity_is_refused()
    {
        var request = new ApproveProjectRequest
        {
            Comment = "Giảm",
            Adjustments = new() { new() { ComponentId = Guid.NewGuid(), Quantity = -1 } },
        };
        Assert.False(new ApproveProjectRequestValidator().Validate(request).IsValid);
    }
}

/// <summary>F-09: a handover names the borrow line and at least one unit, and needs the handover photo.</summary>
public class F09HandoverRuleTests
{
    [Fact]
    public void Normal_line_with_two_units_is_valid()
        => ValidationAssert.IsValid(new IssueUnitRequestValidator().Validate(new IssueUnitRequest
        {
            BorrowItemId = Guid.NewGuid(),
            ItemIds = new() { Guid.NewGuid(), Guid.NewGuid() },
        }));

    [Fact]
    public void Boundary_one_unit_is_valid_none_is_not()
    {
        ValidationAssert.IsValid(new IssueUnitRequestValidator().Validate(new IssueUnitRequest { BorrowItemId = Guid.NewGuid(), ItemIds = new() { Guid.NewGuid() } }));
        ValidationAssert.HasMessage(new IssueUnitRequestValidator().Validate(new IssueUnitRequest { BorrowItemId = Guid.NewGuid(), ItemIds = new() }),
            "Phải chọn các con giao cho sinh viên");
    }

    [Fact]
    public void Abnormal_handover_without_photo_is_refused()
        => ValidationAssert.HasMessage(new IssueBorrowRequestValidator().Validate(new IssueBorrowRequest()),
            "Phải chụp ảnh giao đồ (linh kiện kèm thẻ sinh viên) trước khi giao");
}

/// <summary>F-10: a returned line has a known condition, a quantity of 0 or more, and a photo when damaged.</summary>
public class F10ReturnLineRuleTests
{
    private static ReturnLineRequest Line(string? condition, int? quantity, Guid? photo = null)
        => new() { BorrowItemId = Guid.NewGuid(), Condition = condition, ReturnedQuantity = quantity, DamagePhotoId = photo };

    [Fact]
    public void Normal_good_line_is_valid() => ValidationAssert.IsValid(new ReturnLineRequestValidator().Validate(Line("Good", 5)));

    [Fact]
    public void Boundary_quantity_0_is_valid_minus_1_is_not()
    {
        ValidationAssert.IsValid(new ReturnLineRequestValidator().Validate(Line("Good", 0)));
        ValidationAssert.HasMessage(new ReturnLineRequestValidator().Validate(Line("Good", -1)), "Số lượng trả không được âm");
    }

    [Fact]
    public void Abnormal_damaged_without_photo_and_unknown_condition_are_refused()
    {
        ValidationAssert.HasMessage(new ReturnLineRequestValidator().Validate(Line("Damaged", 1)), "Phải chụp ảnh từng thiết bị bị hỏng");
        Assert.False(new ReturnLineRequestValidator().Validate(Line("Broken", 1)).IsValid);
    }
}

/// <summary>F-17: an audit is started for one Cabinet with a note of at most 1,000 characters.</summary>
public class F17StartAuditRuleTests
{
    [Fact]
    public void Normal_start_with_a_cabinet_is_valid()
        => ValidationAssert.IsValid(new StartInventoryAuditRequestValidator().Validate(new StartInventoryAuditRequest { CabinetId = Guid.NewGuid() }));

    [Fact]
    public void Boundary_note_of_1000_characters_is_valid_1001_is_not()
    {
        ValidationAssert.IsValid(new StartInventoryAuditRequestValidator().Validate(new StartInventoryAuditRequest { CabinetId = Guid.NewGuid(), Note = new string('n', 1000) }));
        ValidationAssert.HasMessage(new StartInventoryAuditRequestValidator().Validate(new StartInventoryAuditRequest { CabinetId = Guid.NewGuid(), Note = new string('n', 1001) }),
            "Ghi chú tối đa 1000 ký tự");
    }

    [Fact]
    public void Abnormal_start_without_cabinet_is_refused()
        => ValidationAssert.HasMessage(new StartInventoryAuditRequestValidator().Validate(new StartInventoryAuditRequest()), "Vui lòng chọn phòng lab hoặc tủ để kiểm kê");
}

/// <summary>F-18: each counted component appears once with a counted quantity of 0 or more.</summary>
public class F18CountRuleTests
{
    private static SubmitInventoryAuditRequest Count(params (Guid Id, int? Quantity)[] lines) => new()
    {
        Consumables = lines.Select(l => new AuditConsumableCountRequest { ComponentId = l.Id, CountedQuantity = l.Quantity }).ToList(),
    };

    [Fact]
    public void Normal_count_of_19_is_valid()
        => ValidationAssert.IsValid(new SubmitInventoryAuditRequestValidator().Validate(Count((Guid.NewGuid(), 19))));

    [Fact]
    public void Boundary_count_0_is_valid_minus_1_is_not()
    {
        ValidationAssert.IsValid(new SubmitInventoryAuditRequestValidator().Validate(Count((Guid.NewGuid(), 0))));
        Assert.False(new SubmitInventoryAuditRequestValidator().Validate(Count((Guid.NewGuid(), -1))).IsValid);
    }

    [Fact]
    public void Abnormal_same_component_twice_or_without_count_is_refused()
    {
        var id = Guid.NewGuid();
        ValidationAssert.HasMessage(new SubmitInventoryAuditRequestValidator().Validate(Count((id, 1), (id, 2))), "Danh sách vật tư bị trùng linh kiện");
        ValidationAssert.HasMessage(new SubmitInventoryAuditRequestValidator().Validate(Count((Guid.NewGuid(), null))), "Số đếm thực tế là bắt buộc");
    }
}

/// <summary>F-19: units reported missing are listed once each, with valid ids.</summary>
public class F19MissingUnitsRuleTests
{
    private static SubmitInventoryAuditRequest Missing(params Guid[] ids) => new() { MissingItemIds = ids.ToList() };

    [Fact]
    public void Normal_two_missing_units_are_valid()
        => ValidationAssert.IsValid(new SubmitInventoryAuditRequestValidator().Validate(Missing(Guid.NewGuid(), Guid.NewGuid())));

    [Fact]
    public void Boundary_no_missing_unit_is_valid()
        => ValidationAssert.IsValid(new SubmitInventoryAuditRequestValidator().Validate(Missing()));

    [Fact]
    public void Abnormal_duplicate_or_empty_id_is_refused()
    {
        var id = Guid.NewGuid();
        ValidationAssert.HasMessage(new SubmitInventoryAuditRequestValidator().Validate(Missing(id, id)), "Danh sách con bị mất bị trùng");
        ValidationAssert.HasMessage(new SubmitInventoryAuditRequestValidator().Validate(Missing(Guid.Empty)), "Id con linh kiện không hợp lệ");
    }
}

/// <summary>F-20: a report period is whole Vietnam days, from before to, at most 366 days; 30 days by default.</summary>
public class F20ReportPeriodRuleTests
{
    [Fact]
    public void Normal_default_period_is_the_last_30_days()
    {
        var period = ReportPeriod.Create(null, new DateTime(2026, 12, 31));
        Assert.Equal(new DateTime(2026, 12, 2), period.FromDate);
        Assert.Equal(new DateTime(2027, 1, 1).AddHours(-7), period.ToExclusiveUtc);
    }

    [Fact]
    public void Boundary_366_days_is_accepted_367_is_not()
    {
        ReportPeriod.Create(new DateTime(2026, 1, 1), new DateTime(2027, 1, 1));
        Assert.Throws<BadRequestException>(() => ReportPeriod.Create(new DateTime(2026, 1, 1), new DateTime(2027, 1, 2)));
    }

    [Fact]
    public void Abnormal_from_after_to_is_refused()
        => Assert.Throws<BadRequestException>(() => ReportPeriod.Create(new DateTime(2026, 12, 2), new DateTime(2026, 12, 1)));

    [Fact]
    public void Boundary_one_day_period_has_utc_bounds_of_that_vietnam_day()
    {
        var period = ReportPeriod.Create(new DateTime(2026, 12, 7), new DateTime(2026, 12, 7));
        Assert.Equal(new DateTime(2026, 12, 6, 17, 0, 0, DateTimeKind.Utc), period.FromUtc);
        Assert.Equal(new DateTime(2026, 12, 7, 17, 0, 0, DateTimeKind.Utc), period.ToExclusiveUtc);
    }
}

/// <summary>F-22: the stock report filters by a known tracking type and stock status, ignoring case and spaces.</summary>
public class F22StockFilterRuleTests
{
    [Fact]
    public void Normal_known_type_and_status_are_valid()
        => ValidationAssert.IsValid(new StockSummaryQueryParamsValidator().Validate(new StockSummaryQueryParams { TrackingType = "CONSUMABLE", Status = "LowStock" }));

    [Fact]
    public void Boundary_lower_case_with_spaces_is_valid()
        => ValidationAssert.IsValid(new StockSummaryQueryParamsValidator().Validate(new StockSummaryQueryParams { TrackingType = " high_value " }));

    [Fact]
    public void Abnormal_unknown_type_and_status_are_refused()
    {
        var result = new StockSummaryQueryParamsValidator().Validate(new StockSummaryQueryParams { TrackingType = "BIN", Status = "Empty" });
        ValidationAssert.HasMessage(result, "Loại linh kiện phải là Tiêu hao, Tái sử dụng hoặc Giá trị cao");
        ValidationAssert.HasMessage(result, "Trạng thái tồn phải là Stocked, OutOfStock hoặc LowStock");
    }
}

/// <summary>F-12: an overdue reminder goes out on the 1st and 3rd day after the due date, then every 7 days.</summary>
public class F12OverdueReminderRuleTests
{
    [Fact]
    public void Normal_first_and_third_day_overdue_send_a_reminder()
    {
        Assert.True(SmartLab.BLL.Services.Borrowing.BorrowReminderService.IsOverdueReminderDay(1));
        Assert.True(SmartLab.BLL.Services.Borrowing.BorrowReminderService.IsOverdueReminderDay(3));
    }

    [Fact]
    public void Boundary_due_day_sends_none_day_7_and_14_send_one()
    {
        Assert.False(SmartLab.BLL.Services.Borrowing.BorrowReminderService.IsOverdueReminderDay(0));
        Assert.True(SmartLab.BLL.Services.Borrowing.BorrowReminderService.IsOverdueReminderDay(7));
        Assert.True(SmartLab.BLL.Services.Borrowing.BorrowReminderService.IsOverdueReminderDay(14));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(8)]
    public void Abnormal_other_days_send_no_reminder(int daysOverdue)
        => Assert.False(SmartLab.BLL.Services.Borrowing.BorrowReminderService.IsOverdueReminderDay(daysOverdue));

    [Theory]
    [InlineData(3, 3, true)]
    [InlineData(10, 3, true)]
    [InlineData(2, 3, false)]
    [InlineData(4, 3, false)]
    [InlineData(7, 7, true)]
    [InlineData(14, 7, true)]
    [InlineData(6, 7, false)]
    public void Escalation_day_fires_at_threshold_and_every_seven_days(int daysOverdue, int startDay, bool expected)
        => Assert.Equal(expected, SmartLab.BLL.Services.Borrowing.BorrowReminderService.IsEscalationDay(daysOverdue, startDay));
}

/// <summary>F-21: the class usage report counts only the requests of the selected lab and class.</summary>
public class F21ReportScopeRuleTests
{
    private static readonly Guid Lab = Guid.NewGuid();
    private static readonly Guid ClassA = Guid.NewGuid();
    private static readonly Guid ClassB = Guid.NewGuid();

    private static IQueryable<SmartLab.DAL.Entities.BorrowRequest> Requests() => new List<SmartLab.DAL.Entities.BorrowRequest>
    {
        new() { BorrowRequestId = Guid.NewGuid(), RoomId = Lab, ClassId = ClassA },
        new() { BorrowRequestId = Guid.NewGuid(), RoomId = Lab, ClassId = ClassA },
        new() { BorrowRequestId = Guid.NewGuid(), RoomId = Lab, ClassId = ClassB },
    }.AsQueryable();

    [Fact]
    public void Normal_class_filter_keeps_only_the_requests_of_that_class()
    {
        var kept = ReportService.FilterRequests(Requests(), Lab, ClassA).ToList();
        Assert.Equal(2, kept.Count);
        Assert.All(kept, r => Assert.Equal(ClassA, r.ClassId));
    }

    [Fact]
    public void Boundary_no_lab_and_no_class_filter_keeps_every_request()
        => Assert.Equal(3, ReportService.FilterRequests(Requests(), null, null).Count());

    [Fact]
    public void Abnormal_unknown_class_gives_no_request()
        => Assert.Empty(ReportService.FilterRequests(Requests(), null, Guid.NewGuid()));
}

/// <summary>F-08: when the lab moves the pickup day of an accepted request, the new day is required.</summary>
public class F08PickupDayRuleTests
{
    [Fact]
    public void Normal_new_pickup_day_is_valid()
        => ValidationAssert.IsValid(new ChangePickupDateRequestValidator().Validate(new ChangePickupDateRequest { PickupDate = new DateTime(2026, 12, 10) }));

    [Fact]
    public void Abnormal_missing_pickup_day_is_refused()
        => ValidationAssert.HasMessage(new ChangePickupDateRequestValidator().Validate(new ChangePickupDateRequest()), "Ngày hẹn nhận là bắt buộc");
}

/// <summary>BM04 v1.4 TC-F-05-UB: Exact team-size boundary values (1..10) and min &gt; max validation.</summary>
public class F05TeamSizeBoundaryRuleTests
{
    private static SmartLab.BLL.DTOs.Teamwork.UpdateTeamFormationSettingsRequest Settings(int min, int max) => new()
    {
        MinTeamSize = min,
        MaxTeamSize = max,
        Deadline = DateTime.UtcNow.AddDays(7),
    };

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 10)]
    [InlineData(10, 10)]
    public void Boundary_min_1_and_max_10_are_valid(int min, int max)
        => ValidationAssert.IsValid(new SmartLab.BLL.Validators.Teamwork.UpdateTeamFormationSettingsRequestValidator().Validate(Settings(min, max)));

    [Theory]
    [InlineData(0, 5)]
    [InlineData(1, 11)]
    [InlineData(5, 4)]
    public void Boundary_outside_1_to_10_or_min_greater_than_max_are_refused(int min, int max)
        => Assert.False(new SmartLab.BLL.Validators.Teamwork.UpdateTeamFormationSettingsRequestValidator().Validate(Settings(min, max)).IsValid);
}
