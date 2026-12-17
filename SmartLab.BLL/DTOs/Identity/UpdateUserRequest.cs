namespace SmartLab.BLL.DTOs.Identity;

/// <summary>Admin fixes a user's contact details and, for a student, the student code (MSSV); the username never changes.</summary>
public class UpdateUserRequest
{
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }

    /// <summary>New student code; only for accounts with a student profile. Null or empty keeps the current one.</summary>
    public string? StudentCode { get; set; }

    /// <summary>Optional account active status; null keeps the current status.</summary>
    public bool? IsActive { get; set; }
}
