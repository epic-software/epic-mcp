using Epic.Mcp;

namespace Epic.PromptAssistance;

/// <summary>
/// Snapshots process-local measurements without claiming model token savings.
/// </summary>
/// <param name="Evaluations">Number of successfully evaluated prompts since process start.</param>
/// <param name="Characters">Total UTF-16 input units across successful evaluations.</param>
/// <param name="AverageScore">Mean rounded baseline score; zero before the first evaluation.</param>
public sealed record EfficiencyMetrics(long Evaluations, long Characters, double AverageScore);

/// <summary>
/// Applies deterministic baseline rules and records process-local efficiency measurements.
/// </summary>
/// <remarks>
/// Safe for concurrent evaluation and metric snapshots through one lock. Scores are not language-model judgments. Validation precedes cancellation; rejected or cancelled calls do not update metrics.
/// </remarks>
public sealed class PromptService : IPromptEvaluator
{
    private readonly object sync = new();
    private long evaluations;
    private long characters;
    private double totalScore;

    /// <summary>
    /// Chooses one line from the presence of the ordinal-ignore-case substring test.
    /// </summary>
    /// <param name="prompt">Nonblank prompt, at most 100,000 UTF-16 units.</param>
    /// <returns>A fixed verification instruction when test occurs; otherwise a fixed goal/context/output instruction.</returns>
    /// <exception cref="ArgumentException">The prompt is null, blank or above its size limit.</exception>
    public string SelectInstruction(string prompt)
    {
        Validate(prompt);
        return prompt.Contains("test", StringComparison.OrdinalIgnoreCase)
            ? "State the expected behavior and the evidence that will verify it."
            : "State the goal, relevant context, constraints and the expected output.";
    }

    /// <summary>
    /// Scores context length, verification wording and output wording before recording metrics.
    /// </summary>
    /// <param name="request">Non-null prompt request with 1 through 100,000 nonblank UTF-16 units.</param>
    /// <param name="cancellationToken">Observed after input validation and before any metric update.</param>
    /// <returns>Score rounded to three decimals and diagnostics in context, verification, output order.</returns>
    /// <exception cref="ArgumentException">The request or prompt violates its input contract.</exception>
    /// <exception cref="OperationCanceledException">Cancellation is observed before the metric update.</exception>
    public ValueTask<PromptEvaluationResult> EvaluateAsync(PromptEvaluationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        Validate(request.Prompt);
        cancellationToken.ThrowIfCancellationRequested();
        var diagnostics = new List<string>();
        if (request.Prompt.Length < 40) diagnostics.Add("Add enough context to make the task specific.");
        if (!request.Prompt.Contains("test", StringComparison.OrdinalIgnoreCase) &&
            !request.Prompt.Contains("verify", StringComparison.OrdinalIgnoreCase)) diagnostics.Add("Describe how success will be verified.");
        if (!request.Prompt.Contains("output", StringComparison.OrdinalIgnoreCase) &&
            !request.Prompt.Contains("return", StringComparison.OrdinalIgnoreCase)) diagnostics.Add("Specify the expected output.");
        var result = new PromptEvaluationResult(Math.Round(1 - diagnostics.Count / 3.0, 3), diagnostics);
        lock (sync)
        {
            evaluations++; characters += request.Prompt.Length; totalScore += result.Score;
        }
        return ValueTask.FromResult(result);
    }

    /// <summary>
    /// Takes a lock-consistent snapshot without changing any measurement.
    /// </summary>
    /// <returns>Successful evaluation count, UTF-16 input total and mean baseline score.</returns>
    public EfficiencyMetrics Metrics()
    {
        lock (sync) return new(evaluations, characters, evaluations == 0 ? 0 : totalScore / evaluations);
    }

    private static void Validate(string prompt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        if (prompt.Length > 100_000) throw new ArgumentException("Prompt exceeds 100,000 characters.");
    }
}
