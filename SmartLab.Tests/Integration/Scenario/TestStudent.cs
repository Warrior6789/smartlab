namespace SmartLab.Tests.Integration.Scenario;

public sealed record TestStudent(HttpClient Client, Guid UserId, Guid StudentProfileId, string StudentCode);
