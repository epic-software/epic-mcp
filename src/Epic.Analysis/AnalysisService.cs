using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Epic.Analysis;

/// <summary>
/// Carries caller code without creating a durable Finding.
/// </summary>
/// <param name="Code">C# source; the adapter requires nonblank text of at most 1,000,000 UTF-16 units.</param>
public sealed record AnalysisRequest(string Code);
/// <summary>
/// Preserves external diagnostic fields so callers can locate and classify a syntax issue.
/// </summary>
/// <param name="Code">Roslyn diagnostic ID.</param>
/// <param name="Message">Diagnostic text; language may follow the current process culture.</param>
/// <param name="Severity">Roslyn severity name.</param>
/// <param name="Line">One-based source line.</param>
/// <param name="Column">One-based UTF-16 source column.</param>
public sealed record AnalysisIssue(string Code, string Message, string Severity, int Line, int Column);
/// <summary>
/// Identifies a completed process-local analysis without implying durable storage.
/// </summary>
/// <param name="Id">Generated 32-character GUID in N format.</param>
/// <param name="Issues">Ordered syntax diagnostics returned by the adapter.</param>
public sealed record AnalysisResult(string Id, IReadOnlyList<AnalysisIssue> Issues);

/// <summary>
/// Keeps external syntax analysis behind an application-owned port.
/// </summary>
public interface ICodeAnalyzer
{
    /// <summary>
    /// Analyzes one caller request without registering Findings.
    /// </summary>
    /// <param name="request">Non-null caller-owned source request.</param>
    /// <param name="cancellationToken">Caller cancellation forwarded into analysis work.</param>
    /// <returns>Ordered syntax issues; empty for syntax-valid source.</returns>
    /// <exception cref="ArgumentException">Input is blank or exceeds the adapter limit.</exception>
    /// <exception cref="OperationCanceledException">Analysis observes cancellation.</exception>
    ValueTask<IReadOnlyList<AnalysisIssue>> AnalyzeAsync(AnalysisRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// Avoids capturing a potentially stateful external analyzer in a singleton orchestrator.
/// </summary>
public interface ICodeAnalyzerFactory
{
    /// <summary>
    /// Creates an analyzer for one operation.
    /// </summary>
    /// <returns>A fresh baseline Roslyn adapter; ownership lasts for the operation.</returns>
    ICodeAnalyzer Create();
}

/// <summary>
/// Constructs per-operation adapters instead of sharing external analysis state.
/// </summary>
internal sealed class RoslynCodeAnalyzerFactory : ICodeAnalyzerFactory
{
    /// <inheritdoc/>
    public ICodeAnalyzer Create() => new RoslynCodeAnalyzer();
}
/// <summary>
/// Adapts Roslyn syntax diagnostics without claiming semantic or security analysis.
/// </summary>
/// <remarks>
/// Parses synchronously and forwards cancellation. Validation precedes cancellation. Diagnostic text may be culture-dependent; IDs, severity and source positions carry stable meaning.
/// </remarks>
internal sealed class RoslynCodeAnalyzer : ICodeAnalyzer
{
    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<AnalysisIssue>> AnalyzeAsync(AnalysisRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Code);
        if (request.Code.Length > 1_000_000) throw new ArgumentException("Code exceeds 1,000,000 characters.");
        cancellationToken.ThrowIfCancellationRequested();
        var tree = CSharpSyntaxTree.ParseText(request.Code, cancellationToken: cancellationToken);
        var issues = tree.GetDiagnostics(cancellationToken).Select(diagnostic =>
        {
            var position = diagnostic.Location.GetLineSpan().StartLinePosition;
            return new AnalysisIssue(diagnostic.Id, diagnostic.GetMessage(), diagnostic.Severity.ToString(),
                position.Line + 1, position.Character + 1);
        }).ToArray();
        return ValueTask.FromResult<IReadOnlyList<AnalysisIssue>>(issues);
    }
}

/// <summary>
/// Retains completed process-local results without persisting Findings.
/// </summary>
/// <remarks>
/// Concurrent analyses use independent adapters and a concurrency-safe result cache. At most 256 completed results remain after calls settle; eviction order follows completion. Generated IDs and the cache are process-local.
/// </remarks>
/// <param name="analyzers">Per-operation analyzer factory.</param>
public sealed class AnalysisService(ICodeAnalyzerFactory analyzers)
{
    private readonly ConcurrentDictionary<string, AnalysisResult> results = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> order = new();

    /// <summary>
    /// Awaits analysis before retaining its result; failures retain no result.
    /// </summary>
    /// <remarks>
    /// Dependency failures and cancellation propagate without replacement. Cache mutation happens only after successful completion.
    /// </remarks>
    /// <param name="request">Caller request forwarded by reference to the newly created analyzer.</param>
    /// <param name="cancellationToken">Caller token forwarded unchanged to the analyzer.</param>
    /// <returns>A new result identity containing the adapter's original issue collection.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    public async ValueTask<AnalysisResult> AnalyzeAsync(AnalysisRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var analyzer = analyzers.Create();
        var result = new AnalysisResult(Guid.NewGuid().ToString("N"), await analyzer.AnalyzeAsync(request, cancellationToken));
        results[result.Id] = result;
        order.Enqueue(result.Id);
        while (results.Count > 256 && order.TryDequeue(out var oldest)) results.TryRemove(oldest, out _);
        return result;
    }

    /// <summary>
    /// Reads a retained result without rerunning analysis.
    /// </summary>
    /// <param name="id">Process-local result identity.</param>
    /// <returns>The retained result, or null after eviction, restart or an unknown identity.</returns>
    public AnalysisResult? Get(string id) => results.GetValueOrDefault(id);
    /// <summary>
    /// Snapshots retained results for resource serialization.
    /// </summary>
    /// <returns>Up to 256 settled results ordered by ordinal identity, not by timestamp.</returns>
    public IReadOnlyList<AnalysisResult> Recent() => results.Values.OrderBy(result => result.Id, StringComparer.Ordinal).ToArray();
}
