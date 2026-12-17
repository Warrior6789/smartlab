using System.Net;
using System.Net.Http.Headers;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;
using SmartLab.Tests.Support;

namespace SmartLab.Tests.Integration.Academic;

/// <summary>The final submission needs a PDF report, and the lecturer accepts it only after everything is returned.</summary>
[Collection(ApiCollection.Name)]
public class FinalSubmissionTests
{
    private readonly ApiFactory _factory;

    public FinalSubmissionTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static Task<ApiResult> UploadReportAsync(TestStudent leader, Guid projectId, byte[] content, string fileName)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "File", fileName);
        return Api.PutAsync(leader.Client, $"/api/projects/{projectId}/report", form);
    }

    [Fact]
    public async Task Submission_needs_the_pdf_report()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 1));
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));

        var result = await Api.PostAsync(leader.Client, $"/api/projects/{projectId}/final-submission", new { });

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
        Assert.Contains("báo cáo", result.Message);
    }

    [Fact]
    public async Task Renamed_file_is_not_a_pdf_report()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 1));
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));

        var result = await UploadReportAsync(leader, projectId, TestFiles.Docx(), "bao-cao.pdf");

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
    }

    [Fact]
    public async Task Lecturer_accepts_only_after_everything_is_returned()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 1));
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);
        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, requestId));
        _factory.CardChecker.StudentCodeOnCard = leader.StudentCode;
        var photo = await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Issue");
        await Api.OkAsync(BorrowSteps.IssueAllAsync(world, requestId, Api.Id(photo, "photoId")));

        await Api.OkAsync(UploadReportAsync(leader, projectId, TestFiles.Pdf(), "bao-cao.pdf"));
        await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/projects/{projectId}/final-submission", new { }));

        var early = await Api.PostAsync(cls.Lecturer, $"/api/projects/{projectId}/final-submission/approve", new { comment = "Tốt" });
        Assert.Equal(HttpStatusCode.Conflict, early.Status);

        var slipId = await BorrowSteps.ApprovedReturnSlipAsync(world, leader.Client, requestId);
        await Api.OkAsync(BorrowSteps.ReturnAllAsync(world, requestId, slipId));

        await Api.OkAsync(Api.PostAsync(cls.Lecturer, $"/api/projects/{projectId}/final-submission/approve", new { comment = "Tốt" }));
        var project = await Api.OkAsync(Api.GetAsync(leader.Client, $"/api/projects/{projectId}"));
        Assert.Equal("Accepted", Api.Text(project, "finalStatus"));
    }

    [Fact]
    public async Task Returning_the_submission_needs_a_reason()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 1));
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        await Api.OkAsync(UploadReportAsync(leader, projectId, TestFiles.Pdf(), "bao-cao.pdf"));
        await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/projects/{projectId}/final-submission", new { }));

        var empty = await Api.PostAsync(cls.Lecturer, $"/api/projects/{projectId}/final-submission/reject", new { comment = "" });
        Assert.Equal(HttpStatusCode.BadRequest, empty.Status);
        Assert.Contains("Vui lòng nhập nhận xét khi trả bài", empty.Body.ToString());

        await Api.OkAsync(Api.PostAsync(cls.Lecturer, $"/api/projects/{projectId}/final-submission/reject", new { comment = "Thiếu sơ đồ mạch" }));
        var project = await Api.OkAsync(Api.GetAsync(leader.Client, $"/api/projects/{projectId}"));
        Assert.Equal("Returned", Api.Text(project, "finalStatus"));
    }
}
