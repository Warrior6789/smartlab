using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using SmartLab.BLL.Constants;
using SmartLab.BLL.Interfaces.Borrowing;
using SmartLab.DAL.Context;
using SmartLab.DAL.Entities;
using SmartLab.Tests.Support;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;
using static Microsoft.Playwright.Assertions;

namespace SmartLab.Tests.Ui;

/// <summary>WF-03 teams, projects and borrowing, through the web app.</summary>
[Collection(UiCollection.Name)]
public class Wf03SystemTests(UiFixture ui) : UiTest(ui)
{
    [UiFact]
    public Task F05_main_student_creates_a_team_and_becomes_its_leader() => RunAsync(async page =>
    {
        var world = await WorldAsync();
        var cls = await world.CreateClassAsync();
        var student = await cls.CreateStudentAsync();
        var teamName = $"Nhóm hệ thống {LabWorld.Next()}";

        await LoginAsync(page, Username(student));
        await page.GotoAsync("/class-setup/student/groups");
        await page.GetByRole(AriaRole.Textbox, new() { Name = "Ví dụ: Nhóm 1 - Nhà thông minh IoT" }).FillAsync(teamName);
        await page.GetByRole(AriaRole.Button, new() { Name = "Tạo nhóm ngay" }).ClickAsync();
        await Web.ConfirmIfAskedAsync(page);

        await Expect(page.GetByText(teamName).First).ToBeVisibleAsync();
        var team = await DbAsync(db => db.Teams.SingleAsync(t => t.TeamName == teamName));
        Assert.Equal(cls.ClassId, team.ClassId);
        Assert.Equal(student.StudentProfileId, team.LeaderId);
        // Invite a classmate & accept to verify leader + accepted member (BM04 TC-F-05-SM)
        var classmate = await cls.CreateStudentAsync();
        await Api.OkAsync(Api.PostAsync(student.Client, $"/api/teams/{team.TeamId}/invitations", new { studentProfileId = classmate.StudentProfileId }));
        await Api.OkAsync(Api.PutAsync(classmate.Client, $"/api/team-invitations/{team.TeamId}/response", new { decision = "Accepted" }));
        Assert.Equal("ACCEPTED", await DbAsync(db => db.TeamMembers
            .Where(m => m.TeamId == team.TeamId && m.StudentId == classmate.StudentProfileId)
            .Select(m => m.Status.ToUpper()).SingleAsync()));
    });

    [UiFact]
    public Task F05_alternative_invited_classmate_accepts_and_joins_the_team() => RunAsync(async page =>
    {
        var world = await WorldAsync();
        var cls = await world.CreateClassAsync();
        var otherCls = await world.CreateClassAsync();
        var leaderA = await cls.CreateStudentAsync();
        var leaderB = await cls.CreateStudentAsync();
        var friend = await cls.CreateStudentAsync();
        var otherLeader = await otherCls.CreateStudentAsync();
        var friendEmail = await DbAsync(db => db.Users.Where(u => u.UserId == friend.UserId).Select(u => u.Email).SingleAsync());
        await Api.OkAsync(Api.PostAsync(world.Admin, $"/api/classes/{otherCls.ClassId}/students",
            new { studentCode = friend.StudentCode, fullName = "Bạn khác lớp", email = friendEmail }));
        var teamA = await cls.CreateTeamAsync(leaderA);
        var teamB = await cls.CreateTeamAsync(leaderB);
        var otherTeam = await otherCls.CreateTeamAsync(otherLeader);
        await Api.OkAsync(Api.PostAsync(leaderA.Client, $"/api/teams/{teamA}/invitations", new { studentProfileId = friend.StudentProfileId }));
        await Api.OkAsync(Api.PostAsync(leaderB.Client, $"/api/teams/{teamB}/invitations", new { studentProfileId = friend.StudentProfileId }));
        await Api.OkAsync(Api.PostAsync(otherLeader.Client, $"/api/teams/{otherTeam}/invitations", new { studentProfileId = friend.StudentProfileId }));
        Assert.Equal(2, await DbAsync(db => db.TeamMembers.CountAsync(m =>
            (m.TeamId == teamA || m.TeamId == teamB) && m.StudentId == friend.StudentProfileId && m.Status.ToUpper() == "PENDING")));

        await LoginAsync(page, Username(friend));
        await page.GotoAsync("/class-setup/student/groups");
        await page.GetByRole(AriaRole.Button, new() { Name = "Chấp nhận" }).First.ClickAsync();
        await Web.ConfirmIfAskedAsync(page);

        await EventuallyAsync(() => DbAsync(db => db.TeamMembers.CountAsync(m =>
            (m.TeamId == teamA || m.TeamId == teamB) && m.StudentId == friend.StudentProfileId && m.Status.ToUpper() == "ACCEPTED")), 1);
        Assert.Equal(1, await DbAsync(db => db.TeamMembers.CountAsync(m =>
            (m.TeamId == teamA || m.TeamId == teamB) && m.StudentId == friend.StudentProfileId && m.Status.ToUpper() == "REJECTED")));
        Assert.Equal("PENDING", await DbAsync(db => db.TeamMembers
            .Where(m => m.TeamId == otherTeam && m.StudentId == friend.StudentProfileId)
            .Select(m => m.Status.ToUpper()).SingleAsync()));
        var rejectedTeamId = await DbAsync(db => db.TeamMembers
            .Where(m => (m.TeamId == teamA || m.TeamId == teamB) && m.StudentId == friend.StudentProfileId && m.Status.ToUpper() == "REJECTED")
            .Select(m => m.TeamId).SingleAsync());
        var retry = await Api.PutAsync(friend.Client, $"/api/team-invitations/{rejectedTeamId}/response", new { decision = "Accepted" });
        Assert.True((int)retry.Status is 400 or 409, $"Accepting auto-rejected competing invitation must be denied, got {retry}");
    });

