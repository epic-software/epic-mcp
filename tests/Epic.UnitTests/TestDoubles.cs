using Epic.Analysis;
using Epic.Application.Findings;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.UnitTests;

/// <summary>
/// Fails unexpected dependency calls so invalid input cannot silently pass through a broad stub.
/// </summary>
internal sealed class RepositoryDouble : IFindingRepository
{
    internal Func<FindingRegistration, CancellationToken, ValueTask<Finding>> Register { get; set; } = (_, _) => throw new InvalidOperationException("Unexpected registration.");
    internal Func<string, CancellationToken, ValueTask<Finding?>> Get { get; set; } = (_, _) => throw new InvalidOperationException("Unexpected retrieval.");
    internal Func<string?, CancellationToken, ValueTask<IReadOnlyList<Finding>>> Query { get; set; } = (_, _) => throw new InvalidOperationException("Unexpected query.");
    internal int Calls { get; private set; }
    public ValueTask InitializeAsync(CancellationToken cancellationToken) => throw new InvalidOperationException("Unexpected initialization.");
    public ValueTask<Finding> RegisterAsync(FindingRegistration request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        Calls++;
        return Register(request, cancellationToken);
    }
    public ValueTask<Finding?> GetAsync(string id, CancellationToken cancellationToken) { Calls++; return Get(id, cancellationToken); }
    public ValueTask<IReadOnlyList<Finding>> QueryAsync(string? text, CancellationToken cancellationToken) { Calls++; return Query(text, cancellationToken); }
}

internal sealed class AnalyzerDouble(Func<AnalysisRequest, CancellationToken, ValueTask<IReadOnlyList<AnalysisIssue>>> invoke)
    : ICodeAnalyzer, ICodeAnalyzerFactory
{
    internal int FactoryCalls { get; private set; }
    internal int AnalysisCalls { get; private set; }
    public ICodeAnalyzer Create() { FactoryCalls++; return this; }
    public ValueTask<IReadOnlyList<AnalysisIssue>> AnalyzeAsync(AnalysisRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        AnalysisCalls++;
        return invoke(request, cancellationToken);
    }
}

internal sealed class EvaluatorDouble(Func<PromptEvaluationRequest, CancellationToken, ValueTask<PromptEvaluationResult>> invoke) : IPromptEvaluator
{
    internal int Calls { get; private set; }
    public ValueTask<PromptEvaluationResult> EvaluateAsync(PromptEvaluationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        Calls++;
        return invoke(request, cancellationToken);
    }
}

internal sealed class ModuleDouble(string id, McpFeature[] features, ModuleCapability[]? capabilities = null) : IMcpModule
{
    public string Id => id;
    public IReadOnlyCollection<McpFeature> Features => features;
    public IReadOnlyCollection<ModuleCapability> Capabilities => capabilities ?? [];
    public void ConfigureServices(IServiceCollection services) => throw new InvalidOperationException("Metadata must not register services.");
    public void ConfigureMcp(IMcpServerBuilder server) => throw new InvalidOperationException("Metadata must not register primitives.");
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) => throw new InvalidOperationException("Metadata must not initialize.");
}
