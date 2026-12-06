using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace SmartLab.Tests.Integration.Infrastructure;

/// <summary>Calls the API the way the web and mobile apps do: JSON in, ApiResponse out.</summary>
public static class Api
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static Task<ApiResult> GetAsync(HttpClient client, string url) => SendAsync(client, HttpMethod.Get, url, null);

    public static Task<ApiResult> PostAsync(HttpClient client, string url, object? body = null)
        => SendAsync(client, HttpMethod.Post, url, body);

    public static Task<ApiResult> PutAsync(HttpClient client, string url, object? body = null)
        => SendAsync(client, HttpMethod.Put, url, body);

    public static async Task<ApiResult> SendAsync(HttpClient client, HttpMethod method, string url, object? body)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is HttpContent content)
            request.Content = content;
        else if (body != null)
            request.Content = JsonContent.Create(body, options: Json);

        using var response = await client.SendAsync(request);
        return await ReadAsync(response);
    }

    /// <summary>Data of a successful answer; fails the test with the API message otherwise.</summary>
    public static async Task<JsonElement> OkAsync(Task<ApiResult> call)
    {
        var result = await call;
        Assert.True((int)result.Status < 300, $"Expected success, got {result}");
        return result.Data;
    }

    public static async Task<HttpClient> LoginAsync(ApiFactory factory, string identifier, string password)
    {
        var client = factory.CreateClient();
        var data = await OkAsync(PostAsync(client, "/api/auth/login", new { identifier, password }));
        var token = data.GetProperty("accessToken").GetString();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public static Guid Id(JsonElement element, string property) => Field(element, property).GetGuid();

    public static string Text(JsonElement element, string property) => Field(element, property).GetString() ?? string.Empty;

    public static JsonElement Field(JsonElement element, string property)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value))
            return value;

        Assert.Fail($"No \"{property}\" in {element}");
        return default;
    }

    private static async Task<ApiResult> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        var body = default(JsonElement);
        if (!string.IsNullOrWhiteSpace(text))
        {
            try
            {
                body = JsonDocument.Parse(text).RootElement.Clone();
            }
            catch (JsonException)
            {
                body = JsonDocument.Parse(JsonSerializer.Serialize(new { message = text })).RootElement.Clone();
            }
        }

        if (response.StatusCode == HttpStatusCode.NoContent)
            body = default;

        return new ApiResult(response.StatusCode, body);
    }
}
