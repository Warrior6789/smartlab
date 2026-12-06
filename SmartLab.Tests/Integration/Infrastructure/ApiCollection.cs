namespace SmartLab.Tests.Integration.Infrastructure;

/// <summary>All integration tests share one container and one API, started once per run.</summary>
[CollectionDefinition(Name)]
public class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "Api";
}
