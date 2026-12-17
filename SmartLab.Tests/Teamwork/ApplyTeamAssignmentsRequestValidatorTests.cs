using SmartLab.BLL.DTOs.Teamwork;
using SmartLab.BLL.Validators.Teamwork;
using SmartLab.Tests.Support;

namespace SmartLab.Tests.Teamwork;

public class ApplyTeamAssignmentsRequestValidatorTests
{
    [Fact]
    public void Nothing_to_apply_is_refused()
    {
        var result = new ApplyTeamAssignmentsRequestValidator().Validate(new ApplyTeamAssignmentsRequest());

        ValidationAssert.HasMessage(result, "Chưa có sinh viên nào được xếp nhóm");
    }

    [Fact]
    public void New_team_leader_must_be_a_member()
    {
        var request = new ApplyTeamAssignmentsRequest
        {
            NewTeams =
            {
                new NewTeamAssignment
                {
                    TeamName = "Nhóm 7",
                    LeaderStudentProfileId = Guid.NewGuid(),
                    StudentProfileIds = { Guid.NewGuid(), Guid.NewGuid() },
                },
            },
        };

        var result = new ApplyTeamAssignmentsRequestValidator().Validate(request);

        ValidationAssert.HasMessage(result, "Trưởng nhóm phải nằm trong danh sách thành viên của nhóm mới");
    }

    [Fact]
    public void New_team_needs_a_name()
    {
        var leader = Guid.NewGuid();
        var request = new ApplyTeamAssignmentsRequest
        {
            NewTeams = { new NewTeamAssignment { TeamName = "", LeaderStudentProfileId = leader, StudentProfileIds = { leader } } },
        };

        var result = new ApplyTeamAssignmentsRequestValidator().Validate(request);

        ValidationAssert.HasMessage(result, "Tên nhóm không được để trống");
    }

    [Fact]
    public void Accepts_new_team_and_students_added_to_existing_team()
    {
        var leader = Guid.NewGuid();
        var request = new ApplyTeamAssignmentsRequest
        {
            ExistingTeams = { new ExistingTeamAssignment { TeamId = Guid.NewGuid(), StudentProfileIds = { Guid.NewGuid() } } },
            NewTeams = { new NewTeamAssignment { TeamName = "Nhóm 7", LeaderStudentProfileId = leader, StudentProfileIds = { leader, Guid.NewGuid() } } },
        };

        ValidationAssert.IsValid(new ApplyTeamAssignmentsRequestValidator().Validate(request));
    }
}
