namespace Epic.Labs.Findings;

/// <summary>
/// Keeps Finding identity and content valid without assuming a review workflow.
/// </summary>
public sealed record Finding
{
    /// <summary>
    /// Preserves the Finding's stable identity across reads and replay.
    /// </summary>
    public string Id { get; }
    /// <summary>
    /// Binds replay to one registration payload instead of creating a second Finding.
    /// </summary>
    public string OperationKey { get; }
    /// <summary>
    /// Preserves validated title content after trimming surrounding whitespace.
    /// </summary>
    public string Title { get; }
    /// <summary>
    /// Preserves validated evidence text after trimming surrounding whitespace.
    /// </summary>
    public string Description { get; }
    /// <summary>
    /// Preserves the original registration timestamp and offset across replay.
    /// </summary>
    public DateTimeOffset RegisteredAt { get; }

    /// <summary>
    /// Validates caller fields before a Finding can reach persistence.
    /// </summary>
    /// <param name="id">Nonblank stable Finding identity.</param>
    /// <param name="operationKey">Nonblank exact replay key, at most 200 UTF-16 units; not trimmed.</param>
    /// <param name="title">Nonblank content, at most 500 UTF-16 units before trimming.</param>
    /// <param name="description">Nonblank content, at most 100,000 UTF-16 units before trimming.</param>
    /// <param name="registeredAt">Caller-supplied registration time, retained with its UTC offset.</param>
    /// <exception cref="ArgumentException">A required field is blank or a length limit is exceeded.</exception>
    public Finding(string id, string operationKey, string title, string description, DateTimeOffset registeredAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(operationKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        if (operationKey.Length > 200 || title.Length > 500 || description.Length > 100_000)
            throw new ArgumentException("Finding exceeds input limits.");
        Id = id; OperationKey = operationKey; Title = title.Trim(); Description = description.Trim(); RegisteredAt = registeredAt;
    }
}

/// <summary>
/// Carries a caller-owned registration and replay key without performing validation.
/// </summary>
/// <param name="OperationKey">Stable exact key; reuse after lost or uncertain responses.</param>
/// <param name="Title">Finding title; validated and trimmed by the application.</param>
/// <param name="Description">Finding description; validated and trimmed by the application.</param>
public sealed record RegisterFinding(string OperationKey, string Title, string Description);

/// <summary>
/// Owns durable registration and retrieval while keeping SQLite outside the application service.
/// </summary>
/// <remarks>
/// The baseline serializes operations and opens a connection per call. Writes use an atomic unique operation key. Cancellation is cooperative and cannot undo a committed registration.
/// </remarks>
public interface IFindingRepository
{
    /// <summary>
    /// Creates required storage before the module can become ready.
    /// </summary>
    /// <param name="cancellationToken">Startup cancellation forwarded to storage work.</param>
    /// <returns>Completion after the schema exists.</returns>
    ValueTask InitializeAsync(CancellationToken cancellationToken);
    /// <summary>
    /// Commits one validated registration or reconciles an existing operation key.
    /// </summary>
    /// <param name="request">Validated caller registration; exact key and trimmed content define replay identity.</param>
    /// <param name="cancellationToken">Caller signal; cancellation after commit does not roll back.</param>
    /// <returns>The committed Finding, including the original identity and timestamp on replay.</returns>
    /// <exception cref="ArgumentException">The key already belongs to different content.</exception>
    /// <exception cref="ModelContextProtocol.McpException">MOD101 denotes an unavailable store; MOD102 denotes an uncertain commit. Reuse the same key to reconcile.</exception>
    ValueTask<Finding> RegisterAsync(RegisterFinding request, CancellationToken cancellationToken);
    /// <summary>
    /// Retrieves one durable identity without changing storage.
    /// </summary>
    /// <param name="id">Exact Finding identity.</param>
    /// <param name="cancellationToken">Caller cancellation.</param>
    /// <returns>The persisted Finding, or null for an unknown identity.</returns>
    ValueTask<Finding?> GetAsync(string id, CancellationToken cancellationToken);
    /// <summary>
    /// Reads a bounded recent view without changing storage.
    /// </summary>
    /// <param name="text">Optional trimmed search text; null or empty matches all. Baseline SQLite lower/instr matching is ASCII-case-insensitive.</param>
    /// <param name="cancellationToken">Caller cancellation.</param>
    /// <returns>At most 100 matches, descending by stored registration time and then identity.</returns>
    ValueTask<IReadOnlyList<Finding>> QueryAsync(string? text, CancellationToken cancellationToken);
}

/// <summary>
/// Validates registration before forwarding to the owned repository port.
/// </summary>
/// <remarks>
/// Does not catch dependent failures. Read methods preserve repository results and the caller token.
/// </remarks>
/// <param name="repository">Repository responsible for durable identity, replay and recovery.</param>
public sealed class FindingService(IFindingRepository repository)
{
    /// <summary>
    /// Rejects invalid registration before any repository call.
    /// </summary>
    /// <param name="request">Caller-owned registration; the original request instance is forwarded after validation.</param>
    /// <param name="cancellationToken">Caller token forwarded unchanged.</param>
    /// <returns>The repository's original Finding instance.</returns>
    /// <exception cref="ArgumentException">Required content is absent or outside documented Finding limits.</exception>
    public ValueTask<Finding> RegisterAsync(RegisterFinding request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        _ = new Finding("validation", request.OperationKey, request.Title, request.Description, DateTimeOffset.UtcNow);
        return repository.RegisterAsync(request, cancellationToken);
    }
    /// <summary>
    /// Forwards the exact identity and caller token without replacing repository failures.
    /// </summary>
    /// <param name="id">Exact Finding identity.</param>
    /// <param name="cancellationToken">Caller cancellation.</param>
    /// <returns>The persisted Finding, or null for an unknown identity.</returns>
    public ValueTask<Finding?> GetAsync(string id, CancellationToken cancellationToken) => repository.GetAsync(id, cancellationToken);
    /// <summary>
    /// Forwards search text and the caller token without copying repository results.
    /// </summary>
    /// <param name="text">Optional trimmed search text; null or empty matches all. Baseline SQLite lower/instr matching is ASCII-case-insensitive.</param>
    /// <param name="cancellationToken">Caller cancellation.</param>
    /// <returns>At most 100 matches, descending by stored registration time and then identity.</returns>
    public ValueTask<IReadOnlyList<Finding>> QueryAsync(string? text, CancellationToken cancellationToken) => repository.QueryAsync(text, cancellationToken);
}
