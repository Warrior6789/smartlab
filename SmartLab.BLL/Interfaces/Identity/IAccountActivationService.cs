using SmartLab.BLL.DTOs.Identity;
using SmartLab.DAL.Entities;

namespace SmartLab.BLL.Interfaces.Identity;

/// <summary>New accounts made from a class roster are inactive until their owner first logs in with the emailed password.</summary>
public interface IAccountActivationService
{
    /// <summary>
    /// Makes a user that is not saved yet wait for activation. The caller saves the user,
    /// then calls <see cref="SendEmailAsync"/>.
    /// </summary>
    void Prepare(User user);

    /// <summary>Emails the username and the password.</summary>
    Task SendEmailAsync(User user, string password, CancellationToken ct = default);

    /// <summary>
    /// Sends a new password to an account that waits for activation. 409 when the
    /// account is already active or locked, 400 when the last email is less than a minute old.
    /// </summary>
    Task ResendAsync(Guid userId, CancellationToken ct = default);

    /// <summary>
    /// Admin activates an account that waits for activation without the email, e.g. the address is wrong: the account gets the
    /// temporary password and must change it at first login. 409 when the account is already
    /// active or locked.
    /// </summary>
    Task ActivateByAdminAsync(Guid userId, ActivateUserRequest request, CancellationToken ct = default);

    /// <summary>
    /// Admin activates every student of the class whose account waits for activation, all with the same temporary password
    /// that must be changed at first login. Locked accounts and active ones are left as they are. 404 when the class is unknown.
    /// </summary>
    Task<ActivateClassResponse> ActivateClassAsync(Guid classId, ActivateUserRequest request, CancellationToken ct = default);
}
