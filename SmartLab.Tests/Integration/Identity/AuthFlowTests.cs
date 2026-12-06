using System.Net;
using SmartLab.Tests.Integration.Infrastructure;

namespace SmartLab.Tests.Integration.Identity;

[Collection(ApiCollection.Name)]
public class AuthFlowTests
{
    private readonly ApiFactory _factory;

    public AuthFlowTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Wrong_password_is_refused()
    {
        await _factory.WorldAsync();

        var result = await Api.PostAsync(_factory.CreateClient(), "/api/auth/login", new { identifier = "kho01", password = "SaiMatKhau1" });

        Assert.Equal(HttpStatusCode.Unauthorized, result.Status);
        Assert.False(string.IsNullOrEmpty(result.Message));
    }

    [Fact]
    public async Task Login_works_with_email_or_username()
    {
        await _factory.WorldAsync();

        await Api.LoginAsync(_factory, "kho01", ApiFactory.UserPassword);
        await Api.LoginAsync(_factory, "KHO01@smartlab.test", ApiFactory.UserPassword);
    }

    [Fact]
    public async Task Forgot_password_emails_a_code_that_resets_the_password()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var student = await cls.CreateStudentAsync();
        var me = await Api.OkAsync(Api.GetAsync(student.Client, "/api/auth/me"));
        var email = Api.Text(me, "email");
        var anonymous = _factory.CreateClient();

        await Api.OkAsync(Api.PostAsync(anonymous, "/api/auth/forgot-password", new { email }));
        var code = _factory.Emails.LastCodeFor(email);
        Assert.NotNull(code);

        var wrong = await Api.PostAsync(anonymous, "/api/auth/reset-password", new { email, code = "000000", newPassword = "MatKhauMoi9" });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.Status);

        await Api.OkAsync(Api.PostAsync(anonymous, "/api/auth/reset-password", new { email, code, newPassword = "MatKhauMoi9" }));
        await Api.LoginAsync(_factory, email, "MatKhauMoi9");
        var old = await Api.PostAsync(anonymous, "/api/auth/login", new { identifier = email, password = ApiFactory.UserPassword });
        Assert.Equal(HttpStatusCode.Unauthorized, old.Status);
    }

    [Fact]
    public async Task Forgot_password_for_unknown_email_looks_the_same_but_sends_nothing()
    {
        var email = $"khongco{Guid.NewGuid():N}@smartlab.test";

        var result = await Api.PostAsync(_factory.CreateClient(), "/api/auth/forgot-password", new { email });

        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Null(_factory.Emails.LastCodeFor(email));
    }

    [Fact]
    public async Task Forgot_password_rejects_email_without_domain_dot()
    {
        var result = await Api.PostAsync(_factory.CreateClient(), "/api/auth/forgot-password", new { email = "abc@xyz" });

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
    }

    [Fact]
    public async Task Changing_password_signs_out_other_sessions()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var student = await cls.CreateStudentAsync();
        var me = await Api.OkAsync(Api.GetAsync(student.Client, "/api/auth/me"));
        var otherDevice = await Api.LoginAsync(_factory, Api.Text(me, "email"), ApiFactory.UserPassword);

        await Api.OkAsync(Api.PutAsync(student.Client, "/api/auth/me/password",
            new { currentPassword = ApiFactory.UserPassword, newPassword = "DoiMatKhau8" }));

        var result = await Api.GetAsync(otherDevice, "/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, result.Status);
    }
}
