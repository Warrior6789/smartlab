using System.Net;
using System.Text.Json;

namespace SmartLab.Tests.Integration.Infrastructure;

/// <summary>An HTTP answer of the API: status code and the { success, message, data, errors } body.</summary>
public sealed class ApiResult
{
    public ApiResult(HttpStatusCode status, JsonElement body)
    {
        Status = status;
        Body = body;
    }

    public HttpStatusCode Status { get; }

    public JsonElement Body { get; }

    public JsonElement Data => Body.GetProperty("data");

    public string Message
    {
        get
        {
            if (Body.ValueKind == JsonValueKind.Object && Body.TryGetProperty("message", out var message)
                && message.ValueKind == JsonValueKind.String)
                return message.GetString()!;
            return string.Empty;
        }
    }

    public override string ToString() => $"{(int)Status} {Body}";
}
