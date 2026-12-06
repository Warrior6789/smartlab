using SmartLab.BLL.External.Ai;

namespace SmartLab.Tests.Integration.Fakes;

/// <summary>Plays the AI that reads the student card on a handover photo; a test sets the code it "sees".</summary>
public class FakeStudentCardChecker : IStudentCardChecker
{
    public string? StudentCodeOnCard { get; set; }

    public Task<StudentCardReading?> ReadAsync(byte[] image, string mimeType, CancellationToken ct = default)
        => Task.FromResult<StudentCardReading?>(Reading());

    public Task<HandoverReading?> ReadHandoverAsync(
        byte[] image, string mimeType, IReadOnlyList<ListedComponent> components, CancellationToken ct = default)
        => Task.FromResult<HandoverReading?>(Reading());

    private HandoverReading Reading() => new()
    {
        IsStudentCard = StudentCodeOnCard != null,
        StudentCode = StudentCodeOnCard,
    };
}
