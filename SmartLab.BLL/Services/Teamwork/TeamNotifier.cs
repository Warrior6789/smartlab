using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SmartLab.BLL.Constants;
using SmartLab.BLL.Interfaces.Notifications;
using SmartLab.BLL.Interfaces.Teamwork;
using SmartLab.DAL.Entities;
using SmartLab.DAL.UnitOfWork;

namespace SmartLab.BLL.Services.Teamwork;

public class TeamNotifier(
    IUnitOfWork uow, INotificationSender notifications, ILogger<TeamNotifier> logger) : ITeamNotifier
{
    public async Task InvitationSentAsync(Guid teamId, Guid studentProfileId, CancellationToken ct = default)
    {
        try
        {
            var team = await uow.Repository<Team>().QueryNoTracking().Where(t => t.TeamId == teamId)
                .Select(t => new { t.TeamName, LeaderName = t.Leader.User.FullName }).SingleAsync(ct);
            var studentUserId = await uow.Repository<StudentProfile>().QueryNoTracking()
                .Where(s => s.StudentProfileId == studentProfileId)
                .Select(s => s.UserId).SingleAsync(ct);

            await SendAsync(studentUserId, teamId, $"SmartLab - {team.LeaderName} mời bạn vào {team.TeamName}");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not notify invitation for team {TeamId}", teamId);
        }
    }

    public async Task InvitationAnsweredAsync(Guid teamId, Guid studentProfileId, bool accepted, CancellationToken ct = default)
    {
        try
        {
            var team = await uow.Repository<Team>().QueryNoTracking().Where(t => t.TeamId == teamId)
                .Select(t => new { t.TeamName, t.Leader.UserId }).SingleAsync(ct);
            var studentName = await uow.Repository<StudentProfile>().QueryNoTracking()
                .Where(s => s.StudentProfileId == studentProfileId)
                .Select(s => s.User.FullName).SingleAsync(ct);

            var action = accepted ? "đã chấp nhận" : "đã từ chối";
            await SendAsync(team.UserId, teamId, $"SmartLab - {studentName} {action} lời mời vào {team.TeamName}");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not notify invitation answer for team {TeamId}", teamId);
        }
    }

    public async Task MemberRemovedAsync(Guid teamId, Guid studentProfileId, CancellationToken ct = default)
    {
        try
        {
            var studentUserId = await uow.Repository<StudentProfile>().QueryNoTracking()
                .Where(s => s.StudentProfileId == studentProfileId)
                .Select(s => s.UserId).SingleAsync(ct);
            await SendAsync(studentUserId, teamId, "SmartLab - Thông báo thay đổi thành viên nhóm");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not notify member removal for team {TeamId}", teamId);
        }
    }

    public async Task LeaderTransferredAsync(Guid teamId, Guid oldLeaderId, Guid newLeaderId, CancellationToken ct = default)
    {
        try
        {
            var recipientIds = await uow.Repository<StudentProfile>().QueryNoTracking()
                .Where(s => s.StudentProfileId == oldLeaderId || s.StudentProfileId == newLeaderId
                            || s.TeamMembers.Any(m => m.TeamId == teamId && m.Status == TeamMemberStatuses.Accepted))
                .Select(s => s.UserId).ToListAsync(ct);
            foreach (var recipientId in recipientIds)
                await SendAsync(recipientId, teamId, "SmartLab - Chuyển quyền trưởng nhóm");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not notify leader transfer for team {TeamId}", teamId);
        }
    }

    public async Task LeaderTransferRequestedAsync(Guid teamId, Guid studentProfileId, CancellationToken ct = default)
    {
        try
        {
            var teamName = await uow.Repository<Team>().QueryNoTracking().Where(t => t.TeamId == teamId)
                .Select(t => t.TeamName).SingleAsync(ct);
            var studentUserId = await uow.Repository<StudentProfile>().QueryNoTracking()
                .Where(s => s.StudentProfileId == studentProfileId)
                .Select(s => s.UserId).SingleAsync(ct);

            await SendAsync(studentUserId, teamId, $"SmartLab - Bạn được đề nghị làm trưởng nhóm {teamName}");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not notify leader transfer request for team {TeamId}", teamId);
        }
    }

    public async Task LeaderTransferRejectedAsync(Guid teamId, Guid studentProfileId, CancellationToken ct = default)
    {
        try
        {
            var team = await uow.Repository<Team>().QueryNoTracking().Where(t => t.TeamId == teamId)
                .Select(t => new { t.TeamName, t.Leader.UserId }).SingleAsync(ct);
            var studentName = await uow.Repository<StudentProfile>().QueryNoTracking()
                .Where(s => s.StudentProfileId == studentProfileId)
                .Select(s => s.User.FullName).SingleAsync(ct);

            await SendAsync(team.UserId, teamId, $"SmartLab - {studentName} từ chối làm trưởng nhóm {team.TeamName}");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not notify leader transfer answer for team {TeamId}", teamId);
        }
    }

    private Task SendAsync(Guid userId, Guid teamId, string subject)
        => notifications.SendAsync(userId, subject, NotificationRefTypes.Team, teamId);
}
