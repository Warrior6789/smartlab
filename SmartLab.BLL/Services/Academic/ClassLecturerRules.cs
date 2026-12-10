using Microsoft.EntityFrameworkCore;
using SmartLab.BLL.Common.Exceptions;
using SmartLab.DAL.Entities;
using SmartLab.DAL.UnitOfWork;

namespace SmartLab.BLL.Services.Academic;

/// <summary>When the lecturer of a class may be replaced.</summary>
internal static class ClassLecturerRules
{
    /// <summary>
    /// 400 when the class already has a team: its lecturer reviews the projects and borrow requests of those teams.
    /// Not 409, which the web page reads as "ask the Admin to confirm the replacement".
    /// </summary>
    public static async Task EnsureCanReplaceAsync(IUnitOfWork uow, Guid classId, CancellationToken ct)
    {
        var hasTeams = await uow.Repository<Team>().QueryNoTracking().AnyAsync(t => t.ClassId == classId, ct);
        if (hasTeams)
            throw new BadRequestException("Lớp đã có nhóm nên không đổi giảng viên được.");
    }
}
