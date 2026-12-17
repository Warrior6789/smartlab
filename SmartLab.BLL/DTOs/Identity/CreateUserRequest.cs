namespace SmartLab.BLL.DTOs.Identity;

public class CreateUserRequest
{
    public string Username { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }

    /// <summary>LabStaff, InventoryManager, Lecturer or Student (admin is seeded).</summary>
    public string Role { get; set; } = string.Empty;

    /// <summary>Required when Role is Lecturer.</summary>
    public string? InstructorCode { get; set; }
    public string? AcademicTitle { get; set; }

    /// <summary>Required when Role is Student.</summary>
    public string? StudentCode { get; set; }
    public string? Major { get; set; }
    public string? Cohort { get; set; }

    /// <summary>Optional class to enroll a newly created Student into immediately.</summary>
    public Guid? ClassId { get; set; }
}
