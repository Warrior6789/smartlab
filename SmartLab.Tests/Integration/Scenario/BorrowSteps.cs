using System.Net.Http.Headers;
using System.Text.Json;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Support;

namespace SmartLab.Tests.Integration.Scenario;

/// <summary>The steps of MF3 to MF6 as the lecturer, the lab staff and the student do them in the apps.</summary>
public static class BorrowSteps
{
    public static Task<ApiResult> ApproveAsync(HttpClient lecturer, Guid projectId, string? comment = null, params (Guid ComponentId, int Quantity)[] adjustments)
        => Api.PostAsync(lecturer, $"/api/projects/{projectId}/approve", new
        {
            comment,
            adjustments = adjustments.Select(a => new { componentId = a.ComponentId, quantity = a.Quantity }).ToArray(),
        });

    public static async Task<Guid> BorrowRequestIdAsync(HttpClient client, Guid projectId)
    {
        var project = await Api.OkAsync(Api.GetAsync(client, $"/api/projects/{projectId}"));
        var requests = Api.Field(project, "borrowRequests").EnumerateArray().ToList();
        Assert.NotEmpty(requests);
        return Api.Id(requests[^1], "borrowRequestId");
    }

    public static Task<JsonElement> DetailAsync(HttpClient client, Guid borrowRequestId)
        => Api.OkAsync(Api.GetAsync(client, $"/api/borrow-requests/{borrowRequestId}"));

    public static async Task<string> StatusAsync(HttpClient client, Guid borrowRequestId)
        => Api.Text(await DetailAsync(client, borrowRequestId), "status");

    public static Task<ApiResult> LabAcceptAsync(HttpClient labStaff, Guid borrowRequestId)
        => Api.PostAsync(labStaff, $"/api/borrow-requests/{borrowRequestId}/lab-accept", new { pickupDate = DateTime.UtcNow });

    /// <summary>Handover or return photo (a tiny JPEG); returns the photo id.</summary>
    public static async Task<JsonElement> UploadPhotoAsync(HttpClient labStaff, Guid borrowRequestId, string photoType, Guid? returnSlipId = null)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(TestFiles.Jpeg());
        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(file, "File", "ban-giao.jpg");
        form.Add(new StringContent(photoType), "PhotoType");
        if (returnSlipId.HasValue)
            form.Add(new StringContent(returnSlipId.Value.ToString()), "ReturnSlipId");

        return await Api.OkAsync(Api.PostAsync(labStaff, $"/api/borrow-requests/{borrowRequestId}/photos", form));
    }

    /// <summary>Available units of a component in the lab, as the lab staff picks them from the cabinet.</summary>
    public static async Task<List<Guid>> AvailableUnitsAsync(HttpClient labStaff, Guid componentId, Guid roomId, int count)
    {
        var page = await Api.OkAsync(Api.GetAsync(labStaff,
            $"/api/component-items?componentId={componentId}&roomId={roomId}&status=Available&size=100"));
        var units = Api.Field(page, "items").EnumerateArray().Select(i => Api.Id(i, "itemId")).Take(count).ToList();
        Assert.Equal(count, units.Count);
        return units;
    }

    /// <summary>Hands over every line: consumables by quantity, reusable lines with units from the cabinet.</summary>
    public static async Task<ApiResult> IssueAllAsync(LabWorld world, Guid borrowRequestId, Guid photoId)
    {
        var detail = await DetailAsync(world.LabStaff, borrowRequestId);
        var units = new List<object>();
        foreach (var item in Api.Field(detail, "items").EnumerateArray())
        {
            if (Api.Text(item, "trackingType") == "CONSUMABLE")
                continue;
            var quantity = Api.Field(item, "quantity").GetInt32();
            var ids = await AvailableUnitsAsync(world.LabStaff, Api.Id(item, "componentId"), world.RoomId, quantity);
            units.Add(new { borrowItemId = Api.Id(item, "borrowItemId"), itemIds = ids });
        }

        return await Api.PostAsync(world.LabStaff, $"/api/borrow-requests/{borrowRequestId}/issue", new { photoId, units });
    }

    /// <summary>Student → lab: return slip for every line still out, approved by the lab for today.</summary>
    public static async Task<Guid> ApprovedReturnSlipAsync(LabWorld world, HttpClient student, Guid borrowRequestId)
    {
        var detail = await DetailAsync(student, borrowRequestId);
        var lines = Api.Field(detail, "items").EnumerateArray().Select(item =>
        {
            if (Api.Text(item, "trackingType") == "CONSUMABLE")
                return (object)new { borrowItemId = Api.Id(item, "borrowItemId"), quantity = Api.Field(item, "quantity").GetInt32() };
            return new { borrowItemId = Api.Id(item, "borrowItemId") };
        }).ToArray();
        var slip = await Api.OkAsync(Api.PostAsync(student, $"/api/borrow-requests/{borrowRequestId}/return-slips", new { lines }));
        var slipId = Api.Id(slip, "returnSlipId");

        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/return-slips/{slipId}/approve",
            new { appointmentDate = DateTime.UtcNow }));
        return slipId;
    }

    /// <summary>The lab receives everything on the slip in good condition; consumables go back to the consumable cabinet.</summary>
    public static async Task<ApiResult> ReturnAllAsync(LabWorld world, Guid borrowRequestId, Guid slipId)
    {
        var photo = await UploadPhotoAsync(world.LabStaff, borrowRequestId, "Return", slipId);
        var detail = await DetailAsync(world.LabStaff, borrowRequestId);
        var lines = Api.Field(detail, "items").EnumerateArray().Select(item =>
        {
            if (Api.Text(item, "trackingType") == "CONSUMABLE")
                return (object)new { borrowItemId = Api.Id(item, "borrowItemId"), returnedQuantity = Api.Field(item, "quantity").GetInt32() };
            return new { borrowItemId = Api.Id(item, "borrowItemId"), condition = "Good" };
        }).ToArray();

        return await Api.PostAsync(world.LabStaff, $"/api/borrow-requests/{borrowRequestId}/return", new
        {
            photoId = Api.Id(photo, "photoId"),
            cabinetId = world.ConsumableCabinetId,
            returnSlipId = slipId,
            lines,
        });
    }
}