    [UiFact]
    public Task F06_main_leader_registers_a_project_and_submits_the_borrow_request() => RunAsync(async page =>
    {
        var world = await WorldAsync();
        var cls = await world.CreateClassAsync();
        var leader = await cls.CreateStudentAsync();
        var teamId = await cls.CreateTeamAsync(leader);
        var title = $"Trạm thời tiết {LabWorld.Next()}";

        await LoginAsync(page, Username(leader));
        await page.GotoAsync($"/class-setup/student/project/{teamId}");
        await page.GetByLabel("Tên đề tài").FillAsync(title);
        await page.GetByLabel("Mô tả đề tài").FillAsync("Đo nhiệt độ, độ ẩm và hiển thị lên màn hình LCD trong phòng học");
        await page.GetByRole(AriaRole.Button, new() { Name = "Lưu", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Thêm", Exact = true }).First.ClickAsync();
        await page.GetByRole(AriaRole.Combobox, new() { Name = "Tìm linh kiện từ kho" }).FillAsync("Điện trở");
        await page.GetByRole(AriaRole.Option, new() { Name = "Điện trở 220 Ohm" }).ClickAsync();
        await page.GetByRole(AriaRole.Spinbutton, new() { Name = "Số lượng" }).FillAsync("3");
        await page.GetByRole(AriaRole.Button, new() { Name = "Thêm vào danh sách" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Gửi duyệt" }).ClickAsync();
        var confirm = page.GetByRole(AriaRole.Dialog, new() { Name = "Xác nhận gửi duyệt đề tài" });
        await confirm.GetByRole(AriaRole.Button, new() { Name = "Xác nhận gửi" }).ClickAsync();
        await Expect(confirm).ToBeHiddenAsync();

        var project = await DbAsync(db => db.Projects.SingleAsync(p => p.Title == title));
        Assert.NotNull(project.SubmittedAt);
        var request = await DbAsync(db => db.BorrowRequests.SingleAsync(r => r.ProjectId == project.ProjectId));
        Assert.Equal("Pending", request.Status);
        Assert.Equal(world.RoomId, request.RoomId);
        Assert.True(DateOnly.FromDateTime(request.DueDate.AddHours(7)) <= world.SemesterEnd);
        var item = await DbAsync(db => db.BorrowItems.SingleAsync(i => i.BorrowRequestId == request.BorrowRequestId));
        Assert.Equal(world.ResistorId, item.ComponentId);
        Assert.Equal(3, item.Quantity);
    });

    [UiFact]
    public Task F06_alternative_leader_withdraws_the_project_waiting_for_review() => RunAsync(async page =>
    {
        var world = await WorldAsync();
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 2));
        var teamId = await DbAsync(db => db.Projects.Where(p => p.ProjectId == projectId).Select(p => p.TeamId).SingleAsync());

        await LoginAsync(page, Username(leader));
        await page.GotoAsync($"/class-setup/student/project/{teamId}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Rút lại", Exact = true }).ClickAsync();
        await Web.ConfirmIfAskedAsync(page);

        await EventuallyAsync(() => DbAsync(db => db.Projects.Where(p => p.ProjectId == projectId).Select(p => p.SubmittedAt).SingleAsync()), (DateTime?)null);
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Gửi duyệt" })).ToBeVisibleAsync();
    });

    [UiFact]
    public Task F07_main_lecturer_approves_the_request_as_asked() => RunAsync(async page =>
    {
        var r = await RequestAsync(Stage.Submitted, resistors: 4);

        await LoginAsync(page, r.Lecturer);
        await OpenProjectReviewAsync(page, r.Title);
        var dialog = page.GetByRole(AriaRole.Dialog);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Duyệt", Exact = true }).ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();

        await EventuallyAsync(() => StatusAsync(r.RequestId), "Approved");
        var world = await WorldAsync();
        Assert.Equal(world.RoomId, await DbAsync(db => db.BorrowRequests.Where(b => b.BorrowRequestId == r.RequestId).Select(b => b.RoomId).SingleAsync()));
        Assert.Equal(4, await DbAsync(db => db.BorrowItems.Where(i => i.BorrowRequestId == r.RequestId).SumAsync(i => i.Quantity)));
        Assert.Equal(0, await DbAsync(db => db.InventoryTransactions.CountAsync(t => t.BorrowRequestId == r.RequestId)));
    });

    [UiFact]
    public Task F07_alternative_lecturer_lowers_the_quantity_with_a_comment() => RunAsync(async page =>
    {
        var r = await RequestAsync(Stage.Submitted, resistors: 6);

        await LoginAsync(page, r.Lecturer);
        await OpenProjectReviewAsync(page, r.Title);
        var dialog = page.GetByRole(AriaRole.Dialog);
        await dialog.GetByRole(AriaRole.Spinbutton, new() { Name = "Duyệt" }).FillAsync("2");
        await dialog.GetByLabel("Nhận xét (bắt buộc nếu từ chối hoặc giảm số lượng)").FillAsync("Đề tài chỉ cần 2 điện trở");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Duyệt", Exact = true }).ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();

        await EventuallyAsync(() => StatusAsync(r.RequestId), "Approved");
        Assert.Equal(2, await DbAsync(db => db.BorrowItems.Where(i => i.BorrowRequestId == r.RequestId).SumAsync(i => i.Quantity)));
        var comment = await DbAsync(db => db.Projects.Where(p => p.ProjectId == r.ProjectId).Select(p => p.ReviewComment).SingleAsync());
        Assert.Contains("2 điện trở", comment ?? "");
    });

    [UiFact]
    public Task F08_main_lab_staff_accepts_the_request_with_a_pickup_day() => RunAsync(async page =>
    {
        var r = await RequestAsync(Stage.Approved);
        var pickup = LabWorld.VietnamToday().AddDays(1);

        await LoginAsync(page, "labstaff01");
        await OpenLabRequestAsync(page, r.Code, null);
        await page.GetByRole(AriaRole.Button, new() { Name = "Xác nhận sẵn sàng" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Xác nhận sẵn sàng" });
        await dialog.GetByLabel("Ngày hẹn nhận").FillAsync(pickup.ToString("yyyy-MM-dd"));
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Xác nhận", Exact = true }).ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();

        await EventuallyAsync(() => StatusAsync(r.RequestId), "Ready");
        var world = await WorldAsync();
        Assert.Equal(world.RoomId, await DbAsync(db => db.BorrowRequests.Where(b => b.BorrowRequestId == r.RequestId).Select(b => b.RoomId).SingleAsync()));
        Assert.Equal((DateOnly?)pickup, await PickupDayAsync(r.RequestId));
        Assert.Equal(0, await DbAsync(db => db.InventoryTransactions.CountAsync(t => t.BorrowRequestId == r.RequestId)));
    });

    [UiFact]
    public Task F08_alternative_lab_staff_moves_the_pickup_day() => RunAsync(async page =>
    {
        var r = await RequestAsync(Stage.Accepted);
        var pickup = LabWorld.VietnamToday().AddDays(3);
        var before = await ResistorsInCabinetAsync();

        await LoginAsync(page, "labstaff01");
        await OpenLabRequestAsync(page, r.Code, "Giao linh kiện");
        await page.GetByRole(AriaRole.Button, new() { Name = "Đổi ngày hẹn" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Đổi ngày hẹn nhận" });
        await dialog.GetByLabel("Ngày hẹn nhận").FillAsync(pickup.ToString("yyyy-MM-dd"));
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Đổi ngày", Exact = true }).ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();

        await EventuallyAsync(() => PickupDayAsync(r.RequestId), (DateOnly?)pickup);
        Assert.Equal("Ready", await StatusAsync(r.RequestId));
        Assert.Equal(before, await ResistorsInCabinetAsync());
        Assert.Equal(0, await DbAsync(db => db.InventoryTransactions.CountAsync(t => t.BorrowRequestId == r.RequestId)));
    });

    [UiFact]
    public Task F09_main_lab_staff_hands_over_after_the_card_matches() => RunAsync(async page =>
    {
        var r = await RequestAsync(Stage.Accepted, resistors: 5);
        Ui.Factory.CardChecker.StudentCodeOnCard = r.Leader.StudentCode;
        var before = await ResistorsInCabinetAsync();

        await LoginAsync(page, "labstaff01");
        await OpenLabRequestAsync(page, r.Code, "Giao linh kiện");
        await page.GetByRole(AriaRole.Button, new() { Name = "Xác minh và bàn giao" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog, new() { NameRegex = new System.Text.RegularExpressions.Regex("^Giao linh kiện") });
        await UploadPhotoAsync(dialog);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Tiếp tục" }).ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Xác nhận bàn giao" }).ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();

        await EventuallyAsync(() => StatusAsync(r.RequestId), "Borrowing");
        Assert.Equal(before - 5, await ResistorsInCabinetAsync());
        Assert.Equal(1, await DbAsync(db => db.BorrowHandoverPhotos.CountAsync(p => p.BorrowRequestId == r.RequestId && p.PhotoType == "Issue")));
        Assert.Equal(-5, await DbAsync(db => db.InventoryTransactions.Where(t => t.BorrowRequestId == r.RequestId).SumAsync(t => t.QuantityChange)));
        Assert.Equal(1, await DbAsync(db => db.InventoryTransactions.CountAsync(t => t.BorrowRequestId == r.RequestId)));
    });

    [UiFact]
    public Task F09_alternative_card_mismatch_is_handed_over_with_a_reason() => RunAsync(async page =>
    {
        var r = await RequestAsync(Stage.Accepted, resistors: 2);
        Ui.Factory.CardChecker.StudentCodeOnCard = "SE999999";

        await LoginAsync(page, "labstaff01");
        await OpenLabRequestAsync(page, r.Code, "Giao linh kiện");
        await page.GetByRole(AriaRole.Button, new() { Name = "Xác minh và bàn giao" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog, new() { NameRegex = new System.Text.RegularExpressions.Regex("^Giao linh kiện") });
        await UploadPhotoAsync(dialog);
        await dialog.GetByLabel("Lý do xác nhận thủ công").FillAsync("Thẻ bị mờ, đã đối chiếu CCCD của sinh viên");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Tiếp tục" }).ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Xác nhận bàn giao" }).ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();

        await EventuallyAsync(() => StatusAsync(r.RequestId), "Borrowing");
        var overrideReason = await DbAsync(db => db.BorrowHandoverPhotos
            .Where(p => p.BorrowRequestId == r.RequestId && p.PhotoType == "Issue")
            .Select(p => p.OverrideReason).SingleAsync());
        Assert.Contains("Thẻ bị mờ", overrideReason ?? "");
        Assert.Equal(1, await DbAsync(db => db.InventoryTransactions.CountAsync(t => t.BorrowRequestId == r.RequestId)));
        Assert.Equal(-2, await DbAsync(db => db.InventoryTransactions.Where(t => t.BorrowRequestId == r.RequestId).SumAsync(t => t.QuantityChange)));
    });

    [UiFact]
    public Task F12_main_borrower_reads_the_reminder_seven_days_before_the_due_date() => RunAsync(async page =>
    {
        var r = await RequestAsync(Stage.Borrowing);
        await SetDueAsync(r.RequestId, LabWorld.VietnamToday().AddDays(7));
        await RunRemindersAsync();

        await LoginAsync(page, Username(r.Leader));
        await page.GotoAsync("/notifications");
        await Expect(page.GetByText(r.Code).First).ToBeVisibleAsync();
        await Expect(page.GetByText("còn 7 ngày, hãy tạo phiếu trả").First).ToBeVisibleAsync();
    });

    [UiFact]
    public Task F12_alternative_overdue_request_is_listed_as_overdue_to_the_lab() => RunAsync(async page =>
    {
        var r = await RequestAsync(Stage.Borrowing);
        await SetDueAsync(r.RequestId, LabWorld.VietnamToday().AddDays(-3));

        await LoginAsync(page, "labstaff01");
        await page.GotoAsync("/borrow/lab-orders");
        await page.GetByRole(AriaRole.Button, new() { Name = "Quá hạn", Exact = true }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Row).Filter(new() { HasText = r.Code })).ToContainTextAsync("Quá hạn");
    });

    [UiFact]
    public Task F10_main_lab_receives_the_return_and_the_request_is_closed() => RunAsync(async page =>
    {
        var r = await RequestAsync(Stage.ApprovedSlip, resistors: 5);
        var before = await ResistorsInCabinetAsync();

        await LoginAsync(page, "labstaff01");
        await page.GotoAsync($"/borrow/return-slips/{r.SlipId}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Nhận trả", Exact = true }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog, new() { NameRegex = new System.Text.RegularExpressions.Regex("^Nhận trả linh kiện") });
        await UploadPhotoAsync(dialog);
        await Web.SelectAsync(dialog, "Tủ cất vật tư trả về", "Tủ tiêu hao");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Xác nhận", Exact = true }).ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();

        await EventuallyAsync(() => StatusAsync(r.RequestId), "Returned");
        Assert.Equal(before + 5, await ResistorsInCabinetAsync());
        Assert.Equal("Completed", await DbAsync(db => db.BorrowReturnSlips.Where(s => s.ReturnSlipId == r.SlipId).Select(s => s.Status).SingleAsync()));
        var slipItem = await DbAsync(db => db.BorrowReturnSlipItems.SingleAsync(i => i.ReturnSlipId == r.SlipId));
        Assert.Equal(5, slipItem.Quantity);
        Assert.Equal(5, await DbAsync(db => db.BorrowItems.Where(i => i.BorrowRequestId == r.RequestId).SumAsync(i => i.ReturnedQuantity)));
        Assert.Equal(0, await DbAsync(db => db.InventoryTransactions.Where(t => t.BorrowRequestId == r.RequestId).SumAsync(t => t.QuantityChange)));
        Assert.True(await DbAsync(db => db.InventoryTransactions.AnyAsync(t => t.BorrowRequestId == r.RequestId && t.QuantityChange == 5)));
    });

    [UiFact]
    public Task F10_alternative_borrower_sends_a_return_slip_for_every_line() => RunAsync(async page =>
    {
        var r = await RequestAsync(Stage.Borrowing);

        await LoginAsync(page, Username(r.Leader));
        await page.GotoAsync($"/borrow/requests/{r.RequestId}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Trả linh kiện", Exact = true }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog);
        await dialog.GetByRole(AriaRole.Checkbox, new() { Name = "Chọn tất cả" }).CheckAsync();
        await dialog.GetByRole(AriaRole.Textbox, new() { Name = "Số còn lại Điện trở 220 Ohm" }).FillAsync("3");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Gửi phiếu trả" }).ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();

        await EventuallyAsync(() => DbAsync(db => db.BorrowReturnSlips.CountAsync(s => s.BorrowRequestId == r.RequestId)), 1);
    });

