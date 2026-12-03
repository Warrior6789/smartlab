using SmartLab.DAL.Entities;

namespace SmartLab.BLL.Services.Teamwork;

/// <summary>The leader hand-over waiting for a member to accept (teams.pending_leader_id).</summary>
internal static class TeamLeaderTransfer
{
    /// <summary>Drops the pending hand-over when it was for this student, who is leaving the team.</summary>
    public static void CancelIfFor(Team team, Guid studentId)
    {
        if (team.PendingLeaderId != studentId)
            return;

        team.PendingLeaderId = null;
        team.LeaderTransferRequestedAt = null;
    }
}
