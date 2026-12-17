using Microsoft.EntityFrameworkCore;
using SmartLab.BLL.Constants;
using SmartLab.DAL.Entities;
using SmartLab.DAL.UnitOfWork;

namespace SmartLab.BLL.Services.Academic;

/// <summary>Borrow requests waiting for a lecturer follow the class: whoever is its lecturer decides them.</summary>
internal static class PendingApprovals
{
    /// <summary>The borrow requests of a class still waiting for the lecturer, so a new lecturer can be told about them.</summary>
    public static Task<List<Guid>> WaitingInClassAsync(IUnitOfWork uow, Guid classId, CancellationToken ct)
        => uow.Repository<BorrowRequest>().QueryNoTracking()
            .Where(r => r.ClassId == classId && r.Status == BorrowRequestStatuses.Pending)
            .Select(r => r.BorrowRequestId)
            .ToListAsync(ct);
}