    private enum Stage { Submitted, Approved, Accepted, Borrowing, ApprovedSlip }

    private sealed record Request(TestClass Class, TestStudent Leader, string Lecturer, Guid ProjectId, string Title, Guid RequestId, string Code, Guid? SlipId);

    /// <summary>A project of a new class asking for resistors, taken through the API up to the given stage.</summary>
    private async Task<Request> RequestAsync(Stage stage, int resistors = 3)
    {
        var world = await WorldAsync();
        var cls = await world.CreateClassAsync();
        var lecturer = await LecturerUsernameAsync(world, cls.ClassId);
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, resistors));
        var title = await DbAsync(db => db.Projects.Where(p => p.ProjectId == projectId).Select(p => p.Title).SingleAsync());
        var requestId = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);
        var code = await DbAsync(db => db.BorrowRequests.Where(b => b.BorrowRequestId == requestId).Select(b => b.RequestCode).SingleAsync());
        Guid? slipId = null;
        if (stage >= Stage.Approved)
            await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        if (stage >= Stage.Accepted)
            await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, requestId));
        if (stage >= Stage.Borrowing)
        {
            Ui.Factory.CardChecker.StudentCodeOnCard = leader.StudentCode;
            var photo = await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Issue");
            await Api.OkAsync(BorrowSteps.IssueAllAsync(world, requestId, Api.Id(photo, "photoId")));
        }
        if (stage >= Stage.ApprovedSlip)
            slipId = await BorrowSteps.ApprovedReturnSlipAsync(world, leader.Client, requestId);
        return new Request(cls, leader, lecturer, projectId, title, requestId, code, slipId);
    }

    private static async Task OpenProjectReviewAsync(IPage page, string title)
    {
        await page.GotoAsync("/borrow/my-requests");
        await page.GetByRole(AriaRole.Row).Filter(new() { HasText = title }).GetByRole(AriaRole.Button, new() { Name = "Duyệt", Exact = true }).ClickAsync();
    }

    /// <summary>Opens the request in the lab's order list (optionally on another tab) by searching its code.</summary>
    private static async Task OpenLabRequestAsync(IPage page, string code, string? tab)
    {
        await page.GotoAsync("/borrow/lab-orders");
        if (tab != null)
            await page.GetByRole(AriaRole.Tab).Filter(new() { HasText = tab }).ClickAsync();
        await page.GetByRole(AriaRole.Row).Filter(new() { HasText = code }).ClickAsync();
    }

    private static async Task UploadPhotoAsync(ILocator dialog)
    {
        await dialog.Locator("input[type=file]").First.SetInputFilesAsync(new FilePayload
        {
            Name = "ban-giao.jpg",
            MimeType = "image/jpeg",
            Buffer = TestFiles.Jpeg(),
        });
        await Expect(dialog.GetByRole(AriaRole.Button, new() { Name = "Chụp lại" })).ToBeVisibleAsync();
    }

    private Task<string> StatusAsync(Guid requestId)
        => DbAsync(db => db.BorrowRequests.Where(b => b.BorrowRequestId == requestId).Select(b => b.Status).SingleAsync());

    /// <summary>Pickup day of the request in Vietnam time (stored as the start of that day in UTC).</summary>
    private async Task<DateOnly?> PickupDayAsync(Guid requestId)
    {
        var start = await DbAsync(db => db.BorrowRequests.Where(b => b.BorrowRequestId == requestId).Select(b => b.BorrowDate).SingleAsync());
        return start == null ? null : DateOnly.FromDateTime(start.Value.AddHours(7));
    }

    private async Task<int> ResistorsInCabinetAsync()
    {
        var world = await WorldAsync();
        return await DbAsync(db => db.ConsumableStocks.Where(s => s.ComponentId == world.ResistorId && s.CabinetId == world.ConsumableCabinetId).SumAsync(s => s.Quantity));
    }

    private Task SetDueAsync(Guid requestId, DateOnly day) => DbAsync(db => db.BorrowRequests
        .Where(r => r.BorrowRequestId == requestId)
        .ExecuteUpdateAsync(s => s.SetProperty(r => r.DueDate, DateTime.SpecifyKind(day.ToDateTime(new TimeOnly(10, 0)).AddHours(-7), DateTimeKind.Utc))));

    /// <summary>Runs today's reminder job (its worker is off in tests) as if it had not run yet today.</summary>
    private async Task RunRemindersAsync()
    {
        using var scope = Ui.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var (key, value) in new[] { (SystemSettingKeys.BorrowReminderHour, "0"), (SystemSettingKeys.BorrowReminderLastRun, (string?)null) })
        {
            var row = await db.SystemSettings.FirstOrDefaultAsync(s => s.SettingKey == key);
            if (value == null && row != null)
                db.SystemSettings.Remove(row);
            else if (value != null && row == null)
                db.SystemSettings.Add(new SystemSetting { SettingKey = key, SettingValue = value, UpdatedAt = DateTime.UtcNow });
            else if (value != null && row != null)
                row.SettingValue = value;
        }

        await db.SaveChangesAsync();
        await scope.ServiceProvider.GetRequiredService<IBorrowReminderService>().SendDailyRemindersAsync();
    }
}
