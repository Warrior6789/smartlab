using SmartLab.BLL.DTOs.Academic;
using SmartLab.BLL.DTOs.ClassSetupDTO;
using SmartLab.BLL.DTOs.Identity;
using SmartLab.BLL.Validators.Academic;
using SmartLab.BLL.Validators.ClassSetup;
using SmartLab.BLL.Validators.Identity;

namespace SmartLab.Tests.Identity;

/// <summary>Every form that takes an email needs a domain with a dot, like the web and the mobile app.</summary>
public class EmailFormatTests
{
    [Theory]
    [InlineData("sv01@fpt.edu.vn")]
    [InlineData("a.b+c@gmail.com")]
    [InlineData("HOA@SMARTLAB.VN")]
    public void Accepts_valid_email(string email)
    {
        var result = new ForgotPasswordRequestValidator().Validate(new ForgotPasswordRequest { Email = email });

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("abc@xyz")]
    [InlineData("abc xyz@gmail.com")]
    [InlineData("abc@")]
    [InlineData("@gmail.com")]
    [InlineData("abcgmail.com")]
    [InlineData("abc@@gmail.com")]
    [InlineData("abc@gmail.")]
    public void Rejects_invalid_email(string email)
    {
        var result = new ForgotPasswordRequestValidator().Validate(new ForgotPasswordRequest { Email = email });

        Assert.Equal("Email không hợp lệ", Assert.Single(result.Errors).ErrorMessage);
    }

    [Fact]
    public void Requires_email()
    {
        var result = new ForgotPasswordRequestValidator().Validate(new ForgotPasswordRequest { Email = "" });

        Assert.Equal("Email là bắt buộc", Assert.Single(result.Errors).ErrorMessage);
    }

    [Fact]
    public void Create_user_rejects_email_without_dot()
    {
        var result = new CreateUserRequestValidator().Validate(new CreateUserRequest { Email = "abc@xyz" });

        Assert.Contains(result.Errors, e => e.PropertyName == "Email" && e.ErrorMessage == "Email không hợp lệ");
    }

    [Fact]
    public void Add_class_student_rejects_email_without_dot()
    {
        var request = new AddClassStudentRequest { Email = "abc@xyz", StudentCode = "SE180001", FullName = "Nguyễn Văn A" };

        var result = new AddClassStudentRequestValidator().Validate(request);

        Assert.Contains(result.Errors, e => e.PropertyName == "Email" && e.ErrorMessage == "Email sai định dạng");
    }

    [Fact]
    public void Assign_instructor_rejects_email_without_dot()
    {
        var request = new AssignInstructorRequest
        {
            ClassId = Guid.NewGuid(),
            InstructorCode = "GV001",
            FullName = "Trần Thị B",
            Email = "abc@xyz",
        };

        var result = new AssignInstructorRequestValidator().Validate(request);

        Assert.Contains(result.Errors, e => e.PropertyName == "Email" && e.ErrorMessage == "Email không hợp lệ");
    }
}
