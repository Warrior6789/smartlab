using SmartLab.BLL.External.Ai;

namespace SmartLab.Tests.Integration.Fakes;

/// <summary>Returns no suggestions, so tests never call Gemini or Groq.</summary>
public class FakeAiComponentAdvisor : IAiComponentAdvisor
{
    public Task<AiComponentAdvice> AdviseAsync(string projectDescription, IReadOnlyList<AiCatalogItem> catalog, CancellationToken ct = default)
        => Task.FromResult(new AiComponentAdvice());
}
